using AzCfg.Core.Mapping;
using AzCfg.Core.Plans;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Which rows are selected (ADR 0024 D7): ready rows only; a transfer preselects the missing keys, never the changed ones.</summary>
public static class PlanReviewSelection
{
    public static HashSet<ScopedKey> Initial(PlanOrigin origin, PlanCheck check) => After(origin, null, check, new HashSet<ScopedKey>());

    /// <summary>
    /// The selection after <paramref name="current"/> was checked: what the person selected stays while the row is ready; a row that turned
    /// ready just now (input given, planned again) joins when it is selected by default. A row the person unselected stays unselected.
    /// </summary>
    public static HashSet<ScopedKey> After(PlanOrigin origin, PlanCheck? previous, PlanCheck current, IReadOnlySet<ScopedKey> selected)
    {
        var wasReady = previous?.Rows.Where(r => r.Status == PlanStatus.Ready).Select(r => r.Id).ToHashSet() ?? [];
        return [.. current.Rows
            .Where(r => r.Status == PlanStatus.Ready && (selected.Contains(r.Id) || (!wasReady.Contains(r.Id) && ByDefault(origin, r))))
            .Select(r => r.Id)];
    }

    private static bool ByDefault(PlanOrigin origin, PlanCheckRow row) => origin == PlanOrigin.File || !row.Now.Exists;
}
