using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>
/// Compares every row of a <see cref="PlanFile"/> with <see cref="PlanTarget"/> and works out its status in the order of ADR 0024 D3. Reads no
/// secret value; a secret is known only by what one listing per vault says. The same evaluation makes a new file (<c>expected</c>, status),
/// checks a file and prepares an apply.
/// </summary>
internal static class PlanEvaluator
{
    public static async Task<PlanCheck> EvaluateAsync(
        PlanTarget target, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, IReadOnlySet<ScopedKey>? selected, CancellationToken ct)
    {
        var ids = file.Changes.Select(r => r.Id).ToHashSet();
        foreach (var id in (inputs?.Keys ?? Enumerable.Empty<ScopedKey>()).Concat(selected ?? Enumerable.Empty<ScopedKey>()).Where(i => !ids.Contains(i)))
        {
            throw new ArgumentException($"The plan file has no row for key '{id.Key}'.");
        }

        List<PlanRow> rows = [];
        foreach (var row in file.Changes)
        {
            rows.Add(await PrepareAsync(target, row, inputs?.GetValueOrDefault(row.Id), ct));
        }

        HashSet<(string, string)> written = [];
        foreach (var row in rows.Where(r => r is { Write: PlanWrite.Secret, WriteVault: not null, WriteName: not null }))
        {
            row.Duplicate = !written.Add((row.WriteVault!.Host.ToLowerInvariant(), row.WriteName!.ToLowerInvariant()));
        }

        List<PlanCheckRow> checkRows = [];
        List<Change> changes = [];
        List<SyncWarning> warnings = [.. target.ReadWarnings];
        foreach (var row in rows)
        {
            var (status, reason, message) = Decide(row, target);
            SecretAction? action = row.Write == PlanWrite.Link ? SecretAction.LinkExisting : null;
            if (row.Write == PlanWrite.Secret && row.WriteVault is not null && row.WriteName is not null)
            {
                var (decided, warning) = SecretActions.Decide(row.File.Key, row.WriteVault, row.WriteName, row.Writable, row.WriteState.Presence);
                action = decided;
                if (status == PlanStatus.Ready && (selected is null || selected.Contains(row.File.Id)))
                {
                    AddSecretWarnings(row, decided, warning, target, warnings);
                }
            }

            checkRows.Add(ToCheckRow(row, status, reason, message, action));
            if (status == PlanStatus.Ready && (selected is null || selected.Contains(row.File.Id)))
            {
                changes.Add(ToChange(row, action, target.Env));
                warnings.AddRange(RowWarnings(row, target.Env));
            }
        }

        var touchesGlobal = changes.Any(c => (c.After ?? c.Before)!.Scope == ConfigScope.Global);
        var plan = new SyncPlan(target.Binding, target.Env, changes, [], false, touchesGlobal) { Warnings = warnings };
        return new(file.Service, file.Source?.Environment, target.Env.Name, checkRows, plan) { Warnings = warnings };
    }

