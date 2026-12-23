namespace AzCfg.Core.Plans;

/// <summary>
/// A prepared change of one service in one environment (ADR 0024): the versioned contract between CLI, UI and agents, read and written
/// by <see cref="PlanFileSerializer"/>. Never holds a secret value. <paramref name="Source"/> is <c>null</c> for a plan of <c>edit</c>.
/// </summary>
public sealed record PlanFile(DateTimeOffset CreatedAt, string Service, PlanFileSide? Source, PlanFileSide Target, IReadOnlyList<PlanFileRow> Changes)
{
    /// <summary>The only version this azcfg reads and writes.</summary>
    public const int Version = 1;
}
