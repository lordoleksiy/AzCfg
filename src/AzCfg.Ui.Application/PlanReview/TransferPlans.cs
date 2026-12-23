using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>The in-memory transfer plan of Compare (ADR 0024 D5, D7): missing and changed keys of the left environment for the right one; no delete.</summary>
public static class TransferPlans
{
    /// <summary>
    /// <see cref="IPlanFileService.CreateTransferAsync"/> with the changed keys included (<see cref="PromoteOptions.IncludeChanged"/>); global
    /// keys are not taken. Throws <see cref="InvalidOperationException"/> with the <see cref="ComparePair.Refusal"/> when the sides do not fit.
    /// </summary>
    public static Task<PlanFile> CreateAsync(IPlanFileService plans, ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct) =>
        ComparePair.Refusal(left, right) is { } refusal
            ? throw new InvalidOperationException(refusal)
            : plans.CreateTransferAsync(binding, ((CompareSide.Environment)left).Env, ((CompareSide.Environment)right).Env, new PromoteOptions(IncludeChanged: true), null, ct);
}