    private static async Task<PlanRow> PrepareAsync(PlanTarget target, PlanFileRow row, PlanInput? input, CancellationToken ct)
    {
        var copy = target.Copy(row.Id);
        var writable = copy is not null && target.IsWritable(copy) ? copy : null;
        var targetRef = copy is null ? null : SecretVaults.ReferencedUri(copy.Value);
        var byName = SecretLikeKey.IsSecretLike(row.Key);
        var hard = row.Sensitive || row.Operation == PlanOperation.Reference || targetRef is not null;
        var sensitive = hard || byName;
        var canKeepPlain = row.Operation == PlanOperation.Set && !hard && byName;
        CheckInput(row, input, sensitive, canKeepPlain);

        var typed = input as PlanInput.Value;
        var link = input as PlanInput.Link;
        var resolved = target.ResolvedVault(row.Id);

        var write = PlanWrite.Delete;
        string? plain = null;
        SecretString? secretValue = null;
        string? ownName = null, writeName = null;
        Uri? ownVault = null, writeVault = null;
        var mismatch = false;
        switch (row.Operation)
        {
            case PlanOperation.Delete:
                if (targetRef is not null)
                {
                    ownName = KeyMapper.TrySecretNameOf(targetRef);
                    ownVault = SecretVaults.Vault(targetRef);
                }

                break;

            case PlanOperation.Reference:
                ownName = row.SecretName;
                ownVault = row.Vault is { } host ? HostUri(host) : resolved;
                if (typed is not null)
                {
                    (write, secretValue, writeName, writeVault, mismatch) = (PlanWrite.Secret, typed.Text, ownName, resolved, row.Vault is not null && !SameHost(row.Vault, resolved));
                }
                else if (link is not null)
                {
                    (write, writeName, writeVault) = (PlanWrite.Link, link.SecretName, resolved);
                }
                else
                {
                    var known = row.Vault is null || SameHost(row.Vault, resolved) || target.ReferencedHosts.Contains(row.Vault);
                    (write, writeName, writeVault, mismatch) = (PlanWrite.Link, ownName, ownVault, !known);
                }

                break;

            default:
                if (!sensitive || typed is { KeepPlain: true })
                {
                    (write, plain) = (PlanWrite.Plain, row.Value ?? typed?.Text.Reveal());
                    break;
                }

                ownName = row.SecretName ?? KeyMapper.ToKeyVaultSecretName(KeyMapper.ToStoreKey(row.Scope, target.Binding.Service, row.Key));
                ownVault = resolved;
                if (link is not null)
                {
                    (write, writeName, writeVault) = (PlanWrite.Link, link.SecretName, resolved);
                }
                else
                {
                    (write, secretValue, writeName, writeVault, mismatch) = (PlanWrite.Secret, typed?.Text, ownName, resolved, row.Vault is not null && !SameHost(row.Vault, resolved));
                }

                break;
        }

        var ownState = ownName is not null && ownVault is not null ? await target.StateAsync(ownVault, ownName, ct) : SecretState.Unknown;
        var sameAsOwn = writeName is not null && string.Equals(writeName, ownName, StringComparison.OrdinalIgnoreCase) && writeVault?.Host == ownVault?.Host;
        var writeState = sameAsOwn ? ownState : writeName is not null && writeVault is not null ? await target.StateAsync(writeVault, writeName, ct) : SecretState.Unknown;

        return new()
        {
            File = row,
            Input = input,
            Copy = copy,
            Writable = writable,
            Sensitive = sensitive,
            CanKeepPlain = canKeepPlain,
            Write = write,
            PlainValue = plain,
            SecretValue = secretValue,
            OwnName = ownName,
            OwnVault = ownVault,
            OwnState = ownState,
            WriteName = writeName,
            WriteVault = writeVault,
            WriteState = writeState,
            VaultUnknown = write is PlanWrite.Secret or PlanWrite.Link && writeVault is null && !(write == PlanWrite.Secret && secretValue is null && canKeepPlain && input is null),
            VaultMismatch = mismatch,
            Now = new(writable is not null, writable?.ETag, ownName is null ? null : new PlanExpectedSecret(ownName, ownState.Exists, ownState.UpdatedOn)),
        };
    }

    private static void CheckInput(PlanFileRow row, PlanInput? input, bool sensitive, bool canKeepPlain)
    {
        switch (input)
        {
            case null:
                return;
            case not null when row.Operation == PlanOperation.Delete:
                throw new ArgumentException($"'{row.Key}' is a delete row; it takes no input.");
            case PlanInput.Link link:
                if (!sensitive)
                {
                    throw new ArgumentException($"'{row.Key}' is not a secret; it cannot be linked to a Key Vault secret.");
                }

                if (!PlanFileValidator.IsSecretName(link.SecretName))
                {
                    throw new ArgumentException($"The secret name given for '{row.Key}' is not a Key Vault secret name.");
                }

                break;
            case PlanInput.Value value:
                if (value.KeepPlain && !canKeepPlain)
                {
                    throw new ArgumentException($"'{row.Key}' is a secret; its value cannot be kept as a plain setting.");
                }

                if (!sensitive && row.Value is not null)
                {
                    throw new ArgumentException($"'{row.Key}' already has a value in the plan file.");
                }

                break;
        }
    }

