using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>See <see cref="IPlanFileService"/>.</summary>
public sealed class PlanFileService(IConfigStore store, ISecretStore secrets, TimeProvider? time = null) : IPlanFileService
{
    public async Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(options);
        PlanTarget.EnsureNotRemote(from);
        var target = await PlanTarget.LoadAsync(store, secrets, binding, to, ct);
        var (source, _) = LabelSelector.Select(await store.ReadAsync(from, binding.Service, ct).ToListAsync(ct), from);
        var rows = TransferSelection.Select(source, target.Entries, options)
            .Where(e => KeySelector.IsSelected(keys, e.Key, e.Scope))
            .OrderBy(e => e.Scope).ThenBy(e => e.Key, StringComparer.Ordinal)
            .Select(e => TransferRow(e, target));
        return await CompleteAsync(target, new(Now(), binding.Service, Side(from), Side(to), [.. rows]), ct);
    }

    public async Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(edits);
        var target = await PlanTarget.LoadAsync(store, secrets, binding, env, ct);
        HashSet<ScopedKey> seen = [];
        List<PlanFileRow> rows = [];
        foreach (var edit in edits)
        {
            if (!seen.Add(edit.Id))
            {
                throw new ArgumentException($"'{edit.Id.Key}' is edited twice.");
            }

            rows.Add(EditRow(edit, target));
        }

        return await CompleteAsync(target, new(Now(), binding.Service, null, Side(env), rows), ct);
    }

    public async Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct)
    {
        var env = ResolveTarget(binding, environments, file);
        var target = await PlanTarget.LoadAsync(store, secrets, binding, env, ct);
        var check = await PlanEvaluator.EvaluateAsync(target, file, inputs, null, ct);
        var warnings = (IReadOnlyList<SyncWarning>)[.. check.Warnings, .. await SourceWarningsAsync(binding, environments, file, ct)];
        return check with { Warnings = warnings, Plan = check.Plan with { Warnings = warnings } };
    }

    public async Task<PlanApplyResult> ApplyAsync(
        ProjectBinding binding,
        IReadOnlyList<ConfigEnvironment> environments,
        PlanFile file,
        IReadOnlySet<ScopedKey>? selected,
        IReadOnlyDictionary<ScopedKey, PlanInput>? inputs,
        ApplyOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var env = ResolveTarget(binding, environments, file);
        var target = await PlanTarget.LoadAsync(store, secrets, binding, env, ct);
        var check = await PlanEvaluator.EvaluateAsync(target, file, inputs, selected, ct);
        if (check.Rows.Any(r => (selected is null || selected.Contains(r.Id)) && r.Status is not (PlanStatus.Ready or PlanStatus.NoChange)))
        {
            return new(check, null);
        }

        ApplySteps.EnsureConfirmed(check.Plan, options);
        if (check.Plan.Changes.Count == 0)
        {
            return new(check, new ApplyResult(0, []));
        }

        var changes = await ApplySteps.WriteSecretsAsync(secrets, check.Plan.Changes, ct);
        return new(check, await store.ApplyAsync(env, binding.Service, changes, ct));
    }

    private DateTimeOffset Now()
    {
        var now = (time ?? TimeProvider.System).GetUtcNow();
        return new(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
    }

    private static PlanFileSide Side(ConfigEnvironment env) => new(env.Name, env.StoreEndpoint, env.WriteLabel);

    /// <summary>The rows with the state of the target they were made against (<c>expected</c>) and their computed status.</summary>
    private static async Task<PlanFile> CompleteAsync(PlanTarget target, PlanFile file, CancellationToken ct)
    {
        PlanFileValidator.Validate(file);
        var first = await PlanEvaluator.EvaluateAsync(target, file, null, null, ct);
        var withExpected = PlanFileRows.PlanAgain(file, first, file.Changes.Select(r => r.Id).ToHashSet());
        var second = await PlanEvaluator.EvaluateAsync(target, withExpected, null, null, ct);
        return withExpected with { Changes = [.. withExpected.Changes.Zip(second.Rows, (row, check) => row with { Status = check.Status, Reason = check.Reason })] };
    }

    private static PlanFileRow TransferRow(ConfigEntry source, PlanTarget target)
    {
        var id = new ScopedKey(source.Scope, source.Key);
        var row = new PlanFileRow(source.Key, source.Scope, PlanOperation.Set, new(false)) { SourceETag = source.ETag };
        return SecretVaults.ReferencedUri(source.Value) is { } secret
            ? SecretRow(row, KeyMapper.TrySecretNameOf(secret), target)
            : source.Value is ConfigValue.Plain plain ? PlainRow(row, plain.Value, target) : row;
    }

    private static PlanFileRow EditRow(PlanEdit edit, PlanTarget target)
    {
        var (scope, key) = (edit.Id.Scope, edit.Id.Key);
        switch (edit)
        {
            case PlanEdit.Delete:
                return new(key, scope, PlanOperation.Delete, new(false));
            case PlanEdit.Reference reference:
                return PlanFileValidator.IsSecretName(reference.SecretName)
                    ? new(key, scope, PlanOperation.Reference, new(false)) { SecretName = reference.SecretName }
                    : throw new ArgumentException($"The secret name given for '{key}' is not a Key Vault secret name.");
            default:
                return PlainRow(new(key, scope, PlanOperation.Set, new(false)), ((PlanEdit.Set)edit).Value, target);
        }
    }

    /// <summary>A plain value; a key that holds a Key Vault reference in the target is a secret, a secret-like name only leaves the value to the person (D2, D5).</summary>
    private static PlanFileRow PlainRow(PlanFileRow row, string? value, PlanTarget target) =>
        target.Copy(row.Id) is { } copy && SecretVaults.ReferencedUri(copy.Value) is { } own
            ? SecretRow(row, KeyMapper.TrySecretNameOf(own), target)
            : row with { Value = Security.SecretLikeKey.IsSecretLike(row.Key) ? null : value };

    private static PlanFileRow SecretRow(PlanFileRow row, string? name, PlanTarget target) =>
        row with { Sensitive = true, Value = null, SecretName = name, Vault = target.ResolvedVault(row.Id)?.Host };

    private static ConfigEnvironment ResolveTarget(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(file);
        PlanFileValidator.Validate(file);
        if (!string.Equals(file.Service, binding.Service, StringComparison.Ordinal))
        {
            throw new PlanFileException($"The plan file is for service '{file.Service}', but this project is '{binding.Service}'.");
        }

        var named = environments.Where(e => string.Equals(e.Name, file.Target.Environment, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count == 0)
        {
            throw new PlanFileException($"Environment '{file.Target.Environment}' is not one of your environments.");
        }

        var env = named.FirstOrDefault(e => e.Remote is null) ?? named[0];
        PlanTarget.EnsureNotRemote(env);
        if (Uri.Compare(env.StoreEndpoint, file.Target.Store, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            throw new PlanFileException($"Environment '{env.Name}' is on {env.StoreEndpoint.Host}, but the plan file is for {file.Target.Store.Host}.");
        }

        return string.Equals(env.WriteLabel, file.Target.Label, StringComparison.Ordinal)
            ? env
            : throw new PlanFileException($"Environment '{env.Name}' has another label than the plan file.");
    }

    /// <summary>ADR 0024 D5: the source setting of a row changed since the plan, or the source cannot be read. Never an error.</summary>
    private async Task<List<SyncWarning>> SourceWarningsAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, CancellationToken ct)
    {
        var tracked = file.Changes.Where(r => r.SourceETag is not null).ToList();
        if (file.Source is not { } side || tracked.Count == 0)
        {
            return [];
        }

        var env = environments.FirstOrDefault(e => e.Remote is null && string.Equals(e.Name, side.Environment, StringComparison.OrdinalIgnoreCase)
            && Uri.Compare(e.StoreEndpoint, side.Store, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            && string.Equals(e.WriteLabel, side.Label, StringComparison.Ordinal));
        if (env is null)
        {
            return [new(SyncWarningKind.SourceChanged, "", $"Source environment '{side.Environment}' is not one of your environments, so changes to it since the plan could not be checked.")];
        }

        IReadOnlyList<ConfigEntry> entries;
        try
        {
            entries = LabelSelector.Select(await store.ReadAsync(env, binding.Service, ct).ToListAsync(ct), env).Entries;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return [new(SyncWarningKind.SourceChanged, "", $"Source environment '{side.Environment}' could not be read, so changes to it since the plan could not be checked.")];
        }

        var etags = entries.ToDictionary(e => new ScopedKey(e.Scope, e.Key), e => e.ETag);
        return [.. tracked
            .Where(r => !etags.TryGetValue(r.Id, out var etag) || !string.Equals(etag, r.SourceETag, StringComparison.Ordinal))
            .Select(r => new SyncWarning(SyncWarningKind.SourceChanged, r.Key, $"'{r.Key}' changed in '{side.Environment}' after the plan was made; review the value in the plan."))];
    }
}
