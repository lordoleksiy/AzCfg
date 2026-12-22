using AngleSharp.Dom;
using AzCfg.Core.Health;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.Map;
using AzCfg.Ui.Application.Security;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Environments;
using AzCfg.Ui.Features.Map;
using AzCfg.Ui.Tests.Application.Map;
using AzCfg.Ui.Tests.Features.Workspace;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static AzCfg.Ui.Tests.Features.Workspace.ShellFixtures;

namespace AzCfg.Ui.Tests.Features.Map;

/// <summary>The environment map tab (ADR 0023 D9) over a fake map service: what a cell, the inspector and the secrets view say.</summary>
public sealed class MapTabTests : ShellContext
{
    private readonly FakeEnvironmentMapService _maps = new() { Map = MapFixtures.Sample() };

    public MapTabTests()
    {
        Services.AddSingleton<IEnvironmentMapService>(_maps);
        Services.AddScoped<MapProjectOpener>();
        Services.AddMapFeature();
    }

    private IRenderedComponent<MapTab> RenderMap(bool seed = true)
    {
        _ = Providers;
        if (seed)
        {
            SeedEnvironments();
        }

        return Render<MapTab>(p => p.Add(t => t.Tab, new WorkbenchTab(Guid.NewGuid(), new TabDescriptor(TabKind.Map), "Environment map", false, false)));
    }

    private static IElement Row(IRenderedComponent<MapTab> cut, string key) => cut.Find($".az-map-row[data-path='{key}']");

    private static string[] Cells(IRenderedComponent<MapTab> cut, string key) =>
        [.. Row(cut, key).QuerySelectorAll(".az-map-cell").Select(c => string.Join(' ', c.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))];

    private static void Expand(IRenderedComponent<MapTab> cut, string service) => cut.Find($".az-map-group[data-service='{service}'] .az-map-group-toggle").Click();

    [Fact]
    public void Render_AllServices_ShowsCollapsedGroupsWithTheirCounts()
    {
        var cut = RenderMap();
        Assert.Equal(["global", "orders", "billing"], cut.FindAll(".az-map-group").Select(g => g.GetAttribute("data-service")));
        Assert.Empty(cut.FindAll(".az-map-row"));
        Assert.Contains("5 keys · 1 missing · 1 different", cut.Find(".az-map-group[data-service='orders']").TextContent);
        var read = Assert.Single(_maps.Reads);
        Assert.Equal(["dev", "prod"], read.Environments);
        Assert.False(read.Secrets);
    }

    [Fact]
    public void Expand_Service_ShowsMissingDifferentAndSecretCells()
    {
        var cut = RenderMap();
        Expand(cut, "orders");
        Assert.Equal(["on", "missing"], Cells(cut, "Feature:New")[1..]);
        Assert.Equal(["1", "1", "2≠"], Cells(cut, "Db:Port"));
        Assert.Contains("orders--Db--Password", Cells(cut, "Db:Password")[1]);
        Assert.Contains("ignored", Row(cut, "Skip:Me").ClassList);
    }

    [Fact]
    public void Render_LocalSecret_ShowsTheMaskOnly()
    {
        // the builder never fills Plain for a secret; were it filled, the view still must not show it
        var leaking = new MapCell(MapRelation.NotCompared) { IsSecret = true, Plain = MapFixtures.Sentinel, Source = "secrets.json" };
        _maps.Map = MapFixtures.Map(MapFixtures.Service("orders", null, MapFixtures.Row("Db:Password", leaking, MapFixtures.Secret("s"), MapFixtures.Secret("s"))));
        var cut = RenderMap();
        Expand(cut, "orders");
        Row(cut, "Db:Password").QuerySelector(".az-map-keycell")!.Click();
        Assert.Contains(SecretPolicy.Mask, Cells(cut, "Db:Password")[0]);
        Assert.DoesNotContain(MapFixtures.Sentinel, cut.Markup);
    }

