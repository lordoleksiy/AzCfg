using AzCfg.Ui.Application.Launch;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Workspace;
using AzCfg.Ui.Shared;
using AzCfg.Ui.Tests.Features.Workspace.Fakes;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using static AzCfg.Ui.Tests.Features.Workspace.ShellFixtures;

namespace AzCfg.Ui.Tests.Features.Workspace;

/// <summary>1.4.1: <c>azcfg ui [PATH]</c> opens the launch folder and its project without a click; the last selection is remembered.</summary>
public sealed class WorkspaceLaunchTests : ShellContext
{
    private readonly FakeBindingFlow _binding = new();

    private readonly RecordingOpener _plans = new();

    public WorkspaceLaunchTests()
    {
        Services.AddScoped<IBindingFlow>(_ => _binding);
        Services.AddScoped<IPlanReviewOpener>(_ => _plans);
    }

    private LaunchRequests Launches => Services.GetRequiredService<LaunchRequests>();

    private void NavigateToLaunch(string id) => Services.GetRequiredService<NavigationManager>().NavigateTo($"/?launch={id}");

    private static WorkspaceTree TwoApps() => Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api")), Node("Billing", Binding("Billing")))]);

    [Fact]
    public void LaunchPathInsideABoundProject_OpensTheFolderAndTheProjectTab()
    {
        WorkspaceService.Tree = TwoApps();
        NavigateToLaunch(Launches.Add(new LaunchRequest($"{Root}/Billing")));

        Render<WorkspaceSection>();

        Assert.Equal([$"{Root}/Billing"], WorkspaceService.Opened);
        Assert.Equal(IdOf("Billing"), Workspace.SelectedProjectId);
        var tab = Assert.Single(Tabs.Tabs, t => t.Descriptor.Kind == TabKind.Project);
        Assert.Equal(IdOf("Billing"), tab.Descriptor.ProjectId);
    }

    [Fact]
    public void LaunchFromInsideAProject_SelectsThatProject()
    {
        WorkspaceService.Tree = TwoApps();
        NavigateToLaunch(Launches.Add(new LaunchRequest(Root, $"{Root}/Orders.Api/Controllers")));

        Render<WorkspaceSection>();

        Assert.Equal([Root], WorkspaceService.Opened);
        Assert.Equal(IdOf("Orders.Api"), Workspace.SelectedProjectId);
    }

    [Fact]
    public void LaunchWithoutAPath_ReopensTheMostRecentWorkspace()
    {
        WorkspaceService.Tree = TwoApps();
        NavigateToLaunch(Launches.Add(new LaunchRequest(null)));

        Render<WorkspaceSection>();

        Assert.Equal(["C:/src/Shop"], WorkspaceService.Opened);
    }

    [Fact]
    public void LaunchWithAPlanFile_OpensTheFolderAndThenThePlan_PreferringTheLaunchPath()
    {
        WorkspaceService.Tree = TwoApps();
        NavigateToLaunch(Launches.Add(new LaunchRequest(Root, $"{Root}/Billing", Review: "C:/plans/orders.plan.json")));

        Render<WorkspaceSection>();

        Assert.Equal([Root], WorkspaceService.Opened);
        Assert.Equal([("C:/plans/orders.plan.json", $"{Root}/Billing")], _plans.Opened);
    }

    [Fact]
    public void LaunchWithOnlyAPlanFile_ReopensTheLastWorkspace_AndOpensThePlan()
    {
        WorkspaceService.Tree = TwoApps();
        NavigateToLaunch(Launches.Add(new LaunchRequest(null, Review: "C:/plans/orders.plan.json")));

        Render<WorkspaceSection>();

        Assert.Equal(["C:/src/Shop"], WorkspaceService.Opened);
        Assert.Equal([("C:/plans/orders.plan.json", (string?)null)], _plans.Opened);
    }

    [Fact]
    public void LaunchWithoutAPlanFile_OpensNoPlan()
    {
        WorkspaceService.Tree = TwoApps();
        NavigateToLaunch(Launches.Add(new LaunchRequest(Root)));

        Render<WorkspaceSection>();

        Assert.Empty(_plans.Opened);
    }

    [Fact]
    public void LaunchRequest_IsTakenOnce()
    {
        WorkspaceService.Tree = TwoApps();
        var id = Launches.Add(new LaunchRequest(Root));
        NavigateToLaunch(id);

        Render<WorkspaceSection>();

        Assert.Null(Launches.Take(id));
        Assert.Single(WorkspaceService.Opened);
    }

    [Fact]
    public void UnknownLaunchId_OpensNothing()
    {
        NavigateToLaunch("nope");

        Render<WorkspaceSection>();

        Assert.Empty(WorkspaceService.Opened);
        Assert.Null(Workspace.Tree);
    }

    [Fact]
    public void UnboundOnlyProject_IsSelectedWithoutTheWizard()
    {
        SeedTree(Tree([Solution("Shop", Node("Orders.Api"), Node("Shop.Contracts", null, true))]));

        Render<WorkspaceSection>();

        Assert.Equal(IdOf("Orders.Api"), Workspace.SelectedProjectId);
        Assert.DoesNotContain(Tabs.Tabs, t => t.Descriptor.Kind == TabKind.Project);
        Assert.Empty(_binding.Calls);
    }

    [Fact]
    public async Task SelectingAProject_RemembersItForTheFolder()
    {
        SeedTree(TwoApps());
        var cut = Render<WorkspaceSection>();

        var row = cut.FindComponents<FluentTreeItem>().First(i => i.Instance.Text!.StartsWith("Billing", StringComparison.Ordinal));
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        Assert.Contains((Root, IdOf("Billing")), Registry.LastProjects);
    }

    private sealed class RecordingOpener : IPlanReviewOpener
    {
        public List<(string Path, string? PreferPath)> Opened { get; } = [];

        public Task OpenFileAsync(string path, string? preferPath, CancellationToken ct)
        {
            Opened.Add((path, preferPath));
            return Task.CompletedTask;
        }

        public Task<string?> OpenTransferAsync(AzCfg.Core.Model.ProjectBinding binding, AzCfg.Core.Sync.CompareSide left, AzCfg.Core.Sync.CompareSide right, CancellationToken ct) =>
            Task.FromResult<string?>(null);
    }
}
