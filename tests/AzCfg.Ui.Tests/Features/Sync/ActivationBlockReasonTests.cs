using AzCfg.Core.Sync;
using AzCfg.Ui.Shared;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>ADR 0017 D5: a blocked pull is handled by its <see cref="PullResult.BlockReason"/>, never by retrying in a loop.</summary>
public sealed class ActivationBlockReasonTests : SyncContext
{
    private IActivationFlow Flow => Services.GetRequiredService<IActivationFlow>();

    private static PullResult Blocked(string env, PullBlockReason reason, string? detail = null) =>
        new(env, 0, 0, true, []) { BlockReason = reason, BlockDetail = detail };

    [Fact]
    public async Task EnvironmentNotConfirmed_AsksForTheTypedName_AndRetriesWithIt()
    {
        Workflow.PullResults.Enqueue(Blocked("prod", PullBlockReason.EnvironmentNotConfirmed));
        Seed(Binding("dev"));
        var providers = Providers;

        var task = Flow.MakeActiveAsync(ProjectId, Prod);
        providers.WaitForAssertion(() => Assert.Contains("Secrets of prod will be written to local files.", providers.Markup));
        Click(providers, "Continue");
        providers.WaitForAssertion(() => Assert.Contains("git-tracked appsettings file", providers.Markup));
        providers.Find("input.az-input").Input("prod");
        Click(providers, "Confirm");

        Assert.True(await task);
        Assert.Equal([null, "prod"], Workflow.Confirmed);
        Assert.Equal([false, false], Workflow.Pulls.Select(p => p.Force));
        Assert.Equal("prod", CurrentBinding!.ActiveEnvironment);
    }

    [Fact]
    public async Task EnvironmentNotConfirmed_Cancelled_WritesNothingAndDoesNotRetry()
    {
        Workflow.PullResults.Enqueue(Blocked("stage", PullBlockReason.EnvironmentNotConfirmed));
        Seed(Binding("dev"));
        var providers = Providers;

        var task = Flow.MakeActiveAsync(ProjectId, Dev with { Name = "stage" });
        providers.WaitForAssertion(() => Assert.Contains("git-tracked appsettings file", providers.Markup));
        Click(providers, "Cancel");

        Assert.False(await task);
        Assert.Single(Workflow.Pulls);
        Assert.Equal("dev", CurrentBinding!.ActiveEnvironment);
    }

    [Fact]
    public async Task EnvironmentNotConfirmed_AgainAfterTheName_StopsInsteadOfLooping()
    {
        Workflow.PullResults.Enqueue(Blocked("stage", PullBlockReason.EnvironmentNotConfirmed));
        Workflow.PullResults.Enqueue(Blocked("stage", PullBlockReason.EnvironmentNotConfirmed));
        Seed(Binding("dev"));
        var providers = Providers;

        var task = Flow.MakeActiveAsync(ProjectId, Dev with { Name = "stage" });
        providers.WaitForAssertion(() => Assert.Contains("git-tracked appsettings file", providers.Markup));
        providers.Find("input.az-input").Input("stage");
        Click(providers, "Confirm");

        Assert.False(await task);
        Assert.Equal(2, Workflow.Pulls.Count);
    }

    [Fact]
    public async Task TargetNotPatchable_ShowsTheReason_NoDialogNoRetry()
    {
        Workflow.PullResults.Enqueue(Blocked("stage", PullBlockReason.TargetNotPatchable, "appsettings.json has a comment inside an array"));
        Seed(Binding("dev"));
        var providers = Providers;

        Assert.False(await Flow.MakeActiveAsync(ProjectId, Dev with { Name = "stage" }));

        Assert.Single(Workflow.Pulls);
        providers.WaitForAssertion(() => Assert.Contains("appsettings.json has a comment inside an array", providers.Markup));
        Assert.DoesNotContain("Discard local changes", providers.Markup);
        Assert.Equal("dev", CurrentBinding!.ActiveEnvironment);
    }

    [Fact]
    public async Task LocalChanges_StillBlockedAfterDiscard_StopsInsteadOfLooping()
    {
        Workflow.PullResults.Enqueue(Blocked("stage", PullBlockReason.LocalChanges) with { LocalChanges = ["Db:Host"] });
        Workflow.PullResults.Enqueue(Blocked("stage", PullBlockReason.LocalChanges) with { LocalChanges = ["Db:Host"] });
        Seed(Binding("dev"));
        var providers = Providers;

        var task = Flow.MakeActiveAsync(ProjectId, Dev with { Name = "stage" });
        providers.WaitForAssertion(() => Assert.Contains("Db:Host", providers.Markup));
        Click(providers, "Discard local changes");

        Assert.False(await task);
        Assert.Equal([false, true], Workflow.Pulls.Select(p => p.Force));
    }

    [Fact]
    public async Task ProtectedWarning_FollowsIsProtected_NotTheName()
    {
        Seed(Binding("dev"));
        var providers = Providers;

        var task = Flow.MakeActiveAsync(ProjectId, Dev with { Name = "qa", IsProtected = true });
        providers.WaitForAssertion(() => Assert.Contains("Secrets of qa will be written to local files.", providers.Markup));
        Click(providers, "Cancel");

        Assert.False(await task);
        Assert.Empty(Workflow.Pulls);
    }
}
