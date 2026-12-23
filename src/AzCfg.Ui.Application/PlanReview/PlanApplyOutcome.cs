namespace AzCfg.Ui.Application.PlanReview;

/// <summary>What <see cref="PlanReviewService.ApplyAsync"/> did.</summary>
public enum PlanApplyKind
{
    /// <summary>Every selected row was written.</summary>
    Applied,

    /// <summary>Some rows were written and some failed with a 412 (<see cref="PlanApplyOutcome.Failed"/>).</summary>
    Partial,

    /// <summary>A selected row was not ready any more: nothing was written; the fresh check is on screen.</summary>
    NothingWritten,

    /// <summary>The apply could not run (<see cref="PlanApplyOutcome.Message"/>).</summary>
    Failed,
}

public sealed record PlanApplyOutcome(PlanApplyKind Kind, int Applied, IReadOnlyList<string> Failed, string? Message);
