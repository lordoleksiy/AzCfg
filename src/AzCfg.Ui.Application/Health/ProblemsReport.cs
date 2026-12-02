using AzCfg.Core.Health;

namespace AzCfg.Ui.Application.Health;

/// <summary>The rows of one health check of a project, errors first, then warnings, then info.</summary>
public sealed record ProblemsReport(IReadOnlyList<ProblemRow> Rows)
{
    public int Errors => Rows.Count(r => r.Severity == HealthSeverity.Error);

    public int Warnings => Rows.Count(r => r.Severity == HealthSeverity.Warning);

    /// <summary>Suggestions (ADR 0017 D7, e.g. a binding that differs from the conventions); they never fail a check.</summary>
    public int Infos => Rows.Count(r => r.Severity == HealthSeverity.Info);
}
