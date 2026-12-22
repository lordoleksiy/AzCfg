using AzCfg.Ui.Application.Layout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace AzCfg.Ui.Components.KeyTree;

/// <summary>
/// Virtualized key tree grid (§2.5): a key column plus <see cref="Columns"/>. Columns are resizable (drag the header handle,
/// double-click resets; min widths Key 160 px, others 80 px) and can be hidden from the header context menu (Key always stays).
/// With a <see cref="GridId"/> and a registered <see cref="ILayoutStore"/>, widths and visibility are saved per grid and restored on
/// render; without them the changes live only in this instance.
/// </summary>
public sealed partial class KeyTreeGrid<TRow> : IAsyncDisposable
    where TRow : class
{
    public const int KeyMinWidth = 160;
    public const int ColumnMinWidth = 80;
    private const string KeyDefaultTrack = "minmax(240px, 1.2fr)";
    private const string ModulePath = "./Components/KeyTree/KeyTreeGrid.razor.js";

    private KeyTreeRow<TRow>[] _rows = [];
    private IReadOnlyList<KeyTreeColumn<TRow>> _visible = [];
    private bool _focusPending;
    private ElementReference _root;
    private UiLayout _layout = UiLayout.Empty;
    private string? _loadedGrid;
    private bool _layoutLoaded;
    private (double X, double Y)? _chooser;
    private bool _disposed;
    private DotNetObjectReference<KeyTreeGrid<TRow>>? _self;
    private IJSObjectReference? _module;
    private IJSObjectReference? _resizer;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    [Parameter, EditorRequired] public KeyTreeModel<TRow> Model { get; set; } = default!;

    /// <summary>Columns after the key column.</summary>
    [Parameter] public IReadOnlyList<KeyTreeColumn<TRow>> Columns { get; set; } = [];

    [Parameter] public string KeyHeader { get; set; } = "Key";

    [Parameter] public string AriaLabel { get; set; } = "Keys";

    /// <summary>Id of the saved column layout (<c>browse</c>, <c>browse-remote</c>, <c>compare</c>); null = not persisted.</summary>
    [Parameter] public string? GridId { get; set; }

    /// <summary>Path of the selected row.</summary>
    [Parameter] public string? SelectedPath { get; set; }

    [Parameter] public EventCallback<string?> SelectedPathChanged { get; set; }

    /// <summary>Raised with the row on double-click and on Enter.</summary>
    [Parameter] public EventCallback<KeyTreeRow<TRow>> OnActivate { get; set; }

    /// <summary>Highlights matches of this text in key names.</summary>
    [Parameter] public string? HighlightText { get; set; }

    private ILayoutStore? Store => Services.GetService<ILayoutStore>();

    private string LayoutGrid => GridId ?? string.Empty;

    private string KeyTrack => _layout.Column(LayoutGrid, KeyHeader)?.Width is { } width ? $"{width}px" : KeyDefaultTrack;

    private string GridColumns => string.Join(' ', _visible.Select(Track).Prepend(KeyTrack));

    /// <summary>
    /// Smallest width of a row: the px of every fixed track plus the minimum of each <c>minmax(Npx, …)</c> track (80 px for any
    /// other). Header and rows get it as <c>min-width</c>, so wide columns scroll horizontally instead of spilling into the inspector.
    /// </summary>
    internal string MinTotalWidth => $"{_visible.Select(Track).Prepend(KeyTrack).Sum(MinOf)}px";

    private static int MinOf(string track)
    {
        var text = track.StartsWith("minmax(", StringComparison.Ordinal) ? track["minmax(".Length..] : track;
        var px = text.IndexOf("px", StringComparison.Ordinal);
        return px > 0 && int.TryParse(text[..px], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : ColumnMinWidth;
    }

    private string Track(KeyTreeColumn<TRow> column) =>
        column.IsConfigurable && _layout.Column(LayoutGrid, column.LayoutKey)?.Width is { } width ? $"{width}px" : column.Width;

    private bool IsVisible(KeyTreeColumn<TRow> column) =>
        !column.IsConfigurable || (_layout.Column(LayoutGrid, column.LayoutKey)?.Visible ?? column.DefaultVisible);

    protected override async Task OnParametersSetAsync()
    {
        _rows = [.. Model.Flatten()];
        if (!_layoutLoaded || _loadedGrid != GridId)
        {
            _layoutLoaded = true;
            _loadedGrid = GridId;
            _layout = GridId is not null && Store is { } store ? await LoadLayoutAsync(store) : UiLayout.Empty;
        }

        _visible = [.. Columns.Where(IsVisible)];
    }

    private static async Task<UiLayout> LoadLayoutAsync(ILayoutStore store)
    {
        try
        {
            return await store.LoadAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return UiLayout.Empty;
        }
    }

    /// <summary>Sets a column's width in px (clamped to its minimum) and saves it; called by the resize handle's JS at drag end.</summary>
    [JSInvokable]
    public Task ResizeColumnAsync(string column, int width)
    {
        var min = column == KeyHeader ? KeyMinWidth : ColumnMinWidth;
        return ChangeColumnAsync(column, c => c with { Width = Math.Max(min, width) });
    }

    private Task ResetColumnAsync(string column) => ChangeColumnAsync(column, c => c with { Width = null });

    private Task ToggleColumnAsync(KeyTreeColumn<TRow> column)
    {
        var visible = IsVisible(column);
        return ChangeColumnAsync(column.LayoutKey, c => c with { Visible = !visible });
    }

    private async Task ChangeColumnAsync(string column, Func<ColumnLayout, ColumnLayout> change)
    {
        var defaultVisible = Columns.FirstOrDefault(c => c.LayoutKey == column)?.DefaultVisible ?? true;
        var updated = change(_layout.Column(LayoutGrid, column) ?? new ColumnLayout(null, defaultVisible));
        _layout = _layout.WithColumn(LayoutGrid, column, updated);
        _visible = [.. Columns.Where(IsVisible)];
        StateHasChanged();
        if (GridId is { } grid && Store is { } store)
        {
            try
            {
                await store.UpdateAsync(l => l.WithColumn(grid, column, updated), CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The layout is a convenience: a failed save keeps the change for this session only.
            }
        }
    }

    private void OpenChooser(MouseEventArgs e) => _chooser = (e.ClientX, e.ClientY);

    private void CloseChooser() => _chooser = null;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await AttachResizerAsync();
        }

        if (_focusPending && SelectedPath is not null)
        {
            _focusPending = false;
            var selector = $"[data-path=\"{SelectedPath.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"]";
            await using var element = await JS.InvokeAsync<IJSObjectReference>("document.querySelector", selector);
            if (element is not null)
            {
                await element.InvokeVoidAsync("focus");
            }
        }
    }

    private async Task AttachResizerAsync()
    {
        try
        {
            _self = DotNetObjectReference.Create(this);
            _module = await JS.InvokeAsync<IJSObjectReference>("import", ModulePath);
            if (_disposed)
            {
                // The grid closed while the module loaded: DisposeAsync ran before there was anything to release.
                if (_module is not null)
                {
                    await _module.DisposeAsync();
                }

                return;
            }

            if (_module is not null)
            {
                _resizer = await _module.InvokeAsync<IJSObjectReference>("attach", _root, _self);
            }
        }
        catch (JSDisconnectedException)
        {
        }
    }

    private async Task SelectAsync(KeyTreeRow<TRow> row, bool focus = false)
    {
        SelectedPath = row.Path;
        _focusPending = focus;
        await SelectedPathChanged.InvokeAsync(row.Path);
    }

    private void Toggle(KeyTreeRow<TRow> row)
    {
        Model.Toggle(row.Path);
        _rows = [.. Model.Flatten()];
    }

    private async Task OnKeyDownAsync(KeyboardEventArgs e, KeyTreeRow<TRow> row)
    {
        switch (e.Key)
        {
            case "ArrowDown":
                await MoveAsync(row, 1);
                break;
            case "ArrowUp":
                await MoveAsync(row, -1);
                break;
            case "ArrowRight" when row.HasChildren && !row.IsExpanded:
                Toggle(row);
                break;
            case "ArrowRight" when row.HasChildren:
                await MoveAsync(row, 1);
                break;
            case "ArrowLeft" when row.HasChildren && row.IsExpanded:
                Toggle(row);
                break;
            case "ArrowLeft":
                await MoveToParentAsync(row);
                break;
            case "Enter":
                await OnActivate.InvokeAsync(row);
                break;
        }
    }

    private async Task MoveAsync(KeyTreeRow<TRow> from, int delta)
    {
        var index = Array.FindIndex(_rows, r => r.Path == from.Path) + delta;
        if (index >= 0 && index < _rows.Length)
        {
            await SelectAsync(_rows[index], focus: true);
        }
    }

    private async Task MoveToParentAsync(KeyTreeRow<TRow> row)
    {
        var cut = row.Path.LastIndexOf(':');
        if (cut > 0 && _rows.FirstOrDefault(r => r.Path == row.Path[..cut]) is { } parent)
        {
            await SelectAsync(parent, focus: true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        try
        {
            if (_resizer is not null)
            {
                await _resizer.InvokeVoidAsync("dispose");
                await _resizer.DisposeAsync();
            }

            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
        }

        _self?.Dispose();
    }
}
