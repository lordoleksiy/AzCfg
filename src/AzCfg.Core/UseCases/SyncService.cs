using AzCfg.Core.Abstractions;
using AzCfg.Core.Duplicates;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;

namespace AzCfg.Core.UseCases;

/// <summary>
/// Pull overwrites the local targets with the merged remote config (values to <c>ValuesTarget</c>, resolved Key Vault
/// secrets to <c>SecretsTarget</c>; one write when they are the same target). Unless forced, returns a blocked result
/// (keys only, nothing written) when local targets differ from the active environment's snapshot. Throws <see cref="InvalidOperationException"/>
/// before writing anything when the secrets target is not safe for secrets. The snapshot keeps only secret fingerprints.
/// Keys matched by <see cref="ProjectBinding.Ignore"/> (scope = provenance: remote, else snapshot, else local service; ADR 0008)
/// belong to the local files: pull keeps their local values in the target they were read from, never writes their remote
/// values, leaves them out of the snapshot and never blocks on them; <see cref="PushSource.LocalFiles"/> plans and diffs skip them.
/// With <see cref="UserProfile.GitIgnoreLocalFiles"/> (ADR 0009) pull first asks both targets to git-ignore their files.
/// </summary>
public sealed class SyncService(
    IConfigStore store,
    ISecretStore secretStore,
    IUserStateStore state,
    ISecretFingerprinter fingerprinter,
    IEnumerable<ILocalTarget> targets,
    IEnumerable<IRemoteConfigProvider>? remotes = null,
    SecretFingerprints? fingerprints = null) : ISyncService
{
    private readonly SecretFingerprints _fingerprints = fingerprints ?? new SecretFingerprints(secretStore, fingerprinter);

    public Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, IProgress<SyncProgress>? progress, bool force, CancellationToken ct) =>
        PullAsync(binding, env, new PullOptions(force), progress, ct);

    /// <summary>
    /// See <see cref="ISyncService.PullAsync(ProjectBinding, ConfigEnvironment, PullOptions, IProgress{SyncProgress}?, CancellationToken)"/>.
    /// A tracked <see cref="LocalTargetKind.AppSettings"/> values target (ADR 0017) is patched in place with managed keys only
    /// (<see cref="TrackedFile"/>): remote plain values are set, managed keys that disappeared remotely are removed, unmanaged keys
    /// are untouched and never block. Before anything is written it is blocked when a protected environment's name was not typed
    /// (<see cref="PullBlockReason.EnvironmentNotConfirmed"/>) or the file cannot be patched (<see cref="PullBlockReason.TargetNotPatchable"/>).
    /// A changed file adds <see cref="SyncWarningKind.TrackedFileChanged"/>; plain values under secret-like keys add
    /// <see cref="SyncWarningKind.SecretLikeKeyInTrackedFile"/>; file values of Key Vault keys add <see cref="SyncWarningKind.SecretKeyInTrackedFile"/>.
    /// </summary>
    public async Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, PullOptions options, IProgress<SyncProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var force = options.Force;
        var tracked = TrackedFile.IsTracked(binding.ValuesTarget);
        if (tracked && env.IsProtected && !string.Equals(options.ConfirmedEnvironment, env.Name, StringComparison.OrdinalIgnoreCase))
        {
            return Blocked(env, PullBlockReason.EnvironmentNotConfirmed,
                $"Pulling protected environment '{env.Name}' into the tracked {binding.ValuesTarget.ResolvedFileName} requires typing its name.");
        }

        if (await UnpatchableAsync(binding, ct) is { } check)
        {
            return Blocked(env, PullBlockReason.TargetNotPatchable, check.Reason ?? $"{binding.ValuesTarget.ResolvedFileName} cannot be patched in place.");
        }

        var secretsTarget = await PrepareTargetsAsync(binding, ct);
        var (raw, warnings) = await ReadEntriesAsync(env, binding.Service, ct);
        var entries = ScopeMerger.Merge(raw);
        var remoteScopes = entries.ToDictionary(e => e.Key, e => e.Scope, StringComparer.Ordinal);
        var snapshot = binding.ActiveEnvironment is { } active
            ? await state.LoadSnapshotAsync(binding.RepoPath, env.Remote is not null && string.Equals(active, env.Name, StringComparison.OrdinalIgnoreCase) ? env.DisplayName : active, ct)
            : null;
        var ignore = binding.Ignore is { Count: > 0 };
        var (managed, secretKeys) = Known(entries, snapshot);
        var local = (!force && snapshot is not null) || ignore || tracked
            ? await ReadLocalAsync(binding, managed, secretKeys, ct)
            : new LocalRead([], [], [], [], []);

        if (!force && snapshot is not null)
        {
            var changed = ThreeWayDiff.Compute(snapshot, LocalState(binding, local).State, snapshot, fingerprinter).Items
                .Where(i => i.Kind is DiffKind.LocalAdded or DiffKind.LocalModified or DiffKind.LocalDeleted && !Ignored(i.Key))
                .Select(i => i.Key).ToList();
            if (changed.Count > 0)
            {
                return new(env.Name, 0, 0, true, changed) { BlockReason = PullBlockReason.LocalChanges };
            }
        }

        List<LocalValue> values = [], secrets = [];
        List<string> ignored = [];
        var items = new Dictionary<string, StateItem>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            if (ignore && Ignored(entry.Key))
            {
                ignored.Add(entry.Key);
                continue;
            }

            switch (entry.Value)
            {
                case ConfigValue.Plain plain:
                    values.Add(new(entry.Key, plain.Value, entry.Scope));
                    items[entry.Key] = new(entry.Key, entry.Scope, new StateValue.Plain(plain.Value));
                    break;
                case ConfigValue.KeyVaultRef reference:
                    var secret = new SecretString(await secretStore.GetAsync(reference.SecretUri, ct));
                    secrets.Add(new(entry.Key, secret.Reveal(), entry.Scope));
                    items[entry.Key] = new(entry.Key, entry.Scope, new StateValue.Secret(reference.SecretUri, fingerprinter.Fingerprint(secret)));
                    break;
            }
        }

        if (snapshot is null && !force && !options.ConfirmUnmanaged)
        {
            // No snapshot, so azcfg never wrote the local keys: block before the first write (ADR 0013 amendment 2).
            var pulled = new Dictionary<string, PulledValue>(StringComparer.Ordinal);
            foreach (var v in values)
            {
                pulled[v.Key] = new(v.Value, false);
            }

            foreach (var v in secrets)
            {
                pulled[v.Key] = new(v.Value, true);
            }

            if (await UnmanagedChangesAsync(binding, pulled, true, v => Ignored(v.Key) || (!remoteScopes.ContainsKey(v.Key) && IgnoreRules.IsIgnored(binding.Ignore, v.Key, v.Scope)), ct) is { Count: > 0 } unmanaged)
            {
                return new(env.Name, 0, 0, true, unmanaged) { BlockReason = PullBlockReason.UnmanagedLocalKeys };
            }
        }

        var (valuesWritten, secretsWritten) = (values.Count, secrets.Count);
        if (ignore)
        {
            values.AddRange(local.Values.Where(v => Ignored(v.Key)));
            secrets.AddRange(local.Secrets.Where(v => Ignored(v.Key)));
        }

        if (tracked)
        {
            // Managed keys only: remote plain values are set, keys the snapshot knew that are gone remotely are removed.
            var gone = local.File.Select(v => v.Key).Where(k => snapshot?.Items.ContainsKey(k) == true && !remoteScopes.ContainsKey(k) && !Ignored(k));
            var patch = TrackedFile.Patch(local.File, values.Take(valuesWritten), gone);
            // After this pull every key that is a Key Vault reference (remotely or in the old snapshot) has its file value ignored (D2).
            var kvKeys = entries.Where(e => e.Value is ConfigValue.KeyVaultRef or ConfigValue.ResolvedSecret).Select(e => e.Key).Concat(secretKeys).ToHashSet(StringComparer.Ordinal);
            List<SyncWarning> all =
            [
                .. warnings,
                .. local.File.Select(v => v.Key).Where(kvKeys.Contains).Distinct(StringComparer.Ordinal).Select(TrackedFile.SecretKey),
                .. TrackedFile.SecretLike(values.Take(valuesWritten)),
            ];

            // The patch first: a patcher failure (file untouched) blocks the pull before secrets or the snapshot are written.
            if (!TrackedFile.IsEmpty(patch))
            {
                if (await TryPatchAsync(binding, patch, ct) is { } failure)
                {
                    return Blocked(env, PullBlockReason.TargetNotPatchable, failure);
                }

                all.Add(TrackedFile.Changed(binding.ValuesTarget));
            }

            if (await WriteLocalAsync(binding.SecretsTarget, local.Secrets, secrets, always: true, ct) is { } secretsFailure)
            {
                return Blocked(env, PullBlockReason.TargetNotPatchable, secretsFailure);
            }

            warnings = all.Count == 0 ? warnings : all;
        }
        else
        {
            // Existing files are patched (ADR 0019): only the keys that change are touched, comments and order stay.
            var (currentValues, currentSecrets) = IsPatchable(binding.ValuesTarget) || IsPatchable(binding.SecretsTarget)
                ? await ReadTargetsAsync(binding, ct)
                : ((IReadOnlyList<LocalValue>)[], (IReadOnlyList<LocalValue>)[]);
            var failure = binding.ValuesTarget == binding.SecretsTarget
                ? await WriteLocalAsync(binding.SecretsTarget, currentValues, [.. values, .. secrets], always: true, ct)
                : await WriteLocalAsync(binding.ValuesTarget, currentValues, values, always: true, ct)
                    ?? await WriteLocalAsync(binding.SecretsTarget, currentSecrets, secrets, always: true, ct);
            if (failure is not null)
            {
                return Blocked(env, PullBlockReason.TargetNotPatchable, failure);
            }
        }

        await state.SaveSnapshotAsync(binding.RepoPath, env.DisplayName, new ConfigState(items), ct);
        await state.SaveBindingAsync(binding with { ActiveEnvironment = env.Name }, ct);
        return new(env.Name, valuesWritten, secretsWritten, false, []) { Warnings = warnings, Ignored = ignored.Count == 0 ? Array.Empty<string>() : ignored };

        bool Ignored(string key) => IgnoreRules.IsIgnored(
            binding.Ignore, key, remoteScopes.TryGetValue(key, out var scope) ? scope : snapshot?.Items.GetValueOrDefault(key)?.Scope ?? ConfigScope.Service);
    }

    public async Task<string> ExportJsonAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) =>
        JsonProjection.ToEditJson((await ReadRemoteConfigAsync(binding, env, ct)).Entries).ToJsonString(new() { WriteIndented = true });

    /// <summary>
    /// Label selection (ADR 0008) and scope merge of the remote entries, as <see cref="ExportJsonAsync"/> sees them; secret
    /// values are never read. <see cref="RemoteConfig.Shadowed"/> is ordered by key (ordinal).
    /// </summary>
    public async Task<RemoteConfig> ReadRemoteConfigAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        var (raw, warnings) = await ReadEntriesAsync(env, binding.Service, ct);
        return ToRemoteConfig(env, raw, warnings);
    }

    /// <summary>See <see cref="ISyncService.InspectAsync(ProjectBinding, ConfigEnvironment, RemoteConfig, CancellationToken)"/>.</summary>
    public async Task<SyncInspection> InspectAsync(ProjectBinding binding, ConfigEnvironment env, RemoteConfig prefetched, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(prefetched);
        var read = await ToRemoteReadAsync(binding, env, [.. prefetched.Entries, .. prefetched.Shadowed], prefetched.Warnings, ct);
        var diff = await DiffFromAsync(binding, env, read.Base, read.Remote, ct);
        var summary = await StatusFromAsync(binding, env, read.Base, read.Remote, read.Warnings, ct);
        return new(prefetched, diff, summary);
    }

    private static RemoteConfig ToRemoteConfig(ConfigEnvironment env, IReadOnlyList<ConfigEntry> raw, IReadOnlyList<SyncWarning> warnings)
    {
        var entries = ScopeMerger.Merge(raw);
        var overridden = entries.Where(e => e.Scope == ConfigScope.Service).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        return new(env, entries, [.. raw.Where(e => e.Scope == ConfigScope.Global && overridden.Contains(e.Key)).OrderBy(e => e.Key, StringComparer.Ordinal)]) { Warnings = warnings };
    }

    /// <summary>ADR 0019: one App Configuration read and one Key Vault pass; <see cref="ReadRemoteConfigAsync"/>, <see cref="DiffAsync"/> and <see cref="StatusAsync"/> share it.</summary>
    public async Task<SyncInspection> InspectAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        var read = await ReadRemoteAsync(binding, env, ct);
        var diff = await DiffFromAsync(binding, env, read.Base, read.Remote, ct);
        var summary = await StatusFromAsync(binding, env, read.Base, read.Remote, read.Warnings, ct);
        return new(ToRemoteConfig(env, read.Raw, read.Warnings), diff, summary);
    }

    /// <summary>
    /// Pulls only <paramref name="keys"/> (see <see cref="ISyncService.PullSelectedAsync"/>). A key already in a local target
    /// keeps its position there; a new one is appended. A target whose content does not change is not rewritten.
    /// <see cref="PullResult.Warnings"/> are limited to the selected keys. Unconfirmed: see the <see cref="PullOptions"/> overload.
    /// </summary>
    public Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct) =>
        PullSelectedAsync(binding, env, keys, new PullOptions(), ct);

    /// <summary>
    /// As the overload without options; a protected environment pulled into a tracked <c>appsettings*.json</c> needs
    /// <see cref="PullOptions.ConfirmedEnvironment"/> (ADR 0017 D5), else it is blocked before anything is written.
    /// </summary>
    public async Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, PullOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(options);
        EnsureActive(binding, env);
        var tracked = TrackedFile.IsTracked(binding.ValuesTarget);
        if (tracked && env.IsProtected && !string.Equals(options.ConfirmedEnvironment, env.Name, StringComparison.OrdinalIgnoreCase))
        {
            return Blocked(env, PullBlockReason.EnvironmentNotConfirmed,
                $"Pulling protected environment '{env.Name}' into the tracked {binding.ValuesTarget.ResolvedFileName} requires typing its name.");
        }

        if (await UnpatchableAsync(binding, ct) is { } check)
        {
            return Blocked(env, PullBlockReason.TargetNotPatchable, check.Reason ?? $"{binding.ValuesTarget.ResolvedFileName} cannot be patched in place.");
        }

        var secretsTarget = await PrepareTargetsAsync(binding, ct);

        var (raw, warnings) = await ReadEntriesAsync(env, binding.Service, ct);
        var remote = ScopeMerger.Merge(raw).ToDictionary(e => e.Key, StringComparer.Ordinal);
        var snapshot = await state.LoadSnapshotAsync(binding.RepoPath, env.DisplayName, ct);
        var items = new Dictionary<string, StateItem>(snapshot?.Items ?? new Dictionary<string, StateItem>(), StringComparer.Ordinal);
        var local = await ReadTargetsAsync(binding, ct);
        var shared = binding.ValuesTarget == binding.SecretsTarget;
        List<LocalValue> values = [.. local.Values], secrets = [.. local.Secrets];
        List<LocalValue> set = [];
        List<string> remove = [];
        List<string> ignored = [];
        var (valuesWritten, secretsWritten) = (0, 0);
        var selected = keys.ToHashSet(StringComparer.Ordinal);
        var secretValues = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var key in selected.Order(StringComparer.Ordinal))
        {
            var entry = remote.GetValueOrDefault(key);
            if (IgnoreRules.IsIgnored(binding.Ignore, key, entry?.Scope ?? snapshot?.Items.GetValueOrDefault(key)?.Scope ?? ConfigScope.Service))
            {
                ignored.Add(key);
                continue;
            }

            switch (entry?.Value)
            {
                case ConfigValue.Plain plain:
                    Put(secrets, key, null);
                    Put(values, key, new(key, plain.Value, entry.Scope));
                    set.Add(new(key, plain.Value, entry.Scope));
                    items[key] = new(key, entry.Scope, new StateValue.Plain(plain.Value));
                    valuesWritten++;
                    break;
                case ConfigValue.KeyVaultRef reference:
                    var secret = new SecretString(await secretStore.GetAsync(reference.SecretUri, ct));
                    secretValues[key] = secret.Reveal();
                    Put(values, key, null); // a tracked file keeps its (ignored) value: ADR 0017 D2
                    Put(shared ? values : secrets, key, new(key, secret.Reveal(), entry.Scope));
                    items[key] = new(key, entry.Scope, new StateValue.Secret(reference.SecretUri, fingerprinter.Fingerprint(secret)));
                    secretsWritten++;
                    break;
                default:
                    Put(values, key, null);
                    Put(secrets, key, null);
                    if (snapshot?.Items.ContainsKey(key) == true)
                    {
                        remove.Add(key); // a tracked file loses only managed keys
                    }

                    items.Remove(key);
                    break;
            }
        }

        if (snapshot is null && !options.Force && !options.ConfirmUnmanaged)
        {
            var pulled = new Dictionary<string, PulledValue>(StringComparer.Ordinal);
            foreach (var key in selected.Where(k => !ignored.Contains(k)))
            {
                pulled[key] = remote.GetValueOrDefault(key)?.Value switch
                {
                    ConfigValue.Plain plain => new(plain.Value, false),
                    ConfigValue.KeyVaultRef => new(secretValues[key], true),
                    _ => new(null, false),
                };
            }

            if (UnmanagedChanges(binding, (local.Values, local.Secrets), pulled, false, _ => false) is { Count: > 0 } unmanaged)
            {
                return new(env.Name, 0, 0, true, unmanaged) { BlockReason = PullBlockReason.UnmanagedLocalKeys };
            }
        }

        List<SyncWarning> fileWarnings = [];
        if (tracked)
        {
            var patch = TrackedFile.Patch(local.Values, set, remove);
            if (!TrackedFile.IsEmpty(patch))
            {
                // Before the secrets target and the snapshot: a patcher failure leaves everything unchanged.
                if (await TryPatchAsync(binding, patch, ct) is { } failure)
                {
                    return Blocked(env, PullBlockReason.TargetNotPatchable, failure);
                }

                fileWarnings.Add(TrackedFile.Changed(binding.ValuesTarget));
            }

            fileWarnings.AddRange(TrackedFile.SecretLike(set));
        }
        else if (await WriteLocalAsync(binding.ValuesTarget, local.Values, values, always: false, ct) is { } valuesFailure)
        {
            return Blocked(env, PullBlockReason.TargetNotPatchable, valuesFailure);
        }

        if (!shared && await WriteLocalAsync(binding.SecretsTarget, local.Secrets, secrets, always: false, ct) is { } secretsFailure)
        {
            return Blocked(env, PullBlockReason.TargetNotPatchable, secretsFailure);
        }

        await state.SaveSnapshotAsync(binding.RepoPath, env.DisplayName, new ConfigState(items), ct);
        var selectedWarnings = warnings.Where(w => selected.Contains(w.Key)).Concat(fileWarnings).ToList();
        return new(env.Name, valuesWritten, secretsWritten, false, [])
        {
            Warnings = selectedWarnings.Count == 0 ? Array.Empty<SyncWarning>() : selectedWarnings,
            Ignored = ignored.Count == 0 ? Array.Empty<string>() : ignored,
        };
    }

    /// <summary>See <see cref="ISyncService.ResolveConflictAsync"/>. KeepLocal resolves only the secret of <paramref name="key"/> (to fingerprint it).</summary>
    public async Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictResolution resolution, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        EnsureActive(binding, env);
        if (resolution == ConflictResolution.KeepRemote)
        {
            if (await PullSelectedAsync(binding, env, [key], new PullOptions(ConfirmUnmanaged: true), ct) is { Blocked: true } blocked)
            {
                throw new InvalidOperationException($"Cannot keep the remote value of '{key}': {blocked.BlockDetail}");
            }

            return;
        }

        var entry = ScopeMerger.Merge((await ReadEntriesAsync(env, binding.Service, ct)).Entries).FirstOrDefault(e => e.Key == key);
        var snapshot = await state.LoadSnapshotAsync(binding.RepoPath, env.DisplayName, ct);
        var items = new Dictionary<string, StateItem>(snapshot?.Items ?? new Dictionary<string, StateItem>(), StringComparer.Ordinal);
        if (entry is not null && await ToStateItemAsync(entry, ct) is { } item)
        {
            items[key] = item;
        }
        else
        {
            items.Remove(key);
        }

        await state.SaveSnapshotAsync(binding.RepoPath, env.DisplayName, new ConfigState(items), ct);
    }

    public Task<string> ExportPromoteJsonAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, CancellationToken ct) =>
        ExportPromoteJsonAsync(binding, from, to, new PromoteOptions(), ct);

    /// <summary>
    /// The service keys of <paramref name="from"/> that <paramref name="to"/> lacks at service scope; with <see cref="PromoteOptions.IncludeChanged"/>
    /// also those whose value differs, with <see cref="PromoteOptions.IncludeGlobal"/> the source's global keys that the target lacks at global scope
    /// (and, with both, those that differ), under <c>@global</c> (ADR 0018 amendment 2, B5). Secrets are compared by reference (secret name, or plain
    /// against secret), never by value: the vaults differ by design. A global key that the source service overrides is left out: edit JSON
    /// holds one entry per key. Secrets are exported as <c>{"@kv": name, "value": null}</c>.
    /// </summary>
    public async Task<string> ExportPromoteJsonAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var target = (await ReadEntriesAsync(to, binding.Service, ct)).Entries;
        var source = (await ReadEntriesAsync(from, binding.Service, ct)).Entries;
        var overridden = source.Where(e => e.Scope == ConfigScope.Service).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var taken = source.Where(e =>
            (e.Scope == ConfigScope.Service || (options.IncludeGlobal && !overridden.Contains(e.Key)))
            && (target.FirstOrDefault(t => t.Scope == e.Scope && t.Key == e.Key) is not { } existing || (options.IncludeChanged && Differs(e.Value, existing.Value))));
        return JsonProjection.ToEditJson(taken, secretPlaceholders: true).ToJsonString(new() { WriteIndented = true });

        static bool Differs(ConfigValue a, ConfigValue b) => (SecretNameOf(a), SecretNameOf(b)) switch
        {
            (null, null) => a is ConfigValue.Plain x && b is ConfigValue.Plain y && !string.Equals(x.Value, y.Value, StringComparison.Ordinal),
            var (x, y) => !string.Equals(x, y, StringComparison.Ordinal),
        };

        static string? SecretNameOf(ConfigValue value) => value switch
        {
            ConfigValue.KeyVaultRef r => KeyMapper.SecretNameOf(r.SecretUri),
            ConfigValue.ResolvedSecret r => KeyMapper.SecretNameOf(r.SecretUri),
            _ => null,
        };
    }

    /// <summary>
    /// See <see cref="ISyncService.DiffAsync"/>. After classification, a local value that is still plain but is a secret locally
    /// (read from a separate secrets target, or known as a secret by the active environment's snapshot) is reported as a
    /// <see cref="StateValue.Secret"/> (fingerprint only), and so is a plain remote value of that key, so both sides compare by fingerprint.
    /// </summary>
    public async Task<ConfigDiff> DiffAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        var (@base, remote, _, _) = await ReadRemoteAsync(binding, env, ct);
        return await DiffFromAsync(binding, env, @base, remote, ct);
    }

    private async Task<ConfigDiff> DiffFromAsync(ProjectBinding binding, ConfigEnvironment env, ConfigState @base, ConfigState remote, CancellationToken ct)
    {
        var active = binding.ActiveEnvironment is { } name ? await state.LoadSnapshotAsync(binding.RepoPath, name, ct) : null;
        var local = await ReadLocalAsync(binding, Known(remote, @base, active), ct);
        var diff = WithoutIgnored(TurnedSecrets(ThreeWayDiff.Compute(@base, LocalState(binding, local).State, remote, fingerprinter), binding, local), binding);
        var secretKeys = local.Secrets.Select(s => s.Key)
            .Concat(active?.Items.Values.Where(i => i.Value is StateValue.Secret).Select(i => i.Key) ?? [])
            .Concat(SharedNewSecretKeys(binding, local, @base, remote))
            .ToHashSet(StringComparer.Ordinal);
        return new([.. diff.Items.Select(i => i.Local is { Value: StateValue.Plain } && secretKeys.Contains(i.Key) ? Redact(i, active) : i)])
        {
            LocalOnly = LocalOnly(local, binding),
        };
    }

    /// <summary>Secret-like keys of a shared values/secrets target that neither base nor remote knows: new secrets in the plan (ADR 0018 amendment 1, A1).</summary>
    private static IEnumerable<string> SharedNewSecretKeys(ProjectBinding binding, LocalRead local, ConfigState @base, ConfigState remote) =>
        binding.SecretsTarget == binding.ValuesTarget
            ? local.Values.Select(v => v.Key).Where(k => SecretLikeKey.IsSecretLike(k) && !@base.Items.ContainsKey(k) && !remote.Items.ContainsKey(k))
            : [];

    private DiffItem Redact(DiffItem item, ConfigState? active) => item with
    {
        Local = item.Local! with { Value = Hide((StateValue.Plain)item.Local.Value, (active?.Items.GetValueOrDefault(item.Key)?.Value as StateValue.Secret)?.SecretUri) },
        Remote = item.Remote is { Value: StateValue.Plain plain } remote ? remote with { Value = Hide(plain, null) } : item.Remote,
    };

    private StateValue.Secret Hide(StateValue.Plain value, Uri? uri) => new(uri, fingerprinter.Fingerprint(new SecretString(value.Value)));

    /// <summary>
    /// See <see cref="ISyncService.StatusAsync"/>. Blocked keys = what makes <see cref="PullAsync"/> refuse: local changes and conflicts.
    /// A key in both local targets adds <see cref="SyncWarningKind.DuplicateLocalKey"/> (ADR 0018 D4).
    /// </summary>
    public async Task<SyncSummary> StatusAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        if (!string.Equals(binding.ActiveEnvironment, env.Name, StringComparison.OrdinalIgnoreCase))
        {
            return new(env.Name, false, 0, 0, [], [], [], 0);
        }

        var (@base, remote, _, warnings) = await ReadRemoteAsync(binding, env, ct);
        return await StatusFromAsync(binding, env, @base, remote, warnings, ct);
    }

    private async Task<SyncSummary> StatusFromAsync(ProjectBinding binding, ConfigEnvironment env, ConfigState @base, ConfigState remote, IReadOnlyList<SyncWarning> warnings, CancellationToken ct)
    {
        if (!string.Equals(binding.ActiveEnvironment, env.Name, StringComparison.OrdinalIgnoreCase))
        {
            return new(env.Name, false, 0, 0, [], [], [], 0);
        }

        var local = await ReadLocalAsync(binding, Known(remote, @base), ct);
        var (localState, duplicates) = LocalState(binding, local);
        var full = TurnedSecrets(ThreeWayDiff.Compute(@base, localState, remote, fingerprinter), binding, local);
        warnings = [.. warnings, .. duplicates];
        var items = WithoutIgnored(full, binding).Items;
        static bool IsLocal(DiffKind k) => k is DiffKind.LocalAdded or DiffKind.LocalModified or DiffKind.LocalDeleted;
        static bool IsRemote(DiffKind k) => k is DiffKind.RemoteAdded or DiffKind.RemoteModified or DiffKind.RemoteDeleted;
        List<string> KeysWhere(Func<DiffKind, bool> match) => [.. items.Where(i => match(i.Kind)).Select(i => i.Key).Order(StringComparer.Ordinal)];

        return new(
            env.Name,
            true,
            items.Count(i => IsLocal(i.Kind)),
            items.Count(i => IsRemote(i.Kind)),
            KeysWhere(k => k == DiffKind.Conflict),
            KeysWhere(k => IsLocal(k) || k == DiffKind.Conflict),
            warnings.Count == 0 ? [] : warnings,
            full.Items.Count - items.Count);
    }

    /// <summary>
    /// Plans local changes against <paramref name="env"/>. <see cref="PushSource.Promote"/> plans only new service keys
    /// (<c>Add</c>/<c>CreateSecret</c>, empty base, global ignored) — with <see cref="PushSource.Promote.BaseJson"/> it is planned like
    /// <see cref="PushSource.EditedJson"/> over that base restricted to the keys of its JSON (ADR 0018 amendment 2, B5: changed keys, <c>@global</c>,
    /// conflicts; a key removed in the editor is never deleted); <see cref="PushSource.EditedJson"/> uses its <see cref="PushSource.EditedJson.BaseJson"/>
    /// (parsed with the known secrets) as base, else the current remote state (it was exported from it); a key already in <paramref name="env"/> at service scope is a conflict (a global-only key gets a service override).
    /// <see cref="PushSource.LocalFiles"/> skips ignored keys; without <see cref="PushSource.LocalFiles.Delete"/> (upsert) a local
    /// deletion is not planned but returned as <see cref="SyncWarningKind.DeleteSkipped"/>. Edited and promoted JSON ignore neither.
    /// Throws <see cref="ArgumentException"/> naming the key for a null secret value.
    /// ADR 0018: from local files with a separate secrets target, a key read from it that base and remote do not know is a new
    /// Key Vault secret (D1; a plain one keeps its type and adds <see cref="SyncWarningKind.SecretKeyStoredPlain"/>); a secret without
    /// a value is a reference to an existing secret (D2, existence checked; throws <see cref="ArgumentException"/> naming the key
    /// when it is missing, disabled or no vault is known); a global delete from local files needs <see cref="PushSource.LocalFiles.Delete"/>
    /// and a <c>global:</c> pattern in <see cref="PushSource.LocalFiles.DeleteGlobal"/>, else it is <see cref="SyncWarningKind.DeleteSkipped"/>
    /// (D3); a key in both local targets adds <see cref="SyncWarningKind.DuplicateLocalKey"/> (D4, see <see cref="ApplyGuard"/>).
    /// </summary>
    public async Task<SyncPlan> PlanPushAsync(ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct)
    {
        var (snapshot, merged, raw, readWarnings) = await ReadRemoteAsync(binding, env, ct);
        var promote = source is PushSource.Promote { BaseJson: null };
        var baseJson = source switch { PushSource.EditedJson e => e.BaseJson, PushSource.Promote p => p.BaseJson, _ => null };
        var @base = promote
            ? new ConfigState(new Dictionary<string, StateItem>())
            : baseJson is not null
                ? JsonProjection.FromEditJson(baseJson, fingerprinter, KnownSecrets(merged, merged)).State
                : source switch
                {
                    PushSource.EditedJson => merged,
                    PushSource.LocalFiles { KeepLocal: { Count: > 0 } keep } => KeepLocal(snapshot, merged, keep),
                    _ => snapshot,
                };
        var remote = promote ? Service(merged) : merged;
        var json = source switch { PushSource.EditedJson e => e.Json, PushSource.Promote p => p.Json, _ => null };
        LocalRead? files = null;
        if (json is null)
        {
            var active = binding.ActiveEnvironment is { } name && !name.Equals(env.Name, StringComparison.OrdinalIgnoreCase)
                ? await state.LoadSnapshotAsync(binding.RepoPath, name, ct)
                : null;
            files = await ReadLocalAsync(binding, Known(merged, snapshot, active), ct);
            if (source is PushSource.LocalFiles { IncludeLocalOnly: { Count: > 0 } include } && LocalOnly(files, binding) is { Count: > 0 } localOnly)
            {
                // ADR 0017 D3: an unmanaged key enters the plan only when selected; it is then a local add.
                var selected = files.File.Where(v => localOnly.Contains(v.Key) && KeySelector.IsSelected(include, v.Key, v.Scope)).ToList();
                files = files with { Values = [.. files.Values, .. selected], LocalOnly = [.. files.LocalOnly.Except(selected.Select(v => v.Key))] };
            }
        }

        IReadOnlyList<SyncWarning> duplicates = [];
        ParsedEditJson local;
        if (files is not null)
        {
            (var fileState, duplicates) = LocalState(binding, files);
            local = new(fileState, []);
        }
        else
        {
            local = JsonProjection.FromEditJson(json!, fingerprinter, KnownSecrets(@base, remote));
        }

        if (promote)
        {
            local = local with { State = Service(local.State) };
        }
        else if (source is PushSource.Promote)
        {
            // ADR 0018 amendment 2, B5: only the keys of the edited promote JSON are compared; one removed in the editor is left alone.
            @base = new(@base.Items.Where(i => local.State.Items.ContainsKey(i.Key)).ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal));
        }

        var secretKeys = SecretKeysOf(binding, files, source, local.State);
        var compared = NewSecrets(local.State, secretKeys, @base, remote);
        var diff = files is null ? ThreeWayDiff.Compute(@base, compared, remote, fingerprinter) : TurnedSecrets(ThreeWayDiff.Compute(@base, compared, remote, fingerprinter), binding, files);
        if (source is PushSource.LocalFiles)
        {
            diff = WithoutIgnored(diff, binding);
        }

        // A remote without labels (ADR 0014, amendment 2): labels are ignored while planning, the plan keeps the real environment.
        var planEnv = env.Remote is null ? env : env with { Label = null, WriteLabel = null };
        var plan = ThreeWayDiff.Plan(diff, raw, binding, planEnv);

        var fallback = binding.VaultByEnvironment.GetValueOrDefault(env.Name) is { } bound ? Vault(bound) : MostFrequentVault(raw, ConfigScope.Service) ?? MostFrequentVault(raw, ConfigScope.Global);
        var links = source is PushSource.LocalFiles localFiles ? await SecretLinksAsync(binding, localFiles, local.State, compared, @base, remote, fallback, ct) : [];
        var changes = new List<Change>();
        List<SyncWarning> skipped = [];
        var requiresVaultChoice = false;
        List<SyncWarning> existing = [];
        foreach (var change in plan.Changes)
        {
            if (change.Kind == ChangeKind.Delete && source is PushSource.LocalFiles { Delete: false })
            {
                skipped.Add(new(SyncWarningKind.DeleteSkipped, change.Before!.Key, $"'{change.Before.Key}' was deleted locally; it is not deleted remotely (use --delete)."));
                continue;
            }

            if (change is { Kind: ChangeKind.Delete, Before.Scope: ConfigScope.Global } && source is PushSource.LocalFiles fromFiles && !ExplicitGlobal(fromFiles.DeleteGlobal, change.Before.Key))
            {
                skipped.Add(new(SyncWarningKind.DeleteSkipped, change.Before.Key,
                    $"'{change.Before.Key}' is a global key; it is deleted only when selected explicitly (--delete --key global:{change.Before.Key})."));
                continue;
            }

            if (change.Kind != ChangeKind.CreateSecret)
            {
                if (change.After is { Value: ConfigValue.Plain } after && secretKeys.Contains(after.Key))
                {
                    skipped.Add(new(SyncWarningKind.SecretKeyStoredPlain, after.Key,
                        $"'{after.Key}' is in {binding.SecretsTarget.ResolvedFileName} but is a plain value in Azure; it is pushed as plain. Move it to Key Vault with 'azcfg edit' ({{\"@kv\": \"<name>\", \"value\": …}})."));
                }

                changes.Add(change);
                continue;
            }

            var item = diff.Items.First(i => i.Key == change.PendingKey && i.Local?.Value is StateValue.Secret);
            var scope = item.Local!.Scope;
            var created = local.NewSecrets.FirstOrDefault(n => n.Key == item.Key && n.Scope == scope);
            var value = created?.Value ?? (local.State.Items[item.Key].Value is StateValue.Plain plain ? new SecretString(plain.Value) : null);
            if (links.TryGetValue((item.Key, scope), out var link) || value is null)
            {
                // ADR 0018 D2 and amendment 2, B3: a reference to an existing secret, never a secret write.
                var reference = local.References.FirstOrDefault(r => r.Key == item.Key && r.Scope == scope);
                var uri = link?.Uri
                    ?? (item.Local.Value as StateValue.Secret)?.SecretUri
                    ?? await ResolveReferenceAsync(item.Key, reference?.Name ?? change.SecretName!, fallback, ct);
                changes.Add(new Change(change.Before is null ? ChangeKind.Add : ChangeKind.Update, change.Before,
                    new(item.Key, scope, new ConfigValue.KeyVaultRef(uri), Label: change.Before?.Label ?? planEnv.WriteLabel), KeyMapper.SecretNameOf(uri))
                {
                    SecretAction = SecretAction.LinkExisting,
                    Vault = uri.Host,
                    RenamedFrom = link?.RenamedFrom,
                });
                continue;
            }

            var name = created?.Name ?? change.SecretName;
            var vault = (item.Local.Value as StateValue.Secret)?.SecretUri is { } known ? Vault(known) : fallback;
            requiresVaultChoice |= vault is null;
            SecretAction? action = null;
            if (vault is not null)
            {
                var (decided, exists) = await SecretActionAsync(item.Key, vault, name!, change.Before, ct);
                action = decided;
                if (exists is not null)
                {
                    existing.Add(exists);
                }

                if (decided == SecretAction.NewVersion && SharedSecretWarning(item.Key, scope, vault, name!, raw) is { } shared)
                {
                    existing.Add(shared);
                }
            }

            changes.Add(change with
            {
                SecretName = name,
                SecretValue = value,
                SecretAction = action,
                Vault = vault?.Host,
                PendingKey = vault is null ? change.PendingKey : null,
                PendingScope = vault is null ? change.PendingScope : null,
                After = vault is null ? null : new(item.Key, scope, new ConfigValue.KeyVaultRef(new($"{vault.AbsoluteUri.TrimEnd('/')}/secrets/{name}")), Label: change.Before?.Label ?? planEnv.WriteLabel),
            });
        }

        List<SyncWarning> warnings = [.. readWarnings, .. plan.Warnings, .. skipped, .. existing, .. files?.Warnings ?? [], .. duplicates];
        if (env.Remote is { } target && changes.Count > 0 && ProviderFor(target).Capabilities.HasFlag(RemoteCapabilities.RestartsOnWrite))
        {
            warnings.Add(new(SyncWarningKind.RestartsApp, "", $"Applying this plan changes the App Settings of '{target.Name}', which restarts the app."));
        }

        return plan with
        {
            Environment = env,
            Changes = changes,
            RequiresVaultChoice = requiresVaultChoice,
            TouchesGlobal = diff.Items.Any(i => i.Kind is DiffKind.LocalAdded or DiffKind.LocalModified && i.Local!.Scope == ConfigScope.Global)
                || changes.Any(c => c is { Kind: ChangeKind.Delete, Before.Scope: ConfigScope.Global }),
            Warnings = warnings.Count == 0 ? Array.Empty<SyncWarning>() : warnings,
            LocalOnly = files is null ? [] : LocalOnly(files, binding),
        };
    }

    /// <summary>
    /// Creates Key Vault secrets first, then writes all changes to App Config in one call (references use the new secret URIs).
    /// Throws <see cref="InvalidOperationException"/> before any write on conflicts, a missing vault choice, an unconfirmed
    /// protected environment (name, ignoring case) or unconfirmed global changes (<see cref="ApplyGuard"/>; the message is
    /// that of the first blocker). When nothing failed, the snapshot is updated only for keys touched by the plan.
    /// </summary>
    public async Task<ApplyResult> ApplyAsync(SyncPlan plan, ApplyOptions options, CancellationToken ct)
    {
        if (ApplyGuard.Check(plan, options) is [var blocker, ..])
        {
            throw new InvalidOperationException(blocker switch
            {
                ApplyBlocker.Conflicts => "Plan has conflicts; resolve them before applying.",
                ApplyBlocker.VaultChoiceRequired => "Choose a Key Vault first.",
                ApplyBlocker.EnvironmentNotConfirmed => $"Applying to protected environment '{plan.Environment.Name}' requires typing its name.",
                ApplyBlocker.DuplicateLocalKey => $"'{ApplyGuard.DuplicateKeys(plan).Order(StringComparer.Ordinal).First()}' is in both local targets; keep one copy before pushing it.",
                ApplyBlocker.ExistingSecretNotConfirmed => $"'{ApplyGuard.ExistingSecretKeys(plan).Order(StringComparer.Ordinal).First()}' writes a Key Vault secret that already exists (or could not be checked); confirm overwriting existing secrets.",
                ApplyBlocker.GlobalNotSupportedByRemote => $"Remote '{plan.Environment.Remote?.Name}' has no global scope; global keys cannot be written to it.",
                _ => "Plan changes global keys; confirm global changes.",
            });
        }

        var changes = new List<Change>();
        foreach (var change in plan.Changes)
        {
            if (change.Kind != ChangeKind.CreateSecret)
            {
                changes.Add(change);
                continue;
            }

            var uri = await secretStore.SetAsync(Vault(((ConfigValue.KeyVaultRef)change.After!.Value).SecretUri), change.SecretName!, change.SecretValue!.Reveal(), ct);
            changes.Add(new(change.Before is null ? ChangeKind.Add : ChangeKind.Update, change.Before, change.After with { Value = new ConfigValue.KeyVaultRef(uri) }));
        }

        var result = plan.Environment.Remote is { } bound
            ? await ProviderFor(bound).ApplyAsync(bound.Location, plan.Binding.Service, changes, bound.Keep, ct)
            : await store.ApplyAsync(plan.Environment, plan.Binding.Service, changes, ct);
        if (result.Failed.Count == 0)
        {
            var (@base, remote, _, _) = await ReadRemoteAsync(plan.Binding, plan.Environment, ct);
            var items = new Dictionary<string, StateItem>(@base.Items, StringComparer.Ordinal);
            foreach (var key in plan.Changes.Select(c => (c.After ?? c.Before)!.Key))
            {
                if (remote.Items.TryGetValue(key, out var item))
                {
                    items[key] = item;
                }
                else
                {
                    items.Remove(key);
                }
            }

            await state.SaveSnapshotAsync(plan.Binding.RepoPath, plan.Environment.DisplayName, new(items), ct);
        }

        return result;
    }

    /// <summary>
    /// Gitignore step (profile mode, ADR 0009; never for a tracked <c>appsettings*.json</c>), then the secrets-target safety check
    /// (an <see cref="LocalTargetKind.AppSettings"/> target is never safe for secrets, ADR 0017 D1); returns the secrets target.
    /// </summary>
    private async Task<ILocalTarget> PrepareTargetsAsync(ProjectBinding binding, CancellationToken ct)
    {
        if (TrackedFile.IsTracked(binding.SecretsTarget))
        {
            throw new InvalidOperationException($"{binding.SecretsTarget.ResolvedFileName} is a values-only target: it is not safe for secrets.");
        }

        if ((await state.LoadProfileAsync(ct))?.GitIgnoreLocalFiles == true)
        {
            if (!TrackedFile.IsTracked(binding.ValuesTarget))
            {
                await targets.First(t => t.Kind == binding.ValuesTarget.Kind).EnsureGitIgnoredAsync(binding.ValuesTarget, ct);
            }

            if (binding.SecretsTarget != binding.ValuesTarget)
            {
                await targets.First(t => t.Kind == binding.SecretsTarget.Kind).EnsureGitIgnoredAsync(binding.SecretsTarget, ct);
            }
        }

        var secretsTarget = targets.First(t => t.Kind == binding.SecretsTarget.Kind);
        if (!(await secretsTarget.InspectAsync(binding.SecretsTarget, ct)).IsSafeForSecrets)
        {
            throw new InvalidOperationException($"{binding.SecretsTarget.Kind} target is not safe for secrets.");
        }

        return secretsTarget;
    }

    private static PullResult Blocked(ConfigEnvironment env, PullBlockReason reason, string detail) =>
        new(env.Name, 0, 0, true, []) { BlockReason = reason, BlockDetail = detail };

    /// <summary>The registered patchable target of the tracked values file (ADR 0017 D4).</summary>
    private IPatchableLocalTarget PatchTarget(ProjectBinding binding) =>
        targets.OfType<IPatchableLocalTarget>().FirstOrDefault(t => t.Kind == binding.ValuesTarget.Kind)
            ?? throw new InvalidOperationException($"No patchable target is registered for {binding.ValuesTarget.Kind}.");

    /// <summary>
    /// Patches the tracked values file; <c>null</c> on success, else the patcher's value-free reason. The port throws
    /// <see cref="InvalidOperationException"/> (file untouched) for content it cannot patch even after
    /// <see cref="IPatchableLocalTarget.CheckPatchAsync"/> passed (e.g. a key that is an object in the file).
    /// </summary>
    private async Task<string?> TryPatchAsync(ProjectBinding binding, LocalPatch patch, CancellationToken ct)
    {
        try
        {
            await PatchTarget(binding).PatchAsync(binding.ValuesTarget, patch, ct);
            return null;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    private bool IsPatchable(LocalTargetBinding target) => targets.First(t => t.Kind == target.Kind) is IPatchableLocalTarget;

    /// <summary>
    /// The first blocked <see cref="IPatchableLocalTarget.CheckPatchAsync"/> of the values and secrets targets (ADR 0019 D1), or
    /// <c>null</c> when every patchable target can be patched; asked before anything is written.
    /// </summary>
    private async Task<PatchCheck?> UnpatchableAsync(ProjectBinding binding, CancellationToken ct)
    {
        foreach (var target in new[] { binding.ValuesTarget, binding.SecretsTarget }.Distinct())
        {
            if (targets.First(t => t.Kind == target.Kind) is IPatchableLocalTarget patchable
                && await patchable.CheckPatchAsync(target, ct) is { CanPatch: false } check)
            {
                return check;
            }
        }

        return null;
    }

    /// <summary>
    /// Brings <paramref name="target"/> from <paramref name="before"/> (what was read) to <paramref name="after"/>. A patchable target
    /// (ADR 0019) gets a patch of the differing keys only (a missing file is created, nothing is written for an empty patch) and
    /// returns the patcher's value-free failure (file untouched) instead of throwing; any other target is rewritten
    /// (<paramref name="always"/>, else only when the values differ).
    /// </summary>
    private async Task<string?> WriteLocalAsync(
        LocalTargetBinding target, IReadOnlyList<LocalValue> before, IReadOnlyList<LocalValue> after, bool always, CancellationToken ct)
    {
        var local = targets.First(t => t.Kind == target.Kind);
        if (local is not IPatchableLocalTarget patchable)
        {
            if (always || !after.SequenceEqual(before))
            {
                await local.WriteAsync(target, after, ct);
            }

            return null;
        }

        var afterKeys = after.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
        var patch = TrackedFile.Patch(before, after, before.Select(v => v.Key).Where(k => !afterKeys.Contains(k)));
        if (TrackedFile.IsEmpty(patch))
        {
            return null;
        }

        try
        {
            await patchable.PatchAsync(target, patch, ct);
            return null;
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    /// <summary>
    /// Keys a tracked file manages (ADR 0017 D3: known to the remote or a snapshot) and keys whose file value is ignored as a Key Vault
    /// key (D2): secret in a snapshot, or secret remotely unless a snapshot still knows it as plain — then the file holds the value last
    /// pulled, and the remote change (plain → Key Vault reference) is a remote change, not a local deletion.
    /// </summary>
    private static (HashSet<string> Managed, HashSet<string> SecretKeys) Known(IEnumerable<ConfigEntry> remote, params ConfigState?[] snapshots) =>
        Known(remote.Select(e => (e.Key, e.Value is ConfigValue.KeyVaultRef or ConfigValue.ResolvedSecret)), snapshots);

    private static (HashSet<string> Managed, HashSet<string> SecretKeys) Known(IEnumerable<(string Key, bool Secret)> remote, ConfigState?[] snapshots)
    {
        HashSet<string> managed = new(StringComparer.Ordinal), secretKeys = new(StringComparer.Ordinal), plainBefore = new(StringComparer.Ordinal);
        foreach (var item in snapshots.OfType<ConfigState>().SelectMany(s => s.Items.Values))
        {
            managed.Add(item.Key);
            _ = item.Value is StateValue.Secret ? secretKeys.Add(item.Key) : plainBefore.Add(item.Key);
        }

        foreach (var (key, secret) in remote)
        {
            managed.Add(key);
            if (secret && !plainBefore.Contains(key))
            {
                secretKeys.Add(key);
            }
        }

        return (managed, secretKeys);
    }

    /// <summary>The keys of <c>Known</c> with the normalized remote state.</summary>
    private static (HashSet<string> Managed, HashSet<string> SecretKeys) Known(ConfigState remote, params ConfigState?[] snapshots) => Known(
        remote.Items.Values.Select(i => (i.Key, i.Value is StateValue.Secret)), snapshots);

    /// <summary>
    /// ADR 0017 D2: a tracked file still holding the plain value last pulled (the base) for a key that became a Key Vault reference
    /// remotely is a remote change, not a conflict — the file value is ignored once the secret is pulled. Values are not exposed:
    /// the local side stays as normalized (a fingerprint).
    /// </summary>
    private static ConfigDiff TurnedSecrets(ConfigDiff diff, ProjectBinding binding, LocalRead local)
    {
        if (!TrackedFile.IsTracked(binding.ValuesTarget))
        {
            return diff;
        }

        var secretKeys = local.Secrets.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
        var file = local.Values.GroupBy(v => v.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
        return diff with
        {
            Items = [.. diff.Items.Select(i => i is { Kind: DiffKind.Conflict, Base.Value: StateValue.Plain before, Remote.Value: StateValue.Secret }
                && !secretKeys.Contains(i.Key) && file.TryGetValue(i.Key, out var value) && value == before.Value
                    ? i with { Kind = DiffKind.RemoteModified }
                    : i)],
        };
    }

    /// <summary>Reads both targets; a tracked values file is split into managed values and unmanaged keys (<see cref="TrackedFile.Split"/>).</summary>
    private async Task<LocalRead> ReadLocalAsync(ProjectBinding binding, IReadOnlySet<string> managed, IReadOnlySet<string> secretKeys, CancellationToken ct)
    {
        var (values, secrets) = await ReadTargetsAsync(binding, ct);
        var included = await ReadIncludedAsync(binding, ct);
        if (!TrackedFile.IsTracked(binding.ValuesTarget))
        {
            return new(values, secrets, [], [], values) { Included = included };
        }

        var split = TrackedFile.Split(values, managed, secretKeys);
        return new(split.Managed, secrets, split.LocalOnly, split.Warnings, values) { Included = included };
    }

    /// <summary>
    /// The files of the runtime layer that the user explicitly included in <see cref="ProjectBinding.FileSet"/> (ADR 0020 D3):
    /// <c>appsettings.json</c> and <c>appsettings.local.json</c> that exist and are not a bound target. Nothing is read without an override,
    /// so a project that never touched its file set behaves as before; <c>appsettings.{Env}.json</c> is another layer and is never read here.
    /// </summary>
    private async Task<IReadOnlyList<DuplicateFile>> ReadIncludedAsync(ProjectBinding binding, CancellationToken ct)
    {
        if (binding.FileSet is not { Count: > 0 } choices)
        {
            return [];
        }

        var project = binding.ValuesTarget.ProjectPath;
        List<DuplicateFile> files = [];
        foreach (var name in choices.Where(c => c.Included).Select(c => c.FileName).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            LocalTargetBinding? target = name.ToLowerInvariant() switch
            {
                "appsettings.json" => new(LocalTargetKind.AppSettings, project, LocalFileFormat.NestedJson),
                "appsettings.local.json" => new(LocalTargetKind.AppSettingsLocal, project, LocalFileFormat.NestedJson),
                _ => null,
            };
            if (target is null || IsBoundFile(binding, target) || targets.FirstOrDefault(t => t.Kind == target.Kind) is not { } local
                || !(await local.InspectAsync(target, ct)).Exists)
            {
                continue;
            }

            files.Add(new(target, await local.ReadAsync(target, ct)));
        }

        return files;
    }

    private static bool IsBoundFile(ProjectBinding binding, LocalTargetBinding target) =>
        new[] { binding.ValuesTarget, binding.SecretsTarget }.Any(b =>
            b.Kind != LocalTargetKind.UserSecrets && string.Equals(b.ResolvedFileName, target.ResolvedFileName, StringComparison.OrdinalIgnoreCase));

    private Task<LocalRead> ReadLocalAsync(ProjectBinding binding, (HashSet<string> Managed, HashSet<string> SecretKeys) known, CancellationToken ct) =>
        ReadLocalAsync(binding, known.Managed, known.SecretKeys, ct);

    /// <summary>The tracked file's unmanaged keys that no ignore pattern matches (ordinal).</summary>
    private static IReadOnlyList<string> LocalOnly(LocalRead local, ProjectBinding binding)
    {
        if (local.LocalOnly.Count == 0)
        {
            return [];
        }

        var scopes = local.File.GroupBy(v => v.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Scope, StringComparer.Ordinal);
        return [.. local.LocalOnly.Where(k => !IgnoreRules.IsIgnored(binding.Ignore, k, scopes.GetValueOrDefault(k)))];
    }

    private static void EnsureActive(ProjectBinding binding, ConfigEnvironment env)
    {
        if (!string.Equals(binding.ActiveEnvironment, env.Name, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Environment '{env.Name}' is not the active environment of the project; switch to it first.");
        }
    }

    /// <summary>Replaces the value of <paramref name="key"/> in place, appends it when missing, or removes it when <paramref name="value"/> is null.</summary>
    private static void Put(List<LocalValue> list, string key, LocalValue? value)
    {
        var index = list.FindIndex(v => v.Key == key);
        if (value is null)
        {
            if (index >= 0)
                list.RemoveAt(index);
        }
        else if (index >= 0)
        {
            list[index] = value;
        }
        else
        {
            list.Add(value);
        }
    }

    /// <summary>A value a pull is about to write; <see cref="Value"/> is <c>null</c> for a key the pull removes.</summary>
    private sealed record PulledValue(string? Value, bool Secret);

    private async Task<IReadOnlyList<string>> UnmanagedChangesAsync(
        ProjectBinding binding, IReadOnlyDictionary<string, PulledValue> pulled, bool removeUnpulled, Func<LocalValue, bool> skip, CancellationToken ct) =>
        UnmanagedChanges(binding, await ReadTargetsAsync(binding, ct), pulled, removeUnpulled, skip);

    /// <summary>
    /// Local keys (sorted, never values) that a pull without a snapshot would remove or change (ADR 0013 amendment 2). Every local copy
    /// in the values and the secrets target counts; a key that only moves between the targets with the same value does not. Secrets are
    /// compared by fingerprint. Unmanaged keys of a tracked <c>appsettings*.json</c> and its Key Vault keys are never touched, so they
    /// are not listed. With <paramref name="removeUnpulled"/> a key absent from <paramref name="pulled"/> is removed (full pull),
    /// else it is untouched (selected keys only).
    /// </summary>
    private IReadOnlyList<string> UnmanagedChanges(
        ProjectBinding binding, (IReadOnlyList<LocalValue> Values, IReadOnlyList<LocalValue> Secrets) local,
        IReadOnlyDictionary<string, PulledValue> pulled, bool removeUnpulled, Func<LocalValue, bool> skip)
    {
        var tracked = TrackedFile.IsTracked(binding.ValuesTarget);
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (var (copy, inValuesFile) in local.Values.Select(v => (v, true)).Concat(local.Secrets.Select(v => (v, false))))
        {
            if (skip(copy) || (inValuesFile && tracked && !(pulled.TryGetValue(copy.Key, out var managed) && managed is { Value: not null, Secret: false })))
            {
                continue;
            }

            if (pulled.TryGetValue(copy.Key, out var after) ? after.Value is null || !SameValue(copy.Value, after) : removeUnpulled)
            {
                keys.Add(copy.Key);
            }
        }

        return [.. keys.Order(StringComparer.Ordinal)];
    }

    private bool SameValue(string local, PulledValue after) => after.Secret
        ? fingerprinter.Fingerprint(new SecretString(local)) == fingerprinter.Fingerprint(new SecretString(after.Value!))
        : string.Equals(local, after.Value, StringComparison.Ordinal);

    /// <summary>Reads the values target and the secrets target separately; a shared target is read once (as values).</summary>
    private async Task<(IReadOnlyList<LocalValue> Values, IReadOnlyList<LocalValue> Secrets)> ReadTargetsAsync(ProjectBinding binding, CancellationToken ct) => (
        await targets.First(t => t.Kind == binding.ValuesTarget.Kind).ReadAsync(binding.ValuesTarget, ct),
        binding.ValuesTarget == binding.SecretsTarget ? [] : await targets.First(t => t.Kind == binding.SecretsTarget.Kind).ReadAsync(binding.SecretsTarget, ct));

    /// <summary>
    /// The local state of both targets, one item per key: a key in both the values and the secrets target takes the secrets copy and
    /// adds <see cref="SyncWarningKind.DuplicateLocalKey"/> (ADR 0018 D4; file names only, never values).
    /// </summary>
    private static (ConfigState State, IReadOnlyList<SyncWarning> Duplicates) LocalState(ProjectBinding binding, LocalRead local)
    {
        var items = new Dictionary<string, StateItem>(StringComparer.Ordinal);
        foreach (var value in local.Values)
        {
            items[value.Key] = new(value.Key, value.Scope, new StateValue.Plain(value.Value));
        }

        List<SyncWarning> duplicates = [];
        foreach (var value in local.Secrets)
        {
            if (items.ContainsKey(value.Key))
            {
                duplicates.Add(new(SyncWarningKind.DuplicateLocalKey, value.Key,
                    $"'{value.Key}' is in both {binding.ValuesTarget.ResolvedFileName} and {binding.SecretsTarget.ResolvedFileName}; the {binding.SecretsTarget.ResolvedFileName} copy is used. Keep one copy before pushing it."));
            }

            items[value.Key] = new(value.Key, value.Scope, new StateValue.Plain(value.Value));
        }

        duplicates.AddRange(IncludedDuplicates(binding, local));
        return (new(items), duplicates.Count == 0 ? Array.Empty<SyncWarning>() : duplicates);
    }

    /// <summary>
    /// ADR 0020 D3: a key that an included file of the project file set shares with another file of its runtime layer adds
    /// <see cref="SyncWarningKind.DuplicateLocalKey"/> (file names only, never values), so <see cref="ApplyGuard"/> blocks a change of it.
    /// </summary>
    private static IEnumerable<SyncWarning> IncludedDuplicates(ProjectBinding binding, LocalRead local)
    {
        if (local.Included.Count == 0)
        {
            return [];
        }

        List<DuplicateFile> files = [new(binding.ValuesTarget, local.File)];
        if (binding.SecretsTarget != binding.ValuesTarget)
        {
            files.Add(new(binding.SecretsTarget, local.Secrets));
        }

        var included = local.Included.Select(f => f.Target).ToHashSet();
        files.AddRange(local.Included);
        return DuplicateDetector.Find(binding, files)
            .Where(d => d.Copies.Any(c => included.Contains(c.Target)))
            .Select(d => new SyncWarning(SyncWarningKind.DuplicateLocalKey, d.Key,
                $"'{d.Key}' is in {string.Join(" and ", d.Copies.Select(c => c.Target.ResolvedFileName))}; the later layer wins. Keep one copy before pushing it."));
    }

    /// <summary>
    /// The keys that are secrets locally for a push from local files (ADR 0018): everything read from a separate secrets target
    /// (D1), or, for a shared values/secrets target, every key under <see cref="SecretLikeKey.IsSecretLike"/> except those chosen
    /// with <see cref="PushSource.LocalFiles.KeepPlain"/> (amendment 1, A1).
    /// </summary>
    private static HashSet<string> SecretKeysOf(ProjectBinding binding, LocalRead? files, PushSource source, ConfigState local)
    {
        if (files is null)
        {
            return [];
        }

        if (binding.SecretsTarget != binding.ValuesTarget)
        {
            return files.Secrets.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
        }

        var keepPlain = (source as PushSource.LocalFiles)?.KeepPlain is { Count: > 0 } patterns ? patterns : null;
        return local.Items.Values
            .Where(i => i.Value is StateValue.Plain && SecretLikeKey.IsSecretLike(i.Key) && (keepPlain is null || !KeySelector.IsSelected(keepPlain, i.Key, i.Scope)))
            .Select(i => i.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// ADR 0018 amendment 2, B1: what writing <paramref name="name"/> does in <paramref name="vault"/> (properties only, never the value).
    /// A missing name is <see cref="SecretAction.NewSecret"/>; an existing (enabled or disabled) or unchecked name, or the very secret the key
    /// already references, is <see cref="SecretAction.NewVersion"/>. The warning (amendment 1, A2) is <see cref="SyncWarningKind.SecretExists"/>
    /// unless the secret is new or is the key's own; it names the vault and the secret, never a value.
    /// </summary>
    private async Task<(SecretAction Action, SyncWarning? Warning)> SecretActionAsync(string key, Uri vault, string name, ConfigEntry? before, CancellationToken ct)
    {
        if (before?.Value is ConfigValue.KeyVaultRef current && RefersTo(current.SecretUri, vault, name))
        {
            return (SecretAction.NewVersion, null);
        }

        try
        {
            return await secretStore.GetPresenceAsync(new($"{vault.AbsoluteUri.TrimEnd('/')}/secrets/{name}"), ct) switch
            {
                SecretPresence.Missing => (SecretAction.NewSecret, null),
                SecretPresence.Disabled => (SecretAction.NewVersion, new SyncWarning(SyncWarningKind.SecretExists, key, $"Key Vault secret '{name}' in {vault.Host} is disabled; applying writes a new version of it.")),
                _ => (SecretAction.NewVersion, new SyncWarning(SyncWarningKind.SecretExists, key, $"Key Vault secret '{name}' already exists in {vault.Host}; applying writes a new version of it.")),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return (SecretAction.NewVersion, new SyncWarning(SyncWarningKind.SecretExists, key, $"Could not check whether Key Vault secret '{name}' exists in {vault.Host}; applying may write a new version of an existing secret."));
        }
    }

    private static bool RefersTo(Uri secretUri, Uri vault, string name) =>
        Uri.Compare(Vault(secretUri), vault, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
        && string.Equals(KeyMapper.SecretNameOf(secretUri), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ADR 0018 amendment 2, B2: <see cref="SyncWarningKind.SecretShared"/> when other keys of the environment (service or <c>global</c>) reference
    /// the secret that a new version is written to; <c>null</c> when none does. Names keys, never values.
    /// </summary>
    private static SyncWarning? SharedSecretWarning(string key, ConfigScope scope, Uri vault, string name, IReadOnlyList<ConfigEntry> raw)
    {
        var others = raw
            .Where(e => !(e.Key == key && e.Scope == scope) && (e.Value switch { ConfigValue.KeyVaultRef r => r.SecretUri, ConfigValue.ResolvedSecret r => r.SecretUri, _ => null }) is { } uri && RefersTo(uri, vault, name))
            .Select(e => e.Scope == ConfigScope.Global ? $"global:{e.Key}" : e.Key)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return others.Count == 0
            ? null
            : new(SyncWarningKind.SecretShared, key, $"Key Vault secret '{name}' is also used by {string.Join(", ", others)}; a new version changes their value too.");
    }

    /// <summary>A planned link of a new key to an existing secret (ADR 0018 amendment 2, B3); <see cref="RenamedFrom"/> = the locally deleted key it replaces.</summary>
    private sealed record SecretLink(Uri Uri, string? RenamedFrom);

    /// <summary>
    /// ADR 0018 amendment 2, B3: for every new secret of a push from local files, the existing secret it links to, by key and scope. A
    /// <see cref="PushSource.LocalFiles.SecretChoices"/> entry decides first (<c>LinkTo</c> is resolved and checked as in D2; <c>null</c> means create).
    /// Without a choice, a fingerprint equal to that of a secret the environment's keys (service or <c>global</c>) already reference links to it:
    /// a locally deleted key first, then service before global, then key order. Only the fingerprints the plan already holds are compared; an empty
    /// fingerprint never matches and the vault is never scanned.
    /// </summary>
    private async Task<Dictionary<(string Key, ConfigScope Scope), SecretLink>> SecretLinksAsync(
        ProjectBinding binding, PushSource.LocalFiles source, ConfigState local, ConfigState compared, ConfigState @base, ConfigState remote, Uri? vault, CancellationToken ct)
    {
        Dictionary<(string, ConfigScope), SecretLink> links = [];
        var deleted = @base.Items.Values
            .Where(b => b.Value is StateValue.Secret && !local.Items.ContainsKey(b.Key) && !IgnoreRules.IsIgnored(binding.Ignore, b.Key, b.Scope))
            .Select(b => b.Key).ToHashSet(StringComparer.Ordinal);
        HashSet<string> claimed = new(StringComparer.Ordinal);
        foreach (var item in compared.Items.Values.Where(i => i.Value is StateValue.Secret { SecretUri: null } && local.Items[i.Key].Value is StateValue.Plain).OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            var choice = source.SecretChoices?.FirstOrDefault(c => c.Key == item.Key && c.Scope == item.Scope);
            if (choice?.LinkTo is { } target)
            {
                links[(item.Key, item.Scope)] = new(await ResolveReferenceAsync(item.Key, target, vault, ct), null);
                continue;
            }

            var fingerprint = ((StateValue.Secret)item.Value).Fingerprint;
            if (choice is not null || fingerprint.Length == 0)
            {
                continue;
            }

            var match = remote.Items.Values
                .Where(r => r.Value is StateValue.Secret { SecretUri: not null } known && known.Fingerprint == fingerprint)
                .OrderBy(r => deleted.Contains(r.Key) && !claimed.Contains(r.Key) ? 0 : 1)
                .ThenBy(r => r.Scope == ConfigScope.Service ? 0 : 1)
                .ThenBy(r => r.Key, StringComparer.Ordinal)
                .FirstOrDefault();
            if (match is not null)
            {
                links[(item.Key, item.Scope)] = new(((StateValue.Secret)match.Value).SecretUri!, deleted.Contains(match.Key) && claimed.Add(match.Key) ? match.Key : null);
            }
        }

        return links;
    }

    /// <summary>
    /// ADR 0018 D1: a plain local value of a key read from the separate secrets target that neither base nor remote knows becomes a
    /// new secret (no URI, fingerprint only), so the plan creates it in Key Vault instead of writing it to App Configuration.
    /// </summary>
    private ConfigState NewSecrets(ConfigState local, IReadOnlySet<string> secretKeys, ConfigState @base, ConfigState remote) =>
        secretKeys.Count == 0
            ? local
            : new(local.Items.ToDictionary(
                i => i.Key,
                i => i.Value.Value is StateValue.Plain plain && secretKeys.Contains(i.Key) && !@base.Items.ContainsKey(i.Key) && !remote.Items.ContainsKey(i.Key)
                    ? i.Value with { Value = new StateValue.Secret(null, fingerprinter.Fingerprint(new SecretString(plain.Value))) }
                    : i.Value,
                StringComparer.Ordinal));

    /// <summary>Whether a <c>global:</c> pattern of <paramref name="patterns"/> selects the global <paramref name="key"/> (ADR 0018 D3).</summary>
    private static bool ExplicitGlobal(IReadOnlyList<string>? patterns, string key) =>
        patterns?.Where(p => p.StartsWith("global:", StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } global
        && IgnoreRules.IsIgnored(global, key, ConfigScope.Global);

    /// <summary>
    /// The URI of an existing secret referenced by <c>{"@kv": name}</c> (ADR 0018 D2): <paramref name="name"/> itself when it is an
    /// absolute <c>https</c> URI, else <c>&lt;vault&gt;/secrets/&lt;name&gt;</c>. Its presence is checked without reading the value; a missing
    /// or disabled secret throws <see cref="ArgumentException"/> (amendment 2, B4).
    /// </summary>
    private async Task<Uri> ResolveReferenceAsync(string key, string name, Uri? vault, CancellationToken ct)
    {
        Uri uri;
        if (Uri.TryCreate(name, UriKind.Absolute, out var given) && given.Scheme == Uri.UriSchemeHttps)
        {
            uri = given;
        }
        else if (vault is null)
        {
            throw new ArgumentException($"Key '{key}' references Key Vault secret '{name}', but no Key Vault is known for this environment: bind a vault or use the secret URI.");
        }
        else
        {
            uri = new($"{vault.AbsoluteUri.TrimEnd('/')}/secrets/{name}");
        }

        return await secretStore.GetPresenceAsync(uri, ct) switch
        {
            SecretPresence.Missing => throw new ArgumentException($"Key '{key}' references Key Vault secret '{name}', which was not found in {Vault(uri).Host}."),
            SecretPresence.Disabled => throw new ArgumentException($"Key '{key}' references Key Vault secret '{name}', which is disabled in {Vault(uri).Host}."),
            _ => uri,
        };
    }

    /// <summary>Drops items matched by <see cref="ProjectBinding.Ignore"/>; the scope matched is the provenance (remote, else base, else local).</summary>
    private static ConfigDiff WithoutIgnored(ConfigDiff diff, ProjectBinding binding) =>
        new([.. diff.Items.Where(i => !IgnoreRules.IsIgnored(binding.Ignore, i.Key, (i.Remote ?? i.Base ?? i.Local)!.Scope))]);

    /// <summary>Reads the environment's entries with one copy per <c>(Scope, Key)</c> across labels (ADR 0008).</summary>
    private async Task<(IReadOnlyList<ConfigEntry> Entries, IReadOnlyList<SyncWarning> Warnings)> ReadEntriesAsync(ConfigEnvironment env, string service, CancellationToken ct)
    {
        if (env.Remote is { } remote)
        {
            // A non-primary remote has no labels (ADR 0014, amendment 2): entries are taken as read.
            return (await ProviderFor(remote).ReadAsync(remote.Location, service, remote.Keep, ct).ToListAsync(ct), []);
        }

        return LabelSelector.Select(await store.ReadAsync(env, service, ct).ToListAsync(ct), env);
    }

    private IRemoteConfigProvider ProviderFor(BoundRemote remote) =>
        remotes?.FirstOrDefault(r => r.Kind == remote.Location.Kind)
        ?? throw new InvalidOperationException($"No provider is registered for remote '{remote.Name}' ({remote.Location.Kind}).");
    private async Task<(ConfigState Base, ConfigState Remote, IReadOnlyList<ConfigEntry> Raw, IReadOnlyList<SyncWarning> Warnings)> ReadRemoteAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        var (raw, warnings) = await ReadEntriesAsync(env, binding.Service, ct);
        return await ToRemoteReadAsync(binding, env, raw, warnings, ct);
    }

    private async Task<(ConfigState Base, ConfigState Remote, IReadOnlyList<ConfigEntry> Raw, IReadOnlyList<SyncWarning> Warnings)> ToRemoteReadAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<ConfigEntry> raw, IReadOnlyList<SyncWarning> warnings, CancellationToken ct)
    {
        var items = new Dictionary<string, StateItem>(StringComparer.Ordinal);
        var merged = ScopeMerger.Merge(raw);
        var fingerprints = await _fingerprints.FingerprintAsync(merged.Select(e => e.Value).OfType<ConfigValue.KeyVaultRef>().Select(r => r.SecretUri), ct);
        foreach (var entry in merged)
        {
            if (ToStateItem(entry, fingerprints) is { } item)
            {
                items[entry.Key] = item;
            }
        }

        return (await state.LoadSnapshotAsync(binding.RepoPath, env.DisplayName, ct) ?? new(new Dictionary<string, StateItem>()), new(items), raw, warnings);
    }

    /// <summary>Normalized remote item; a Key Vault reference is fingerprinted through the cache (<see cref="SecretFingerprints"/>). Other values → null.</summary>
    private async Task<StateItem?> ToStateItemAsync(ConfigEntry entry, CancellationToken ct) =>
        ToStateItem(entry, entry.Value is ConfigValue.KeyVaultRef reference ? await _fingerprints.FingerprintAsync([reference.SecretUri], ct) : new Dictionary<Uri, string>());

    private static StateItem? ToStateItem(ConfigEntry entry, IReadOnlyDictionary<Uri, string> fingerprints) => entry.Value switch
    {
        ConfigValue.Plain plain => new StateItem(entry.Key, entry.Scope, new StateValue.Plain(plain.Value)),
        ConfigValue.KeyVaultRef reference => new StateItem(entry.Key, entry.Scope, new StateValue.Secret(reference.SecretUri, fingerprints[reference.SecretUri])),
        _ => null,
    };

    private static Dictionary<string, StateValue.Secret> KnownSecrets(ConfigState @base, ConfigState remote) => @base.Items.Values.Concat(remote.Items.Values)
        .Select(i => i.Value).OfType<StateValue.Secret>().Where(s => s.SecretUri is not null)
        .GroupBy(s => ThreeWayDiff.SecretName(s.SecretUri!)).ToDictionary(g => g.Key, g => g.Last());

    /// <summary>The snapshot with the remote item (or none) as base of each key in <paramref name="keys"/>, as <see cref="ResolveConflictAsync"/> KeepLocal saves it.</summary>
    private static ConfigState KeepLocal(ConfigState snapshot, ConfigState remote, IReadOnlySet<string> keys)
    {
        var items = new Dictionary<string, StateItem>(snapshot.Items, StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (remote.Items.TryGetValue(key, out var item))
            {
                items[key] = item;
            }
            else
            {
                items.Remove(key);
            }
        }

        return new(items);
    }

    private static ConfigState Service(ConfigState state) => new(state.Items.Where(i => i.Value.Scope == ConfigScope.Service).ToDictionary(i => i.Key, i => i.Value, StringComparer.Ordinal));

    public async Task<SecretNameList> ListSecretNamesAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        var vault = binding.VaultByEnvironment.GetValueOrDefault(env.Name) is { } bound ? Vault(bound) : null;
        if (vault is null)
        {
            var (raw, _) = await ReadEntriesAsync(env, binding.Service, ct);
            vault = MostFrequentVault(raw, ConfigScope.Service) ?? MostFrequentVault(raw, ConfigScope.Global);
        }

        return vault is null ? new(null, []) : new(vault, await secretStore.ListNamesAsync(vault, ct));
    }

    private static Uri Vault(Uri uri) => new(uri.GetLeftPart(UriPartial.Authority));

    private static Uri? MostFrequentVault(IEnumerable<ConfigEntry> raw, ConfigScope scope) => raw.Where(e => e.Scope == scope)
        .Select(e => e.Value switch { ConfigValue.KeyVaultRef r => r.SecretUri, ConfigValue.ResolvedSecret r => r.SecretUri, _ => null })
        .OfType<Uri>().Select(Vault).GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.AbsoluteUri, StringComparer.Ordinal)
        .Select(g => g.Key).FirstOrDefault();
}
