using System.Text.Json.Serialization;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>
/// A plan file compared with Azure now, rows in the order of the file (ADR 0024 D3). <see cref="Plan"/> holds the changes of the ready rows
/// with the warnings of this check, so clients use <see cref="ApplyGuard"/> on it for the confirmations.
/// </summary>
public sealed record PlanCheck(string Service, string? Source, string Target, IReadOnlyList<PlanCheckRow> Rows, [property: JsonIgnore] SyncPlan Plan)
{
    public IReadOnlyList<SyncWarning> Warnings { get; init; } = [];

    /// <summary>Every row is ready or needs no change.</summary>
    public bool CanApply => Rows.All(r => r.Status is PlanStatus.Ready or PlanStatus.NoChange);
}
