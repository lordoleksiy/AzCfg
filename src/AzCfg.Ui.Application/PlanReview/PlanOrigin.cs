namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Where a reviewed plan comes from; it decides which rows are selected at first (ADR 0024 D7).</summary>
public enum PlanOrigin
{
    /// <summary>A plan file (<c>azcfg ui --review FILE</c>): every ready row is selected.</summary>
    File,

    /// <summary>A transfer made in Compare, in memory: missing keys are selected, changed keys are not.</summary>
    Transfer,
}