    private static (PlanStatus Status, PlanReason? Reason, string? Message) Decide(PlanRow p, PlanTarget target)
    {
        var key = p.File.Key;
        var expected = p.File.Expected;
        if (p.Sensitive && p.File.Value is not null)
        {
            return Blocked(PlanReason.SecretValueInFile, $"The plan file holds a value for '{key}', which is a secret; the value is ignored and must be removed from the file.");
        }

        if (IsNoChange(p))
        {
            return (PlanStatus.NoChange, null, p.Write == PlanWrite.Delete ? $"'{key}' is already gone." : $"'{key}' already has the planned value.");
        }

        if (p.Write == PlanWrite.Secret && p.Writable is { } own && SecretVaults.ReferencedUri(own.Value) is { } uri
            && p.OwnVault is not null && p.OwnName is not null && SecretVaults.RefersTo(uri, p.OwnVault, p.OwnName) && SecretChanged(expected.Secret, p.Now.Secret))
        {
            return Blocked(PlanReason.SecretUpdated, $"The secret '{p.OwnName}' changed after the plan was made: it was applied already, or written by someone else. Ask the person before writing it again.");
        }

        if (Differs(expected, p.Now))
        {
            return Blocked(PlanReason.Stale, $"'{key}' changed in '{target.Env.Name}' after the plan was made; look at the current value and plan it again.");
        }

        if (p.Write == PlanWrite.Delete && p.Copy is not null && p.Writable is null)
        {
            return Blocked(PlanReason.OtherLabel, $"'{key}' exists only under another label; it is not deleted from label '{target.Env.Label}'.");
        }

        if (p.VaultUnknown)
        {
            return Blocked(PlanReason.VaultUnknown, $"No Key Vault is known for '{target.Env.Name}'; bind one or name a secret of a vault the environment already uses.");
        }

        if (p.VaultMismatch)
        {
            return Blocked(PlanReason.VaultMismatch, $"The plan names the vault '{p.File.Vault}', which azcfg would not use for '{key}'; a secret goes only to the vault of the key, the bound vault or the most used one.");
        }

        if (p.Write == PlanWrite.Link)
        {
            var host = p.WriteVault!.Host;
            if (p.WriteState.Exists is null)
            {
                return Blocked(PlanReason.SecretNotChecked, $"The secrets of {host} could not be listed, so '{p.WriteName}' cannot be checked.");
            }

            if (p.WriteState.Exists == false)
            {
                return Blocked(PlanReason.SecretNotFound, $"Key Vault secret '{p.WriteName}' was not found in {host}.");
            }

            if (!p.WriteState.Enabled)
            {
                return Blocked(PlanReason.SecretDisabled, $"Key Vault secret '{p.WriteName}' is disabled in {host}.");
            }
        }

        if (p.Duplicate)
        {
            return Blocked(PlanReason.DuplicateSecret, $"Another row already writes the secret '{p.WriteName}'; use a reference for '{key}'.");
        }

        if (p.Write == PlanWrite.Plain && p.PlainValue is null)
        {
            return (PlanStatus.RequiresInput, null, p.CanKeepPlain ? $"'{key}' needs a value: a secret, or a plain value if it is not one." : $"'{key}' needs a value.");
        }

        if (p.Write == PlanWrite.Secret && p.SecretValue is null)
        {
            return (PlanStatus.RequiresInput, null, $"'{key}' needs a secret value, or a link to an existing secret.");
        }

        return (PlanStatus.Ready, null, null);
    }

    private static (PlanStatus, PlanReason?, string?) Blocked(PlanReason reason, string message) => (PlanStatus.Blocked, reason, message);

    private static bool IsNoChange(PlanRow p) => p.Write switch
    {
        PlanWrite.Delete => p.Copy is null,
        PlanWrite.Plain => p.PlainValue is { } value && p.Writable?.Value is ConfigValue.Plain current && string.Equals(current.Value, value, StringComparison.Ordinal),
        PlanWrite.Link => p.Writable is { } w && SecretVaults.ReferencedUri(w.Value) is { } uri && p.WriteVault is not null && p.WriteName is not null && SecretVaults.RefersTo(uri, p.WriteVault, p.WriteName),
        _ => false,
    };

    /// <summary>Existence or ETag differ, or the same secret is in another state (ADR 0024 D3 step 4).</summary>
    private static bool Differs(PlanExpected expected, PlanExpected now) =>
        expected.Exists != now.Exists || (expected.Exists && !string.Equals(expected.ETag, now.ETag, StringComparison.Ordinal)) || SecretChanged(expected.Secret, now.Secret);

    /// <summary>Both sides known and naming the same secret, and it exists or not differently, or was updated.</summary>
    private static bool SecretChanged(PlanExpectedSecret? expected, PlanExpectedSecret? now)
    {
        if (!Comparable(expected, now))
        {
            return false;
        }

        return expected!.Exists != now!.Exists
            || (expected.Exists == true && expected.UpdatedOn is { } before && now.UpdatedOn is { } after && PlanTarget.Truncate(before) != PlanTarget.Truncate(after));
    }

