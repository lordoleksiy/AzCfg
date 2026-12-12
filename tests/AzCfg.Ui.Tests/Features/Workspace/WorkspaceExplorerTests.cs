using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Workspace;
using AzCfg.Ui.Shared;
using AzCfg.Ui.Tests.Features.Workspace.Fakes;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using static AzCfg.Ui.Tests.Features.Workspace.ShellFixtures;

namespace AzCfg.Ui.Tests.Features.Workspace;

/// <summary>S1a: the explorer filter box and chips, their persistence per workspace root, the manifest row and the target rows.</summary>
public sealed class WorkspaceExplorerTests : ShellContext
{
    private readonly FakeBindingFlow _binding = new();

    public WorkspaceExplorerTests() => Services.AddScoped<IBindingFlow>(_ => _binding);

    private static WorkspaceTree SampleTree() => Tree(
        [
            Solution("Shop", Node("Orders.Api", Binding("Orders.Api")), Node("Billing"), Node("Shop.Contracts", null, true)),
            Solution("Blog", Node("Blog.Web"), Node("Blog.Tests", null, true)),
        ],
        Node("Tools"));

    private static List<string> Texts(IRenderedComponent<WorkspaceSection> cut) =>
        [.. cut.FindComponents<FluentTreeItem>().Select(i => i.Instance.Text!)];

    private static IRenderedComponent<FluentTreeItem> Item(IRenderedComponent<WorkspaceSection> cut, string textStart) =>
        cut.FindComponents<FluentTreeItem>().First(i => i.Instance.Text!.StartsWith(textStart, StringComparison.Ordinal));

    private static void Type(IRenderedComponent<WorkspaceSection> cut, string text) => cut.Find("input.az-ws-filter").Input(text);

    private IRenderedComponent<WorkspaceSection> RenderSample()
    {
        SeedTree(SampleTree());
        return Render<WorkspaceSection>();
    }

    [Fact]
    public void Filter_Text_KeepsMatchingProjectsUnderTheirSolution()
    {
        var cut = RenderSample();

        Type(cut, "ORDERS");

        cut.WaitForAssertion(() => Assert.Equal(["Shop", "Orders.Api · dev"], Texts(cut)));
    }

    [Fact]
    public void Filter_SolutionName_ShowsItsProjects()
    {
        var cut = RenderSample();

        Type(cut, "blog");

        cut.WaitForAssertion(() => Assert.Equal(["Blog", "Blog.Web · unbound", "Blog.Tests"], Texts(cut)));
    }

    [Fact]
    public void Filter_Escape_ClearsTheText()
    {
        var cut = RenderSample();
        Type(cut, "orders");

        cut.Find("input.az-ws-filter").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        cut.WaitForAssertion(() => Assert.Contains("Tools · unbound", Texts(cut)));
        Assert.Equal(string.Empty, cut.Find("input.az-ws-filter").GetAttribute("value") ?? string.Empty);
        Assert.True(LayoutStore.Layout.ExplorerFor(Root).IsEmpty);
    }

    [Fact]
    public void Chips_AppsBoundShared_NarrowTheTreeAndShowPressedState()
    {
        var cut = RenderSample();

        Click(cut, "Apps");
        cut.WaitForAssertion(() => Assert.DoesNotContain("Shop.Contracts", Texts(cut)));
        Assert.Contains("Billing · unbound", Texts(cut));
        Assert.Equal("true", ButtonText(cut, "Apps").GetAttribute("aria-pressed"));

        Click(cut, "Bound");
        cut.WaitForAssertion(() => Assert.Equal(["Shop", "Orders.Api · dev"], Texts(cut)));

        Click(cut, "Shared");
        cut.WaitForAssertion(() => Assert.Contains("No projects match the filter", cut.Markup));
        Assert.Equal(new ExplorerFilter(null, true, true, true), LayoutStore.Layout.ExplorerFor(Root));
    }

    [Fact]
    public void Filter_IsPersistedPerWorkspaceRoot()
    {
        var cut = RenderSample();

        Type(cut, "orders");
        Click(cut, "Apps");

        cut.WaitForAssertion(() => Assert.Equal(new ExplorerFilter("orders", AppsOnly: true), LayoutStore.Layout.ExplorerFor(Root)));
        Assert.True(LayoutStore.Layout.ExplorerFor("C:/src/Blog").IsEmpty);
    }

