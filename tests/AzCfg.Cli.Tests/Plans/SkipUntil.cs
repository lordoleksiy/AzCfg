namespace AzCfg.Cli.Tests.Plans;

/// <summary>
/// Reasons to skip a test until the plan file service and serializer of S15a are merged (the CLI reads and writes plan files only through
/// <see cref="AzCfg.Core.Plans.PlanFileSerializer"/>). The orchestrator sets them to <c>null</c> after the merge.
/// </summary>
internal static class SkipUntil
{
    /// <summary>Needs the real <c>PlanFileSerializer</c>.</summary>
    public const string? Serializer = "S15a";

    /// <summary>Needs the real <c>PlanFileService</c> (the scenario tests).</summary>
    public const string? Service = "S15a";
}
