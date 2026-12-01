using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Browse;
using Bunit;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Browse;

public sealed class BrowseSourceTests : BrowseContext
{
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, ProjectId, LocalFileFormat.NestedJson);

    private static IReadOnlyList<ConfigRow> Rows() =>
    [
        new("Db:Host", DiffKind.Unchanged, false, false, new LocalCell("h1", false, Values, ConfigScope.Service),
            new RemoteCell("h1", false, null, null, null, ConfigScope.Service, null, null)),
        Secret("Api:Key"),
        Plain("Remote:Only", "r", status: null),
    ];

    /// <summary>Values go to appsettings.local.json, secrets to user-secrets.</summary>
    private ProjectSession SeedTwoTargets(ProjectMode mode = ProjectMode.Browse)
    {
        var session = Seed(Rows(), mode: mode);
        Workspace.SetTree(new WorkspaceTree("C:/src", [], [Node(Binding() with { ValuesTarget = Values })]));
        return session;
    }

    private static List<string> Headers<T>(IRenderedComponent<T> cut)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        [.. cut.FindAll(".az-keytree-header [role=columnheader]").Select(h => h.TextContent.Trim())];

    private static string RowText<T>(IRenderedComponent<T> cut, string key)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.Find($"[data-path=\"{key}\"]").TextContent;

    [Fact]
    public void SourceColumn_IsOffByDefault()
    {
        var cut = RenderBrowse(SeedTwoTargets());
        Assert.DoesNotContain("Source", Headers(cut));
        Assert.DoesNotContain(LocalSources.AppSettingsLocal, RowText(cut, "Db:Host"), StringComparison.Ordinal);
    }

    [Fact]
    public void SourceColumn_WhenOn_ShowsTheFileNameOfTheLocalValue()
    {
        LayoutStore.Layout = UiLayout.Empty.WithColumn("browse", "Source", new ColumnLayout(null, Visible: true));
        var cut = RenderBrowse(SeedTwoTargets());
        Assert.Contains("Source", Headers(cut));
        Assert.Contains(LocalSources.AppSettingsLocal, RowText(cut, "Db:Host"), StringComparison.Ordinal);
        Assert.Contains(LocalSources.UserSecrets, RowText(cut, "Api:Key"), StringComparison.Ordinal);
        Assert.DoesNotContain(LocalSources.UserSecrets, RowText(cut, "Remote:Only"), StringComparison.Ordinal);
    }

    [Fact]
    public void Chooser_TurningSourceOn_PersistsUnderTheBrowseGrid()
    {
        var cut = RenderBrowse(SeedTwoTargets());
        cut.Find(".az-keytree-header").ContextMenu();
        cut.FindAll("[role=menuitemcheckbox]").First(i => i.TextContent.Trim() == "Source").Click();
        Assert.True(LayoutStore.Layout.Column("browse", "Source")!.Visible);
        Assert.Contains("Source", Headers(cut));
    }

    [Fact]
    public void SourceDropdown_OffersAllAndEachBoundTargetOnce()
    {
        var cut = RenderBrowse(SeedTwoTargets());
        var options = cut.FindAll("select[aria-label=Source] option").Select(o => o.GetAttribute("value")).ToList();
        Assert.Equal(["", LocalSources.AppSettingsLocal, LocalSources.UserSecrets], options);
    }

    [Fact]
    public void SourceDropdown_SameTargetForValuesAndSecrets_IsOfferedOnce()
    {
        var cut = RenderBrowse(Seed(Rows()));
        var options = cut.FindAll("select[aria-label=Source] option").Select(o => o.GetAttribute("value")).ToList();
        Assert.Equal(["", LocalSources.UserSecrets], options);
    }

    [Fact]
    public void SourceFilter_LimitsRowsToThatSourceAndShowsAChip()
    {
        var session = SeedTwoTargets();
        var cut = RenderBrowse(session);
        cut.Find("select[aria-label=Source]").Change(LocalSources.UserSecrets);
        Assert.Equal(LocalSources.UserSecrets, session.SourceFilter);
        Assert.NotEmpty(cut.FindAll("[data-path=\"Api:Key\"]"));
        Assert.Empty(cut.FindAll("[data-path=\"Db:Host\"]"));
        Assert.Empty(cut.FindAll("[data-path=\"Remote:Only\"]"));
        Assert.Contains(LocalSources.UserSecrets, cut.Find(".az-browse-chip").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ChipRemoval_ClearsTheFilter()
    {
        var session = SeedTwoTargets();
        session.SetSourceFilter(LocalSources.AppSettingsLocal);
        var cut = RenderBrowse(session);
        Assert.Empty(cut.FindAll("[data-path=\"Api:Key\"]"));
        cut.Find("[aria-label='Clear source filter']").Click();
        Assert.Null(session.SourceFilter);
        Assert.Empty(cut.FindAll(".az-browse-chip"));
        Assert.NotEmpty(cut.FindAll("[data-path=\"Api:Key\"]"));
        Assert.NotEmpty(cut.FindAll("[data-path=\"Db:Host\"]"));
    }

    [Fact]
    public void SourceFilter_SurvivesAModeSwitch()
    {
        var session = SeedTwoTargets();
        var cut = RenderTab(session);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("select[aria-label=Source]")));
        cut.Find("select[aria-label=Source]").Change(LocalSources.AppSettingsLocal);
        cut.InvokeAsync(() => session.SetMode(ProjectMode.Compare));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("select[aria-label=Source]")));
        cut.InvokeAsync(() => session.SetMode(ProjectMode.Browse));
        cut.WaitForAssertion(() =>
        {
            Assert.NotEmpty(cut.FindAll("[data-path=\"Db:Host\"]"));
            Assert.Empty(cut.FindAll("[data-path=\"Api:Key\"]"));
            Assert.Contains(LocalSources.AppSettingsLocal, cut.Find(".az-browse-chip").TextContent, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void RemoteOnlyView_HasNoSourceDropdownAndUsesTheRemoteGrid()
    {
        LayoutStore.Layout = UiLayout.Empty.WithColumn("browse-remote", "Status", new ColumnLayout(null, Visible: false));
        var session = Seed(Rows(), env: "prod");
        session.SetSourceFilter(LocalSources.UserSecrets);
        var cut = RenderBrowse(session);
        Assert.Empty(cut.FindAll("select[aria-label=Source]"));
        Assert.DoesNotContain("Status", Headers(cut));
        Assert.NotEmpty(cut.FindAll("[data-path=\"Remote:Only\"]"));
    }
}
