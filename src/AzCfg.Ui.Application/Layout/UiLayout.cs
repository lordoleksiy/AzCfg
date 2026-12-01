using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Application.Layout;

/// <summary>
/// Persisted UI layout (<c>&lt;UiStatePaths.Root&gt;/ui/layout.json</c>): sidebar/inspector widths (<c>null</c> = default),
/// per-grid column settings <c>{ gridId: { column: ColumnLayout } }</c> (grid ids: <c>browse</c>, <c>browse-remote</c>,
/// <c>compare</c>; column = the column title) and the explorer filter per workspace root (full path).
/// Change it with the <c>With…</c> methods; they return a new instance.
/// </summary>
public sealed record UiLayout(
    int? SidebarWidth,
    int? InspectorWidth,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, ColumnLayout>> Grids,
    IReadOnlyDictionary<string, ExplorerFilter> Explorer)
{
    public static UiLayout Empty { get; } = new(
        null,
        null,
        new Dictionary<string, IReadOnlyDictionary<string, ColumnLayout>>(),
        new Dictionary<string, ExplorerFilter>());

    public ColumnLayout? Column(string gridId, string column) =>
        Grids.TryGetValue(gridId, out var columns) && columns.TryGetValue(column, out var layout) ? layout : null;

    /// <summary>
    /// The saved filter of <paramref name="rootPath"/> (full-path comparison, OS case rules); <see cref="ExplorerFilter.None"/>
    /// when none.
    /// </summary>
    public ExplorerFilter ExplorerFor(string rootPath) =>
        Explorer.FirstOrDefault(e => SameRoot(e.Key, rootPath)).Value ?? ExplorerFilter.None;

    public UiLayout WithSidebarWidth(int? width) => this with { SidebarWidth = width };

    public UiLayout WithInspectorWidth(int? width) => this with { InspectorWidth = width };

    public UiLayout WithColumn(string gridId, string column, ColumnLayout layout)
    {
        var grids = new Dictionary<string, IReadOnlyDictionary<string, ColumnLayout>>(Grids);
        var columns = Grids.TryGetValue(gridId, out var existing)
            ? new Dictionary<string, ColumnLayout>(existing)
            : [];
        columns[column] = layout;
        grids[gridId] = columns;
        return this with { Grids = grids };
    }

    /// <summary>An empty <paramref name="filter"/> removes the root's entry.</summary>
    public UiLayout WithExplorer(string rootPath, ExplorerFilter filter)
    {
        var explorer = Explorer.Where(e => !SameRoot(e.Key, rootPath)).ToDictionary(e => e.Key, e => e.Value);
        if (!filter.IsEmpty)
        {
            explorer[Normalize(rootPath)] = filter;
        }

        return this with { Explorer = explorer };
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(PathKeys.Full(path));

    private static bool SameRoot(string left, string right) => PathKeys.Comparer.Equals(Normalize(left), Normalize(right));
}
