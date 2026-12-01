using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Components.KeyTree;
using AzCfg.Ui.Tests.Support;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Components.KeyTree;

public sealed class KeyTreeGridLayoutTests : UiTestContext
{
    private const string Grid = "browse";

    private readonly FakeLayoutStore _store = new();

    public KeyTreeGridLayoutTests() => Services.AddSingleton<ILayoutStore>(_store);

    private sealed record Item(string Key, string Value);

    private static KeyTreeModel<Item> Model() => new([new Item("Db:Host", "localhost"), new Item("Api", "on")], i => i.Key, null, true);

    private static IReadOnlyList<KeyTreeColumn<Item>> Columns() =>
    [
        new("Value", "1fr", row => b => b.AddContent(0, row.Item?.Value ?? "(group)")),
        new("Extra", "100px", row => b => b.AddContent(0, "extra-cell"), DefaultVisible: false),
        new(string.Empty, "32px", row => b => b.AddContent(0, "⋯")),
    ];

    private IRenderedComponent<KeyTreeGrid<Item>> RenderGrid(string? gridId = Grid) =>
        Render<KeyTreeGrid<Item>>(p => p.Add(g => g.Model, Model()).Add(g => g.Columns, Columns()).Add(g => g.GridId, gridId));

    private static string Template(IRenderedComponent<KeyTreeGrid<Item>> cut) => cut.Find(".az-keytree").GetAttribute("style") ?? string.Empty;

    private static List<string> Headers(IRenderedComponent<KeyTreeGrid<Item>> cut) =>
        [.. cut.FindAll(".az-keytree-header [role=columnheader]").Select(h => h.TextContent.Trim())];

    [Fact]
    public void Render_EachTitledHeaderHasAResizeHandle()
    {
        var cut = RenderGrid();
        var handles = cut.FindAll(".az-keytree-resize").Select(h => h.GetAttribute("data-column")).ToList();
        Assert.Equal(["Key", "Value"], handles);
    }

    [Theory]
    [InlineData("Key", 100, 160)]
    [InlineData("Key", 300, 300)]
    [InlineData("Value", 20, 80)]
    [InlineData("Value", 150, 150)]
    public async Task Resize_ClampsToTheMinimumAndPersistsPerGrid(string column, int requested, int expected)
    {
        var cut = RenderGrid();
        await cut.InvokeAsync(() => cut.Instance.ResizeColumnAsync(column, requested));
        Assert.Equal(expected, _store.Layout.Column(Grid, column)?.Width);
        Assert.Contains($"{expected}px", Template(cut), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DoubleClickHandle_ResetsToTheDefaultWidth()
    {
        var cut = RenderGrid();
        await cut.InvokeAsync(() => cut.Instance.ResizeColumnAsync("Value", 222));
        cut.Find(".az-keytree-resize[data-column='Value']").DoubleClick();
        Assert.Null(_store.Layout.Column(Grid, "Value")?.Width);
        Assert.DoesNotContain("222px", Template(cut), StringComparison.Ordinal);
        Assert.Contains("1fr", Template(cut), StringComparison.Ordinal);
    }

    [Fact]
    public void Render_RestoresSavedWidths()
    {
        _store.Layout = UiLayout.Empty.WithColumn(Grid, "Key", new ColumnLayout(310)).WithColumn(Grid, "Value", new ColumnLayout(140));
        var cut = RenderGrid();
        Assert.Equal("--az-keytree-cols: 310px 140px 32px; --az-keytree-minw: 482px", Template(cut));
    }

    [Fact]
    public void Render_MinWidthSumsFixedTracksAndMinmaxMinimums()
    {
        // Key default minmax(240px, 1.2fr) + Value 1fr (80) + actions 32px: wide columns scroll instead of spilling over.
        var cut = RenderGrid();
        Assert.EndsWith("--az-keytree-minw: 352px", Template(cut), StringComparison.Ordinal);
    }

    [Fact]
    public void Render_WidthsOfAnotherGridAreNotApplied()
    {
        _store.Layout = UiLayout.Empty.WithColumn("compare", "Key", new ColumnLayout(310));
        var cut = RenderGrid();
        Assert.DoesNotContain("310px", Template(cut), StringComparison.Ordinal);
    }

    [Fact]
    public void Chooser_OffersEveryTitledColumnExceptKey()
    {
        var cut = RenderGrid();
        cut.Find(".az-keytree-header").ContextMenu();
        var items = cut.FindAll("[role=menuitemcheckbox]").Select(i => i.TextContent.Trim()).ToList();
        Assert.Equal(["Value", "Extra"], items);
    }

    [Fact]
    public void Chooser_HidingAColumn_StopsRenderingItAndPersists()
    {
        var cut = RenderGrid();
        cut.Find(".az-keytree-header").ContextMenu();
        cut.FindAll("[role=menuitemcheckbox]").First(i => i.TextContent.Trim() == "Value").Click();
        Assert.DoesNotContain("Value", Headers(cut));
        Assert.DoesNotContain("localhost", cut.Markup, StringComparison.Ordinal);
        Assert.False(_store.Layout.Column(Grid, "Value")!.Visible);
    }

    [Fact]
    public void Column_DefaultVisibleFalse_IsHiddenUntilChosen()
    {
        var cut = RenderGrid();
        Assert.DoesNotContain("Extra", Headers(cut));
        Assert.DoesNotContain("extra-cell", cut.Markup, StringComparison.Ordinal);
        cut.Find(".az-keytree-header").ContextMenu();
        cut.FindAll("[role=menuitemcheckbox]").First(i => i.TextContent.Trim() == "Extra").Click();
        Assert.Contains("Extra", Headers(cut));
        Assert.Contains("extra-cell", cut.Markup, StringComparison.Ordinal);
        Assert.True(_store.Layout.Column(Grid, "Extra")!.Visible);
    }

    [Fact]
    public void Render_SavedHiddenColumn_IsNotRendered()
    {
        _store.Layout = UiLayout.Empty.WithColumn(Grid, "Value", new ColumnLayout(null, Visible: false));
        var cut = RenderGrid();
        Assert.DoesNotContain("Value", Headers(cut));
        Assert.Equal("--az-keytree-cols: minmax(240px, 1.2fr) 32px; --az-keytree-minw: 272px", Template(cut));
    }

    [Fact]
    public void Key_CannotBeHiddenEvenWhenSavedHidden()
    {
        _store.Layout = UiLayout.Empty.WithColumn(Grid, "Key", new ColumnLayout(null, Visible: false));
        var cut = RenderGrid();
        Assert.Contains("Key", Headers(cut));
    }

    [Fact]
    public async Task WithoutGridId_ChangesApplyButAreNotPersisted()
    {
        var cut = RenderGrid(gridId: null);
        await cut.InvokeAsync(() => cut.Instance.ResizeColumnAsync("Value", 200));
        Assert.Contains("200px", Template(cut), StringComparison.Ordinal);
        Assert.Equal(0, _store.Updates);
    }
}
