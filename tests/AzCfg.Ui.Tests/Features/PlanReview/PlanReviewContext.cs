using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Environments;
using AzCfg.Ui.Features.PlanReview;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Shared;
using AzCfg.Ui.Tests.Application.PlanReview;
using AzCfg.Ui.Tests.Features.Sync.Fakes;
using AzCfg.Ui.Tests.Support;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.FluentUI.AspNetCore.Components;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;
using FakeAzureStatusService = AzCfg.Ui.Tests.Components.Layout.Fakes.FakeAzureStatusService;
using FakeEnvironmentService = AzCfg.Ui.Tests.Features.Environments.Fakes.FakeEnvironmentService;
using FakeSecretNameCatalog = AzCfg.Ui.Tests.Features.Browse.Fakes.FakeSecretNameCatalog;

namespace AzCfg.Ui.Tests.Features.PlanReview;

/// <summary>bUnit context of the Review plan tab: the real application service over a fake <see cref="IPlanFileService"/> and loader.</summary>
public abstract class PlanReviewContext : UiTestContext
{
    protected PlanReviewContext()
    {
        Loader = new StubLoader(() => Load);
        Time.SetUtcNow(Made.AddMinutes(12));
        Services.AddSingleton<IOperationRunner>(Runner);
        Services.AddSingleton<IPlanFileService>(Plans);
        Services.AddSingleton<IPlanFileLoader>(Loader);
        Services.AddSingleton<IWorkspaceService>(WorkspaceService);
        Services.AddSingleton<ISyncWorkflowService>(Workflow);
        Services.AddSingleton<ISecretNameCatalog>(SecretNames);
        Services.AddSingleton<IEnvironmentService>(new FakeEnvironmentService());
        Services.AddSingleton<IAzureStatusService>(new FakeAzureStatusService());
        Services.AddSingleton<TimeProvider>(Time);
        Services.AddScoped<WorkspaceState>();
        Services.AddScoped<ProjectSessions>();
        Services.AddScoped<TabsState>();
        Services.AddScoped<WorkbenchNavigator>();
        Services.AddScoped<EnvironmentLoader>();
        Services.AddScoped<PlanReviews>();
        Services.AddScoped<PlanReviewService>();
        Services.AddPlanReviewFeature();
        Workspace.SetEnvironments(new EnvironmentsSnapshot(null, [Dev, Stage, Prod]));
        Workspace.SetTree(new WorkspaceTree("C:/src", [], [Node(Binding())]));
        Providers = Render<FluentProviders>();
    }

    protected IRenderedComponent<FluentProviders> Providers { get; }

    internal FakeOperationRunner Runner { get; } = new();

    internal FakePlanFileService Plans { get; } = new();

    internal StubLoader Loader { get; }

    internal FakeWorkspaceService WorkspaceService { get; } = new();

    internal FakeSyncWorkflowService Workflow { get; } = new();

    internal FakeSecretNameCatalog SecretNames { get; } = new();

    protected FakeTimeProvider Time { get; } = new();

    protected PlanFileLoad Load { get; set; } = new(File(SetRow("A")), Binding(), null);

    protected WorkspaceState Workspace => Services.GetRequiredService<WorkspaceState>();

    protected TabsState Tabs => Services.GetRequiredService<TabsState>();

    protected PlanReviewService Service => Services.GetRequiredService<PlanReviewService>();

    protected PlanReviews Reviews => Services.GetRequiredService<PlanReviews>();

    /// <summary>Opens a plan file the way <c>azcfg ui --review</c> does and renders its tab (it makes the first check).</summary>
    protected async Task<IRenderedComponent<PlanReviewTab>> OpenFileAsync(string path = "C:/plans/plan.json")
    {
        await Service.OpenAsync(path, null, CancellationToken.None);
        return RenderTab();
    }

    protected IRenderedComponent<PlanReviewTab> RenderTab()
    {
        var tab = Tabs.Tabs.Single(t => t.Descriptor.Kind == TabKind.PlanReview);
        var cut = Render<PlanReviewTab>(p => p.Add(c => c.Tab, tab));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".az-plan-loading")));
        return cut;
    }

    protected PlanReviewState State => Reviews.Find(Tabs.Tabs.Single(t => t.Descriptor.Kind == TabKind.PlanReview).Descriptor.PlanId)!;

    protected static AngleSharp.Dom.IElement RowOf(IRenderedComponent<PlanReviewTab> cut, string key) => cut.Find($"tbody[data-key='{key}']");

    protected static AngleSharp.Dom.IElement BoxOf(IRenderedComponent<PlanReviewTab> cut, string key) => cut.Find($"input[aria-label='Select {key}']");

    protected static AngleSharp.Dom.IElement ButtonOf<T>(IRenderedComponent<T> cut, string startsWith)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll("fluent-button").First(b => b.TextContent.Trim().StartsWith(startsWith, StringComparison.Ordinal));

    protected static void ClickButton<T>(IRenderedComponent<T> cut, string text)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.WaitForAssertion(() => cut.FindAll("fluent-button").First(b => b.TextContent.Trim() == text).Click());
}
