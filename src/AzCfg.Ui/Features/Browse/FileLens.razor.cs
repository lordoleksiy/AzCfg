using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.FileLens;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Components.Editors;
using AzCfg.Ui.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Browse;

/// <summary>
/// The Browse File lens (ADR 0021 D1): one file of the project file set as its real text in a read-only editor with gutter marks from the
/// key model; a click on a marked line selects the key in the shared inspector, and selecting a key elsewhere reveals its line. The text is
/// read through <see cref="ILocalFileText"/> (masked server-side) again whenever the Browse view or the file changes.
/// </summary>
public sealed partial class FileLens : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private CodeEditor? _editor;
    private IReadOnlyList<LocalTargetBinding> _files = [];
    private LocalFileText? _text;
    private IReadOnlyList<FileLensMark> _marks = [];
    private IReadOnlyList<EditorLineMark>? _editorMarks;
    private string? _error;
    private (LocalTargetBinding File, object? View)? _readFor;
    private (IReadOnlyList<ConfigRow> Rows, IReadOnlySet<string> Drafts)? _marksFor;
    private string? _revealed;

    [Inject] private ILocalFileText FileText { get; set; } = default!;

    [Inject] private IProjectFileSetService FileSets { get; set; } = default!;

    [Inject] private IFileOpener Opener { get; set; } = default!;

    [Inject] private IBasketFlow Basket { get; set; } = default!;

    [Inject] private INotificationService Notifications { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectSession Session { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectBinding Binding { get; set; } = default!;

    [Parameter, EditorRequired] public LocalTargetBinding File { get; set; } = default!;

    /// <summary>The loaded Browse view; a new instance (after a write or refresh) re-reads the file.</summary>
    [Parameter, EditorRequired] public ConfigurationView View { get; set; } = default!;

    [Parameter, EditorRequired] public IReadOnlyList<ConfigRow> Rows { get; set; } = [];

    /// <summary>Keys with a pending Azure draft edit (the Draft mark).</summary>
    [Parameter] public IReadOnlySet<string> DraftKeys { get; set; } = new HashSet<string>();

    private FileLensMark? SelectedMark => Session.SelectedKey is { } key ? _marks.FirstOrDefault(m => m.RowKey == key) : null;

    private bool CanAdd => Session.EnvironmentName is not null && string.Equals(Session.EnvironmentName, Binding.ActiveEnvironment, StringComparison.OrdinalIgnoreCase);

    protected override async Task OnParametersSetAsync()
    {
        if (_files.Count == 0)
        {
            await LoadFilesAsync();
        }

        if (_readFor is not { } read || read.File != File || !ReferenceEquals(read.View, View))
        {
            await ReadAsync();
        }

        if (_text is not null && (_marksFor is not { } marksFor || !ReferenceEquals(marksFor.Rows, Rows) || !ReferenceEquals(marksFor.Drafts, DraftKeys)))
        {
            BuildMarks();
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_editor is not null && Session.SelectedKey != _revealed)
        {
            _revealed = Session.SelectedKey;
            if (SelectedMark is { } mark)
            {
                await _editor.RevealLineAsync(mark.Line);
            }
        }
    }

    private static string FileKey(LocalTargetBinding file) => $"{file.Kind}|{file.ResolvedFileName}";

    private async Task LoadFilesAsync()
    {
        var files = new List<LocalTargetBinding> { Binding.ValuesTarget };
        if (Binding.SecretsTarget != Binding.ValuesTarget)
        {
            files.Add(Binding.SecretsTarget);
        }

        try
        {
            var set = await FileSets.GetAsync(Binding, _cts.Token);
            files.AddRange(set.Files.Where(f => f.Exists && f.Role == ProjectFileRole.Included).Select(f => f.Target));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The bound targets are enough to show; the file set is an extra.
        }

        if (!files.Contains(File))
        {
            files.Add(File);
        }

        _files = [.. files.Distinct()];
    }

    private async Task ReadAsync()
    {
        _readFor = (File, View);
        _error = null;
        try
        {
            _text = await FileText.ReadAsync(File, Binding, _cts.Token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _text = null;
            _error = ex.Message;
        }

        _marksFor = null;
        if (_text is not null)
        {
            BuildMarks();
        }
    }

    private void BuildMarks()
    {
        _marksFor = (Rows, DraftKeys);
        _marks = FileLensMarks.From(_text!, File, Binding, Rows, DraftKeys);
        _editorMarks = [.. _marks.Where(m => m.Badges.Count > 0).Select(m => new EditorLineMark(m.Line, GlyphClass(m.Badges.Min()), Hover(m)))];
    }

    private static string GlyphClass(FileLensBadge badge) => $"az-lens-glyph az-lens-glyph-{badge.ToString().ToLowerInvariant()}";

    private static string Hover(FileLensMark mark) => $"`{mark.RowKey ?? mark.Key}`: {string.Join(", ", mark.Badges.Select(BadgeText))}";

    private static string BadgeText(FileLensBadge badge) => badge switch
    {
        FileLensBadge.Added => "added locally",
        FileLensBadge.Modified => "modified locally",
        FileLensBadge.Pull => "changed in Azure",
        FileLensBadge.Conflict => "conflict",
        FileLensBadge.Draft => "pending Azure edit",
        FileLensBadge.Unmanaged => "not managed by azcfg",
        FileLensBadge.Overridden => "overridden by another layer",
        FileLensBadge.Global => "global",
        FileLensBadge.Duplicate => "duplicated in another file",
        FileLensBadge.Problem => "has a problem",
        _ => badge.ToString(),
    };

    private Task ReloadAsync() => ReadAsync();

    private void ChooseAsync(ChangeEventArgs e)
    {
        if (_files.FirstOrDefault(f => FileKey(f) == e.Value as string) is { } file)
        {
            Session.SetLensFile(file);
        }
    }

    private Task LineClickedAsync(int line)
    {
        if (_marks.FirstOrDefault(m => m.Line == line) is { } mark)
        {
            _revealed = mark.RowKey ?? mark.Key;
            Session.Select(mark.RowKey ?? mark.Key);
        }

        return Task.CompletedTask;
    }

    private async Task Open()
    {
        if (BrowseRows.FilePathOf(File) is not { } path || !Opener.Open(path))
        {
            await Notifications.ShowToastAsync(o =>
            {
                o.Title = $"Could not open {LocalSources.Of(File)}";
                o.Intent = ToastIntent.Warning;
            });
        }
    }

    private async Task AddAsync(SyncLane lane)
    {
        if (SelectedMark is { RowKey: { } key } && Session.EnvironmentName is { } env)
        {
            await Basket.AddAsync(Session.ProjectId, env, lane, [key]);
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
