using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Opens plans in the Review plan tab: a plan file (what <c>azcfg ui --review FILE</c> asks for) or a transfer made in Compare.</summary>
public interface IPlanReviewOpener
{
    /// <summary><paramref name="preferPath"/> is the path of the launch; the project under it wins when several are bound to the plan's service.</summary>
    Task OpenFileAsync(string path, string? preferPath, CancellationToken ct);

    /// <summary>Makes the transfer plan of <paramref name="left"/> → <paramref name="right"/> in memory and opens it; <c>null</c> when it was opened, else why not.</summary>
    Task<string?> OpenTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);
}
