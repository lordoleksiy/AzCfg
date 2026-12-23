using AzCfg.Core.Mapping;

namespace AzCfg.Core.Plans;

/// <summary>Pure edits of a plan in memory.</summary>
public static class PlanFileRows
{
    /// <summary>
    /// <paramref name="file"/> where the rows <paramref name="ids"/> expect the state that <paramref name="check"/> saw and the person reviewed
    /// (<see cref="PlanCheckRow.Now"/>, ADR 0024 D4); a later change makes them stale again.
    /// </summary>
    public static PlanFile PlanAgain(PlanFile file, PlanCheck check, IReadOnlySet<ScopedKey> ids)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(ids);
        var now = check.Rows.Where(r => ids.Contains(r.Id)).ToDictionary(r => r.Id, r => r.Now);
        return file with { Changes = [.. file.Changes.Select(r => now.TryGetValue(r.Id, out var state) ? r with { Expected = state } : r)] };
    }
}
