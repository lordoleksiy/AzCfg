using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.PlanReview;

namespace AzCfg.Ui.Shared;

/// <summary>Default <see cref="IPlanReviewOpener"/> until the Review plan feature replaces it: opens nothing.</summary>
public sealed class NoOpPlanReviewOpener : IPlanReviewOpener
{
    public Task OpenFileAsync(string path, string? preferPath, CancellationToken ct) => Task.CompletedTask;

    public Task<string?> OpenTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct) =>
        Task.FromResult<string?>("The Review plan tab is not available.");
}