    [Fact]
    public void Render_PlainValueOfASecretLikeKey_IsMaskedInTheGridAndTheInspector()
    {
        _maps.Map = MapFixtures.Map(MapFixtures.Service("orders", null,
            MapFixtures.Row("Admin:Password", null, MapFixtures.Plain(MapFixtures.Sentinel), MapFixtures.Secret("admin", MapRelation.Different))));
        var cut = RenderMap();
        Expand(cut, "orders");
        Row(cut, "Admin:Password").QuerySelector(".az-map-keycell")!.Click();
        Assert.Equal(SecretPolicy.Mask, Cells(cut, "Admin:Password")[1]);
        Assert.Contains(SecretPolicy.Mask, cut.Find(".az-map-detail[data-column='dev']").TextContent);
        Assert.DoesNotContain(MapFixtures.Sentinel, cut.Markup);
    }

    [Fact]
    public void Render_UnreadableEnvironment_SaysWhyAndKeepsTheOthers()
    {
        _maps.Map = new EnvironmentMap(MapFixtures.Columns(EnvironmentAccess.Forbidden),
            [MapFixtures.Service("orders", null, MapFixtures.Row("Url", null, MapFixtures.Plain("u"), MapFixtures.Unavailable()))]);
        var cut = RenderMap();
        Expand(cut, "orders");
        Assert.Contains("no access to prod", cut.Find(".az-map-headcell[data-column='prod']").TextContent);
        Assert.Equal(["u", "unavailable"], Cells(cut, "Url")[1..]);
    }

    [Fact]
    public void Filter_Missing_ExpandsTheMatchesAndHidesOtherServices()
    {
        var cut = RenderMap();
        ButtonText(cut, "Missing").Click();
        Assert.Equal(["orders"], cut.FindAll(".az-map-group").Select(g => g.GetAttribute("data-service")));
        Assert.Equal(["Feature:New"], cut.FindAll(".az-map-row").Select(r => r.GetAttribute("data-path")));
        ButtonText(cut, "Missing").Click();
        Assert.Empty(cut.FindAll(".az-map-row"));
    }

    [Fact]
    public void Filter_Text_NoMatch_SaysSo()
    {
        var cut = RenderMap();
        cut.Find(".az-map-search").Input("nothing-like-this");
        Assert.Contains("No keys match the filters", cut.Markup);
    }

    [Fact]
    public void Picker_ChoosingAService_ShowsOnlyItExpanded()
    {
        var cut = RenderMap();
        ButtonText(cut, "Services: all").Click();
        cut.FindAll(".az-map-picker-item").Single(i => i.TextContent.Trim() == "billing").QuerySelector("input")!.Change(true);
        Assert.Equal(["billing"], cut.FindAll(".az-map-group").Select(g => g.GetAttribute("data-service")));
        Assert.Equal("Url", cut.Find(".az-map-row").GetAttribute("data-path"));
    }

    [Fact]
    public void Inspector_Secret_SaysSameReferenceNeverSameValue()
    {
        var cut = RenderMap();
        Expand(cut, "orders");
        Row(cut, "Db:Password").QuerySelector(".az-map-keycell")!.Click();
        var prod = cut.Find(".az-map-detail[data-column='prod']").TextContent;
        Assert.Contains("same reference", prod);
        Assert.Contains("kv-dev.vault.azure.net", prod);
        Assert.DoesNotContain("same value", cut.Markup);
    }

    [Fact]
    public void OpenProject_OutsideTheWorkspace_OpensItsFolderThenTheTab()
    {
        var node = Node("Orders", Binding("Orders"));
        _maps.Map = MapFixtures.Map(MapFixtures.Service("orders", new MapProject($"{Root}/Orders", node.Id), MapFixtures.Row("Url", null, MapFixtures.Plain("u"), MapFixtures.Plain("u"))));
        WorkspaceService.Tree = Tree([], node);
        var cut = RenderMap();
        ButtonText(cut, "Open project").Click();
        cut.WaitForAssertion(() => Assert.Contains(Tabs.Tabs, t => t.Descriptor.Kind == TabKind.Project));
        Assert.Equal($"{Root}/Orders", Assert.Single(WorkspaceService.Opened).Replace('\\', '/'));
    }

