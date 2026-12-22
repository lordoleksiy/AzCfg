using AzCfg.Core.Sync;
using AzCfg.Ui.Application.State;
using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>ADR 0017 D5: Pull selected handles the block reasons like Make active (typed name once, not patchable → stop).</summary>
public sealed class PullSelectedBlockReasonTests : SyncContext
{
    private static PullResult Blocked(PullBlockReason reason, string? detail = null) =>
        new("dev", 0, 0, true, []) { BlockReason = reason, BlockDetail = detail };

    [Fact]
    public void EnvironmentNotConfirmed_TypedName_RetriesOnceWithIt()
    {
        Workflow.PullPreview = Pull(Binding(), Dev);
        Workflow.SelectedResults.Enqueue(Blocked(PullBlockReason.EnvironmentNotConfirmed));
        var providers = Providers;
        var cut = RenderSync(Seed(Binding(), view: SyncView.Pull));

        Click(cut, "Pull selected");
        providers.WaitForAssertion(() => Assert.Contains("git-tracked appsettings file", providers.Markup));
        providers.Find("input.az-input").Input("dev");
        Click(providers, "Confirm");

        cut.WaitForAssertion(() => Assert.Equal([null, "dev"], Workflow.SelectedConfirmed));
        providers.WaitForAssertion(() => Assert.Contains("Pulled 3 keys from dev", providers.Markup));
    }

    [Fact]
    public void EnvironmentNotConfirmed_Cancelled_DoesNotRetry()
    {
        Workflow.PullPreview = Pull(Binding(), Dev);
        Workflow.SelectedResults.Enqueue(Blocked(PullBlockReason.EnvironmentNotConfirmed));
        var providers = Providers;
        var cut = RenderSync(Seed(Binding(), view: SyncView.Pull));

        Click(cut, "Pull selected");
        providers.WaitForAssertion(() => Assert.Contains("git-tracked appsettings file", providers.Markup));
        Click(providers, "Cancel");

        cut.WaitForAssertion(() => Assert.Single(Workflow.PulledSelected));
        Assert.DoesNotContain("Pulled", providers.Markup);
    }

    [Fact]
    public void UnmanagedLocalKeys_ListsTheKeys_ConfirmRetriesWithConfirmation()
    {
        Workflow.PullPreview = Pull(Binding(), Dev);
        Workflow.SelectedResults.Enqueue(new PullResult("dev", 0, 0, true, ["Db:Host"]) { BlockReason = PullBlockReason.UnmanagedLocalKeys });
        var providers = Providers;
        var cut = RenderSync(Seed(Binding(), view: SyncView.Pull));

        Click(cut, "Pull selected");
        providers.WaitForAssertion(() => Assert.Contains("Db:Host", providers.Markup));
        Click(providers, "Continue");

        providers.WaitForAssertion(() => Assert.Contains("Pulled 3 keys from dev", providers.Markup));
        Assert.Equal(2, Workflow.PulledSelected.Count);
    }

    [Fact]
    public void TargetNotPatchable_ShowsTheReason_NoRetry()
    {
        Workflow.PullPreview = Pull(Binding(), Dev);
        Workflow.SelectedResults.Enqueue(Blocked(PullBlockReason.TargetNotPatchable, "appsettings.json cannot be patched"));
        var providers = Providers;
        var cut = RenderSync(Seed(Binding(), view: SyncView.Pull));

        Click(cut, "Pull selected");

        providers.WaitForAssertion(() => Assert.Contains("appsettings.json cannot be patched", providers.Markup));
        Assert.Single(Workflow.PulledSelected);
        Assert.DoesNotContain("Pulled", providers.Markup);
    }

    [Fact]
    public void LocalChanges_SaysSo_InsteadOfReportingSuccess()
    {
        Workflow.PullPreview = Pull(Binding(), Dev);
        Workflow.SelectedResults.Enqueue(new PullResult("dev", 0, 0, true, ["A"]) { BlockReason = PullBlockReason.LocalChanges });
        var providers = Providers;
        var cut = RenderSync(Seed(Binding(), view: SyncView.Pull));

        Click(cut, "Pull selected");

        providers.WaitForAssertion(() => Assert.Contains("Pull blocked by local changes: A", providers.Markup));
        Assert.Single(Workflow.PulledSelected);
    }
}
