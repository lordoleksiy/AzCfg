namespace AzCfg.Core.Sync;

/// <summary>The apply gate shared by <c>SyncService.ApplyAsync</c> and clients (no client re-implements it).</summary>
public static class ApplyGuard
{
    /// <summary>
    /// Every reason <c>ApplyAsync</c> refuses <paramref name="plan"/> with <paramref name="options"/>, in this order:
    /// conflicts, missing vault choice, unconfirmed protected environment (name compared ignoring case), unconfirmed
    /// global changes, a change of a key in both local targets (<see cref="SyncWarningKind.DuplicateLocalKey"/>, ADR 0018 D4), a change that
    /// writes a secret that already exists or could not be checked (<see cref="SyncWarningKind.SecretExists"/> without
    /// <see cref="ApplyOptions.ConfirmExistingSecrets"/>, amendment 1). Empty → <c>ApplyAsync</c> proceeds. <c>SyncService.ApplyAsync</c> throws
    /// <see cref="InvalidOperationException"/> with the message of the first blocker.
    /// </summary>
    public static IReadOnlyList<ApplyBlocker> Check(SyncPlan plan, ApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);

        List<ApplyBlocker> blockers = [];
        if (plan.Conflicts.Count > 0)
            blockers.Add(ApplyBlocker.Conflicts);
        if (plan.RequiresVaultChoice)
            blockers.Add(ApplyBlocker.VaultChoiceRequired);
        if (plan.Environment.IsProtected && !string.Equals(options.ConfirmedEnvironment, plan.Environment.Name, StringComparison.OrdinalIgnoreCase))
            blockers.Add(ApplyBlocker.EnvironmentNotConfirmed);
        if (plan.TouchesGlobal && plan.Environment.Remote is not null)
            blockers.Add(ApplyBlocker.GlobalNotSupportedByRemote);
        else if (plan.TouchesGlobal && !options.ConfirmGlobal)
            blockers.Add(ApplyBlocker.GlobalNotConfirmed);
        if (DuplicateKeys(plan) is { Count: > 0 } duplicates && plan.Changes.Any(c => (c.After ?? c.Before) is { } e && duplicates.Contains(e.Key)))
            blockers.Add(ApplyBlocker.DuplicateLocalKey);
        if (!options.ConfirmExistingSecrets && ExistingSecretKeys(plan) is { Count: > 0 } existing && plan.Changes.Any(c => (c.After ?? c.Before) is { } e && existing.Contains(e.Key)))
            blockers.Add(ApplyBlocker.ExistingSecretNotConfirmed);
        return blockers;
    }

    /// <summary>Keys with a <see cref="SyncWarningKind.DuplicateLocalKey"/> warning in <paramref name="plan"/> (ordinal).</summary>
    public static IReadOnlySet<string> DuplicateKeys(SyncPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Warnings.Where(w => w.Kind == SyncWarningKind.DuplicateLocalKey).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Keys with a <see cref="SyncWarningKind.SecretExists"/> warning in <paramref name="plan"/> (ordinal).</summary>
    public static IReadOnlySet<string> ExistingSecretKeys(SyncPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Warnings.Where(w => w.Kind == SyncWarningKind.SecretExists).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
    }
}