    [Fact]
    public void OpenProject_InTheWorkspace_DoesNotOpenAFolderAgain()
    {
        var node = Node("Orders", Binding("Orders"));
        _maps.Map = MapFixtures.Map(MapFixtures.Service("orders", new MapProject($"{Root}/Orders", node.Id)));
        SeedTree(Tree([], node));
        var cut = RenderMap();
        ButtonText(cut, "Open project").Click();
        cut.WaitForAssertion(() => Assert.Contains(Tabs.Tabs, t => t.Descriptor.Kind == TabKind.Project));
        Assert.Empty(WorkspaceService.Opened);
    }

    [Fact]
    public void Unreferenced_IsReadOnDemand_AndWarnsAboutUnreadSources()
    {
        _maps.Secrets = new MapSecrets(
            [new MapVault(MapFixtures.Vault, EnvironmentAccess.Ok, null, 3, [new SecretNameInfo("old-key", true)])],
            ["prod"]);
        var cut = RenderMap();
        Assert.DoesNotContain(_maps.Reads, r => r.Secrets);
        ButtonText(cut, "Unreferenced secrets").Click();
        cut.WaitForAssertion(() => Assert.Contains("old-key", cut.Markup));
        Assert.Contains("1 of 3 secrets", cut.Markup);
        Assert.Contains("Could not read prod", cut.Markup);
        Assert.Contains(MapWording.Unreferenced, cut.Markup);
        Assert.DoesNotContain("unused", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnvironmentsChange_WhileListingSecrets_DoesNotLeaveTheMapBusy()
    {
        _maps.SecretsGate = new TaskCompletionSource();
        var cut = RenderMap();
        ButtonText(cut, "Unreferenced secrets").Click();
        ButtonText(cut, "Keys").Click();
        cut.InvokeAsync(() => Workspace.SetEnvironments(new EnvironmentsSnapshot(Profile(Dev), [Dev])));
        cut.WaitForAssertion(() => Assert.Equal(["dev"], _maps.Reads[^1].Environments));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".az-map-progress")));
        Assert.False(ButtonText(cut, "Refresh").HasAttribute("disabled"));
    }

    [Fact]
    public void Refresh_AfterAFailure_ReadsAgain()
    {
        _maps.Failure = new InvalidOperationException("boom");
        var cut = RenderMap();
        Assert.Contains("Reading the map failed", cut.Markup);
        _maps.Failure = null;
        ButtonText(cut, "Refresh").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".az-map-group").Count));
    }

    [Fact]
    public void Render_NoEnvironments_OffersTheSetup()
    {
        EnvService.Snapshot = new EnvironmentsSnapshot(null, []);
        var cut = RenderMap();
        Assert.Contains("Set up environments to see the map", cut.Markup);
        Assert.Empty(_maps.Reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Wizard_Done_OpensTheMapOnlyAfterTheFirstSetup(bool first)
    {
        _ = Providers;
        if (first)
        {
            EnvService.Snapshot = new EnvironmentsSnapshot(null, []);
        }

        SeedEnvironments();
        EnvService.Candidates = [new EnvironmentCandidate("dev", new AzureResource("dev", "appcs-dev", new Uri("https://dev.azconfig.io"), "sub", "rg", new Dictionary<string, string>()), false)];
        var cut = Render<EnvironmentSetupWizard>();
        for (var i = 0; i < 3; i++)
        {
            cut.Find(".fluent-wizard-buttons fluent-button[appearance=primary]").Click();
        }

        cut.WaitForAssertion(() => Assert.Single(EnvService.Saved));
        Assert.Equal(first, Tabs.Tabs.Any(t => t.Descriptor.Kind == TabKind.Map));
    }
}
