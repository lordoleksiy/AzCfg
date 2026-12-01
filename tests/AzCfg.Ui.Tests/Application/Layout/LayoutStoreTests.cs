using AzCfg.Ui.Application.Layout;

namespace AzCfg.Ui.Tests.Application.Layout;

public sealed class LayoutStoreTests : IDisposable
{
    private readonly string _state = Path.Combine(Path.GetTempPath(), $"azcfg-layout-{Guid.NewGuid():N}");

    private string File_ => Path.Combine(_state, "ui", "layout.json");

    private LayoutStore Store() => new(_state);

    public void Dispose()
    {
        if (Directory.Exists(_state))
        {
            Directory.Delete(_state, true);
        }
    }

    [Fact]
    public async Task LoadAsync_NoFile_Defaults()
    {
        var layout = await Store().LoadAsync(default);

        Assert.Null(layout.SidebarWidth);
        Assert.Null(layout.InspectorWidth);
        Assert.Empty(layout.Grids);
        Assert.Empty(layout.Explorer);
    }

    [Fact]
    public async Task LoadAsync_CorruptFile_Defaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        await File.WriteAllTextAsync(File_, "{ not json");

        var layout = await Store().LoadAsync(default);

        Assert.Empty(layout.Grids);
    }

    [Fact]
    public async Task UpdateAsync_Roundtrips_WidthsColumnsAndExplorer()
    {
        var root = Path.Combine(_state, "repos", "Crm");
        await Store().UpdateAsync(l => l
            .WithSidebarWidth(300)
            .WithInspectorWidth(400)
            .WithColumn("browse", "Key", new ColumnLayout(220, true))
            .WithColumn("browse", "Source", new ColumnLayout(null, false))
            .WithExplorer(root, new ExplorerFilter("crm", AppsOnly: true, BoundOnly: false, SharedOnly: true)), default);

        var layout = await Store().LoadAsync(default);

        Assert.True(File.Exists(File_));
        Assert.Equal((300, 400), (layout.SidebarWidth, layout.InspectorWidth));
        Assert.Equal(new ColumnLayout(220, true), layout.Column("browse", "Key"));
        Assert.Equal(new ColumnLayout(null, false), layout.Column("browse", "Source"));
        Assert.Null(layout.Column("compare", "Key"));
        Assert.Equal(new ExplorerFilter("crm", true, false, true), layout.ExplorerFor(root));
    }

    [Fact]
    public async Task UpdateAsync_KeepsOtherEntries()
    {
        var store = Store();
        await store.UpdateAsync(l => l.WithColumn("browse", "Key", new ColumnLayout(200, true)), default);
        await store.UpdateAsync(l => l.WithColumn("compare", "Key", new ColumnLayout(180, true)), default);
        await store.UpdateAsync(l => l.WithColumn("browse", "Local", new ColumnLayout(90, true)), default);

        var layout = await store.LoadAsync(default);

        Assert.Equal(200, layout.Column("browse", "Key")!.Width);
        Assert.Equal(90, layout.Column("browse", "Local")!.Width);
        Assert.Equal(180, layout.Column("compare", "Key")!.Width);
    }

    [Fact]
    public void ExplorerFor_RootDifferentCaseOrSlash_Found()
    {
        var root = Path.Combine(_state, "repos", "Crm");
        var layout = UiLayout.Empty.WithExplorer(root, new ExplorerFilter("x"));

        Assert.Equal("x", layout.ExplorerFor(root + Path.DirectorySeparatorChar)?.Text);
        Assert.Equal(ExplorerFilter.None, UiLayout.Empty.ExplorerFor(root));
    }
}