    [Fact]
    public void Filter_SavedForTheRoot_IsRestoredWhenTheWorkspaceOpens()
    {
        LayoutStore.Layout = UiLayout.Empty.WithExplorer(Root, new ExplorerFilter("billing", BoundOnly: false));
        var cut = Render<WorkspaceSection>();

        cut.InvokeAsync(() => SeedTree(SampleTree()));

        cut.WaitForAssertion(() => Assert.Equal(["Shop", "Billing · unbound"], Texts(cut)));
        Assert.Equal("billing", cut.Find("input.az-ws-filter").GetAttribute("value"));
    }

    [Fact]
    public void Filter_NoMatch_ShowsEmptyStateWithClear()
    {
        var cut = RenderSample();
        Click(cut, "Apps");
        Type(cut, "zzz");

        cut.WaitForAssertion(() => Assert.Contains("No projects match ‘zzz’", cut.Markup));
        Click(cut, "Clear");

        cut.WaitForAssertion(() => Assert.Contains("Shop.Contracts", Texts(cut)));
        Assert.True(LayoutStore.Layout.ExplorerFor(Root).IsEmpty);
    }

    [Fact]
    public async Task FilterCommand_IsInThePaletteAndFocusesTheBox()
    {
        var cut = RenderSample();

        var command = Commands.All.Single(c => c.Id == CommandIds.WorkspaceFilter);
        Assert.Equal("Filter projects", command.Title);
        Assert.True(await cut.InvokeAsync(() => Commands.ExecuteAsync(CommandIds.WorkspaceFilter)));

        Assert.Contains(JSInterop.Invocations, i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ManifestRow_InProjectFolderOrAncestor_ShowsItsRelativePath()
    {
        var own = new ConfigFileInfo($"{Root}/Orders.Api/azcfg.json", ConfigFileKind.Manifest, null, true);
        var ancestor = new ConfigFileInfo($"{Root}/azcfg.json", ConfigFileKind.Manifest, null, true);
        var orders = Node("Orders.Api", Binding("Orders.Api"), false, own) with { ManifestPath = own.Path };
        SeedTree(Tree([Solution("Shop", orders, Node("Billing", null, false, ancestor))]));

        var cut = Render<WorkspaceSection>();

        Assert.Equal("azcfg.json · shared", Item(cut, "azcfg.json").Instance.Text);
        Assert.Contains("../azcfg.json", Texts(cut));
        Assert.Equal(own.Path, Item(cut, "azcfg.json").Instance.AdditionalAttributes!["title"]);
    }

    [Fact]
    public void TargetRows_AreHighlightedWithRoleBadges()
    {
        var files = new[] { File("Orders.Api", ConfigFileKind.AppSettings), File("Orders.Api", ConfigFileKind.AppSettingsLocal), File("Orders.Api", ConfigFileKind.UserSecrets) };
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api"), false, files))]));

        var cut = Render<WorkspaceSection>();

        var values = Item(cut, "appsettings.local.json");
        Assert.Contains("az-ws-target", values.Instance.Class);
        Assert.Equal(["values"], values.FindAll(".az-ws-role").Select(b => b.TextContent.Trim()));
        Assert.Equal(["secrets"], Item(cut, "user-secrets").FindAll(".az-ws-role").Select(b => b.TextContent.Trim()));
        var plain = Item(cut, "appsettings.json");
        Assert.DoesNotContain("az-ws-target", plain.Instance.Class ?? string.Empty);
        Assert.Empty(plain.FindAll(".az-ws-role"));
    }

    [Fact]
    public void TargetRow_BothValuesAndSecrets_ShowsBothBadges()
    {
        var binding = Binding("Orders.Api", values: LocalTargetKind.UserSecrets);
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", binding, false, File("Orders.Api", ConfigFileKind.UserSecrets)))]));

        var cut = Render<WorkspaceSection>();

        Assert.Equal(["values", "secrets"], Item(cut, "user-secrets").FindAll(".az-ws-role").Select(b => b.TextContent.Trim()));
    }

    [Fact]
    public async Task TargetRow_Click_OpensProjectInBrowseWithSourceFilter()
    {
        var files = new[] { File("Orders.Api", ConfigFileKind.AppSettings), File("Orders.Api", ConfigFileKind.AppSettingsLocal) };
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api"), false, files))]));
        var cut = Render<WorkspaceSection>();
        var session = Sessions.GetOrCreate(IdOf("Orders.Api"));
        session.SetMode(ProjectMode.Sync);

        var row = Item(cut, "appsettings.local.json");
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        Assert.Equal(new TabDescriptor(TabKind.Project, IdOf("Orders.Api")), Tabs.Tabs.Single().Descriptor);
        Assert.Equal(LocalSources.AppSettingsLocal, session.SourceFilter);
        Assert.Equal(ProjectMode.Browse, session.Mode);
    }

    [Fact]
    public async Task NonTargetAppSettingsRow_Click_OpensBrowseWithItsLayersFilter()
    {
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api"), false, File("Orders.Api", ConfigFileKind.AppSettings)))]));
        var cut = Render<WorkspaceSection>();
        var session = Sessions.GetOrCreate(IdOf("Orders.Api"));
        session.SetSourceFilter(LocalSources.UserSecrets);
        session.SetMode(ProjectMode.Sync);

        var row = Item(cut, "appsettings.json");
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        Assert.Equal(new TabDescriptor(TabKind.Project, IdOf("Orders.Api")), Tabs.Tabs.Single().Descriptor);
        Assert.Equal("appsettings.json", session.LayerFilter);
        Assert.Null(session.SourceFilter);
        Assert.Equal(ProjectMode.Browse, session.Mode);
        Assert.Equal("Development", session.RuntimeEnvironment);
    }

    [Fact]
    public async Task EnvironmentAppSettingsRow_Click_SetsTheRuntimeEnvironmentThatLoadsIt()
    {
        var staging = new ConfigFileInfo($"{Root}/Orders.Api/appsettings.Staging.json", ConfigFileKind.AppSettingsEnvironment, "Staging", true);
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api"), false, staging))]));
        var cut = Render<WorkspaceSection>();

        var row = Item(cut, "appsettings.Staging.json");
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        var session = Sessions.GetOrCreate(IdOf("Orders.Api"));
        Assert.Equal("appsettings.Staging.json", session.LayerFilter);
        Assert.Equal("Staging", session.RuntimeEnvironment);
    }

    [Fact]
    public async Task AppSettingsRow_Click_OpensItInTheFileLens()
    {
        var staging = new ConfigFileInfo($"{Root}/Orders.Api/appsettings.Staging.json", ConfigFileKind.AppSettingsEnvironment, "Staging", true);
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api"), false, staging))]));
        var cut = Render<WorkspaceSection>();

        var row = Item(cut, "appsettings.Staging.json");
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        var lens = Sessions.GetOrCreate(IdOf("Orders.Api")).LensFile;
        Assert.Equal((LocalTargetKind.AppSettings, "appsettings.Staging.json"), (lens!.Kind, lens.ResolvedFileName));
    }

    [Fact]
    public async Task AppSettingsJsonBoundAsValues_IsATargetRow_OpensSourceFilter()
    {
        var binding = Binding("Orders.Api", values: LocalTargetKind.AppSettings);
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", binding, false, File("Orders.Api", ConfigFileKind.AppSettings)))]));
        var cut = Render<WorkspaceSection>();

        var row = Item(cut, "appsettings.json");
        Assert.Equal(["values"], row.FindAll(".az-ws-role").Select(b => b.TextContent.Trim()));
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        var session = Sessions.GetOrCreate(IdOf("Orders.Api"));
        Assert.Equal(LocalSources.AppSettings, session.SourceFilter);
        Assert.Null(session.LayerFilter);
    }

    [Fact]
    public async Task UnboundProjectFileRow_Click_StartsTheBindWizardFirst()
    {
        SeedTree(Tree([Solution("Shop", Node("Billing", null, false, File("Billing", ConfigFileKind.AppSettings)))]));
        _binding.Result = false;
        var cut = Render<WorkspaceSection>();

        var row = Item(cut, "appsettings.json");
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        Assert.Equal([IdOf("Billing")], _binding.Calls);
        Assert.Empty(Tabs.Tabs);
    }

    [Fact]
    public async Task ManifestRow_Click_DoesNothing()
    {
        var own = new ConfigFileInfo($"{Root}/Orders.Api/azcfg.json", ConfigFileKind.Manifest, null, true);
        SeedTree(Tree([Solution("Shop", Node("Orders.Api", Binding("Orders.Api"), false, own))]));
        var cut = Render<WorkspaceSection>();
        var before = Tabs.Tabs.Select(t => t.Id).ToList(); // the only project was auto-opened (1.4.1)

        var row = Item(cut, "azcfg.json");
        await row.InvokeAsync(() => row.Instance.SelectedChanged.InvokeAsync(true));

        Assert.Equal(before, Tabs.Tabs.Select(t => t.Id));
    }
}
