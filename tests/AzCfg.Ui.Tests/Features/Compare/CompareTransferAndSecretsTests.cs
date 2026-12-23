using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Compare;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Tests.Components.KeyTree;
using AzCfg.Ui.Tests.Features.Compare.Fakes;
using AzCfg.Ui.Tests.Support;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using FakeSecretNameCatalog = AzCfg.Ui.Tests.Features.Browse.Fakes.FakeSecretNameCatalog;

namespace AzCfg.Ui.Tests.Features.Compare;

/// <summary>ADR 0024 D7, D8 in Compare: <i>Prepare transfer</i>, <i>Compare secret values</i> and the "same secret" hint.</summary>
public sealed class CompareTransferAndSecretsTests : UiTestContext
{
    private const string Sentinel = "AZCFG-TEST-SECRET-7f3a";

    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly ConfigEnvironment Stage = new("stage", new Uri("https://stage.azconfig.io"), null, false);

    private readonly FakeCompareService _compare = new();
    private readonly RecordingOpener _opener = new();
    private readonly WorkspaceState _workspace = new();
    private readonly ProjectSession _session;

    public CompareTransferAndSecretsTests()
    {
        Services.AddSingleton<ICompareService>(_compare);
        Services.AddSingleton<ISecretNameCatalog>(new FakeSecretNameCatalog());
        Services.AddSingleton<IRemoteService>(new AzCfg.Ui.Tests.Features.Project.Fakes.FakeRemoteService());
        Services.AddSingleton<IOperationRunner>(new FakeOperationRunner());
        Services.AddSingleton<IPlanReviewOpener>(_opener);
        Services.AddSingleton(_workspace);
        Services.AddScoped<LayoutState>();
        Services.AddSingleton<ILayoutStore>(new FakeLayoutStore());
        CompareCopyServices.Add(Services);
        Providers = Render<FluentProviders>();
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, "C:/src/Crm/Crm.csproj", LocalFileFormat.NestedJson);
        var node = new ProjectNode(new WorkspaceProject(new ProjectInfo("C:/src/Crm", "C:/src/Crm/Crm.csproj", "Crm", false, null), []),
            new ProjectBinding("C:/src/Crm", "crm", target, target, new Dictionary<string, Uri>(), "dev"));
        _workspace.SetTree(new WorkspaceTree("C:/src", [], [node]));
        _workspace.SetEnvironments(new EnvironmentsSnapshot(new UserProfile([Dev, Stage]), [Dev, Stage]));
        _session = new ProjectSession(node.Id);
        _session.SetEnvironment("stage");
        _session.SetMode(ProjectMode.Compare);
        _compare.Rows =
        [
            new("Api:Key", CompareResult.Same, Secret("crm--Api--Key"), Secret("crm--Api--Key")) { SameSecret = true },
            new("Db:Pass", CompareResult.Different, Secret("crm--Db--Pass"), Secret("crm--Db--Pass2")),
            new("Db:Host", CompareResult.Different, Plain("a"), Plain("b")),
        ];
    }

    private IRenderedComponent<FluentProviders> Providers { get; }

    private static CompareCell Plain(string value) => new(value, false, null, ConfigScope.Service, null);

    private static CompareCell Secret(string name) => new(null, true, name, ConfigScope.Service, null);

    private IRenderedComponent<CompareView> RenderView() => Render<CompareView>(p => p.Add(c => c.Session, _session));

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<CompareView> cut, string text) =>
        cut.FindAll("fluent-button").First(b => b.TextContent.Trim() == text);

    private void EnvironmentsOnBothSides()
    {
        // The defaults are dev (active) against stage; make sure of it for the tests below.
        _session.SetComparison(new CompareSide.Environment(Dev), new CompareSide.Environment(Stage), null);
    }

    [Fact]
    public void PrepareTransfer_TwoEnvironments_IsEnabled_AndOpensThePlanOfLeftToRight()
    {
        EnvironmentsOnBothSides();
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));

        Assert.False(Button(cut, "Prepare transfer").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll(".az-compare-why"));
        Button(cut, "Prepare transfer").Click();

        cut.WaitForAssertion(() => Assert.Single(_opener.Transfers));
        Assert.Equal((new CompareSide.Environment(Dev), new CompareSide.Environment(Stage)), _opener.Transfers[0]);
    }

    [Fact]
    public void PrepareTransfer_ALocalSide_IsDisabled_AndSaysWhy()
    {
        var cut = RenderView(); // dev (active) is selected: Local ↔ dev
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));
        _session.SetComparison(new CompareSide.Local(), new CompareSide.Environment(Stage), null);
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));

        Assert.True(Button(cut, "Prepare transfer").HasAttribute("disabled"));
        Assert.True(Button(cut, "Compare secret values").HasAttribute("disabled"));
        Assert.Equal("Needs two environments; Local is not one.", cut.Find(".az-compare-why").TextContent);
        Assert.Equal("Needs two environments; Local is not one.", Button(cut, "Prepare transfer").GetAttribute("title"));
    }

    [Fact]
    public void PrepareTransfer_ARemoteSide_IsDisabled_AndSaysWhy()
    {
        var func = Stage with { Remote = new AzCfg.Core.Remotes.BoundRemote("func", AzCfg.Core.Remotes.RemoteResolver.ParseLocation("/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/app")) };
        _session.SetComparison(new CompareSide.Environment(Dev), new CompareSide.Environment(func), null);
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));

        Assert.True(Button(cut, "Prepare transfer").HasAttribute("disabled"));
        Assert.Contains("env@remote", cut.Find(".az-compare-why").TextContent);
    }

    [Fact]
    public void PrepareTransfer_WhenItCannotBeMade_ToastsTheReason()
    {
        EnvironmentsOnBothSides();
        _opener.Error = "The store is not reachable.";
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));

        Button(cut, "Prepare transfer").Click();

        Providers.WaitForAssertion(() => Assert.Contains("Could not prepare the transfer: The store is not reachable.", Providers.Markup));
    }

    [Fact]
    public void CompareSecretValues_SaysItReadsTheSecretsFirst_AndNothingRunsUntilConfirmed()
    {
        EnvironmentsOnBothSides();
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));
        _compare.Calls.Clear();

        Button(cut, "Compare secret values").Click();

        Providers.WaitForAssertion(() => Assert.Contains("reads the secrets of dev and stage from their Key Vaults", Providers.Markup));
        Assert.Contains("Key Vault logs", Providers.Markup);
        Assert.Empty(_compare.Options);
        ClickProvider("Cancel");
        Assert.Empty(_compare.Options);
        Assert.False(_session.Comparison!.SecretValuesCompared);
    }

    [Fact]
    public void CompareSecretValues_Confirmed_ShowsSameDifferentUnreadable_NeverAValue()
    {
        EnvironmentsOnBothSides();
        _compare.SecretValueRows =
        [
            new("Api:Key", CompareResult.Same, Secret("crm--Api--Key"), Secret("crm--Api--Key")) { SameSecret = true, SecretValues = SecretValueComparison.Same },
            new("Db:Pass", CompareResult.Different, Secret("crm--Db--Pass"), Secret("crm--Db--Pass2")) { SecretValues = SecretValueComparison.Different },
            new("Tls:Key", CompareResult.Same, Secret("crm--Tls--Key"), Secret("crm--Tls--Key")) { SecretValues = SecretValueComparison.Unreadable },
            new("Db:Host", CompareResult.Different, Plain("a"), Plain("b")),
        ];
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));
        Assert.Empty(cut.FindAll(".az-compare-secret-value"));

        Button(cut, "Compare secret values").Click();
        Providers.WaitForAssertion(() => ClickProvider("Read and compare"));

        cut.WaitForAssertion(() => Assert.Equal(new CompareOptions(SecretValues: true), Assert.Single(_compare.Options)));
        // "Differences only": a different or unreadable secret value is a difference although the reference is the same
        cut.WaitForAssertion(() => Assert.Equal(["different value", "unreadable"], cut.FindAll(".az-compare-secret-value").Select(e => e.TextContent.Trim())));
        Button(cut, "Differences only").Click();
        Assert.Equal(["same value", "different value", "unreadable"], cut.FindAll(".az-compare-secret-value").Select(e => e.TextContent.Trim()));
        Assert.Contains("secret values compared", cut.Find(".az-compare-counts").TextContent);
        Assert.True(_session.Comparison!.SecretValuesCompared);
        Assert.DoesNotContain(Sentinel, cut.Markup);
    }

    [Fact]
    public void CompareSecretValues_WhenItFails_ToastsAndKeepsTheComparison()
    {
        EnvironmentsOnBothSides();
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));
        _compare.Failure = new InvalidOperationException("no access");

        Button(cut, "Compare secret values").Click();
        Providers.WaitForAssertion(() => ClickProvider("Read and compare"));

        Providers.WaitForAssertion(() => Assert.Contains("Could not compare the secret values", Providers.Markup));
        Assert.NotNull(_session.Comparison);
    }

    [Fact]
    public void SameSecret_IsAHintOnTheRightCell_NotAWarning()
    {
        EnvironmentsOnBothSides();
        var cut = RenderView();
        cut.WaitForAssertion(() => Assert.NotNull(_session.Comparison));
        Button(cut, "Differences only").Click(); // the equal keys are shown too

        Assert.Single(cut.FindAll(".az-compare-same-secret"));
        Assert.Equal("same secret", cut.Find(".az-compare-same-secret").TextContent.Trim());
        Assert.Empty(cut.FindAll(".az-compare-warning"));
    }

    [Fact]
    public void Describe_NamesTheSecretComparisonResult()
    {
        var row = new CompareRow("K", CompareResult.Same, Secret("a"), Secret("a")) { SecretValues = SecretValueComparison.Different };

        Assert.Equal("different value (both secrets were read and compared)", CompareSides.Describe(row, new CompareSide.Environment(Dev), new CompareSide.Environment(Stage)));
    }

    private void ClickProvider(string text) => Providers.FindAll("fluent-button").First(b => b.TextContent.Trim() == text).Click();

    private sealed class RecordingOpener : IPlanReviewOpener
    {
        public string? Error { get; set; }

        public List<(CompareSide Left, CompareSide Right)> Transfers { get; } = [];

        public Task OpenFileAsync(string path, string? preferPath, CancellationToken ct) => Task.CompletedTask;

        public Task<string?> OpenTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct)
        {
            Transfers.Add((left, right));
            return Task.FromResult(Error);
        }
    }
}