    private static bool Comparable(PlanExpectedSecret? a, PlanExpectedSecret? b) =>
        a is { Exists: not null } && b is { Exists: not null } && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The person saw this very state of the secret (known, same name, same time): an existing secret needs no new confirmation.</summary>
    private static bool Seen(PlanExpectedSecret? expected, PlanExpectedSecret? now) =>
        Comparable(expected, now) && expected!.Exists == now!.Exists && expected.UpdatedOn is { } a && now.UpdatedOn is { } b && PlanTarget.Truncate(a) == PlanTarget.Truncate(b);

    private static void AddSecretWarnings(PlanRow row, SecretAction action, SyncWarning? exists, PlanTarget target, List<SyncWarning> warnings)
    {
        if (exists is not null && !Seen(row.File.Expected.Secret, row.Now.Secret))
        {
            warnings.Add(exists);
        }

        if (action == SecretAction.NewVersion && SecretVaults.SharedSecretWarning(row.File.Key, row.File.Scope, row.WriteVault!, row.WriteName!, target.Entries) is { } shared)
        {
            warnings.Add(shared);
        }
    }

    private static IEnumerable<SyncWarning> RowWarnings(PlanRow row, ConfigEnvironment env)
    {
        if (row.Copy is not null && row.Writable is null && row.Write != PlanWrite.Delete)
        {
            yield return new(SyncWarningKind.LabelOverride, row.File.Key,
                $"'{row.File.Key}' exists only under {(row.Copy.Label is null ? "no label" : $"label '{row.Copy.Label}'")}; adding it with label '{env.WriteLabel}' instead of changing it.");
        }

        if (row.Write is PlanWrite.Secret or PlanWrite.Link && row.Writable?.Value is ConfigValue.Plain)
        {
            yield return SecretActions.PlainValueReplaced(row.File.Key);
        }
    }

    private static Change ToChange(PlanRow row, SecretAction? action, ConfigEnvironment env)
    {
        var before = row.Writable is { } writable ? writable with { ETag = row.File.Expected.ETag } : null;
        var key = row.File.Key;
        var scope = row.File.Scope;
        var label = before?.Label ?? env.WriteLabel;
        var kind = before is null ? ChangeKind.Add : ChangeKind.Update;
        switch (row.Write)
        {
            case PlanWrite.Delete:
                return new(ChangeKind.Delete, before, null);
            case PlanWrite.Plain:
                return new(kind, before, new(key, scope, new ConfigValue.Plain(row.PlainValue!), Label: label));
            default:
                var uri = new Uri($"{row.WriteVault!.AbsoluteUri.TrimEnd('/')}/secrets/{row.WriteName}");
                var after = new ConfigEntry(key, scope, new ConfigValue.KeyVaultRef(uri), Label: label);
                return row.Write == PlanWrite.Link
                    ? new(kind, before, after, row.WriteName) { SecretAction = SecretAction.LinkExisting, Vault = uri.Host }
                    : new(ChangeKind.CreateSecret, before, after, row.WriteName, row.SecretValue) { SecretAction = action, Vault = uri.Host };
        }
    }

    private static PlanCheckRow ToCheckRow(PlanRow p, PlanStatus status, PlanReason? reason, string? message, SecretAction? action)
    {
        var secret = p.Write is PlanWrite.Secret or PlanWrite.Link;
        return new(p.File.Key, p.File.Scope, p.File.Operation, status)
        {
            Reason = reason,
            Message = message,
            Sensitive = p.Sensitive,
            Value = p.Write == PlanWrite.Plain ? p.PlainValue : null,
            Current = p.Copy is null ? null : p.Sensitive || SecretVaults.ReferencedUri(p.Copy.Value) is not null ? new(true, null) : new(false, (p.Copy.Value as ConfigValue.Plain)?.Value),
            SecretName = secret ? p.WriteName : null,
            Vault = secret ? p.WriteVault?.Host : null,
            SecretExists = secret ? p.WriteState.Exists : null,
            SecretAction = secret ? action : null,
            CanKeepPlain = p.CanKeepPlain,
            Now = p.Now,
        };
    }

    private static bool SameHost(string host, Uri? vault) => vault is not null && string.Equals(host, vault.Host, StringComparison.OrdinalIgnoreCase);

    private static Uri HostUri(string host) => new($"https://{host}");
}
