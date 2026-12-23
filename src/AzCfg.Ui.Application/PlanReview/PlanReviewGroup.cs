using AzCfg.Core.Plans;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Rows of one <see cref="PlanStatus"/>, in the order of the file.</summary>
public sealed record PlanReviewGroup(PlanStatus Status, string Title, IReadOnlyList<PlanReviewRow> Rows);
