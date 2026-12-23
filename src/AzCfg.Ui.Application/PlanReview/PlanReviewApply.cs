using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>What the final Apply review of a plan shows: the changes of the selected rows (the existing <c>ApplyDialog</c>).</summary>
public static class PlanReviewApply
{
    /// <summary>
    /// <see cref="PlanCheck.Plan"/> restricted to the selected rows. <see cref="PlanSelection"/> selects by key only, so a change of the other
    /// scope with the same key is removed afterwards.
    /// </summary>
    public static SyncPlan SelectedPlan(PlanCheck check, IReadOnlySet<ScopedKey> ids)
    {
        var plan = PlanSelection.Select(check.Plan, ids.Select(i => i.Key).ToHashSet(StringComparer.Ordinal));
        Change[] changes = [.. plan.Changes.Where(c => (c.After ?? c.Before) is not { } entry || ids.Contains(new ScopedKey(entry.Scope, entry.Key)))];
        return plan with
        {
            Changes = changes,
            TouchesGlobal = changes.Any(c => c.After?.Scope == ConfigScope.Global || c.Before?.Scope == ConfigScope.Global),
        };
    }

    public static IReadOnlyList<ChangeRow> Changes(SyncPlan selected) => PlanRows.Changes(selected);

    public static IReadOnlyList<ExistingSecret> ExistingSecrets(SyncPlan selected) => PlanRows.ExistingSecrets(selected);

    /// <summary>The ids of <paramref name="ids"/> whose key is in <paramref name="remainingKeys"/> (what stays after the review removed rows).</summary>
    public static HashSet<ScopedKey> Remaining(IReadOnlySet<ScopedKey> ids, IReadOnlySet<string> remainingKeys) =>
        [.. ids.Where(i => remainingKeys.Contains(i.Key))];

    /// <summary>The refusals that stay after the confirmations (<see cref="ApplyGuard"/>); empty when the apply may go on.</summary>
    public static IReadOnlyList<ApplyBlocker> Blockers(SyncPlan selected, ApplyOptions options) => ApplyGuard.Check(selected, options);
}
