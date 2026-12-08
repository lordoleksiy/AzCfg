using AzCfg.Core.Environments;
using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Sync;
using AzCfg.Ui.Components.Editors;
using AzCfg.Ui.Components.KeyTree;
using AzCfg.Ui.Features.Project;
using AzCfg.Ui.Features.Sync;
using AzCfg.Ui.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace AzCfg.Ui.Features.Browse;

/// <summary>
/// Browse mode of a project tab (§2.5, FR-B1…B7): toolbar (search, Changed / Secrets / Ignored, scope, Tree │ JSON, expand / collapse,
/// Add key), the key tree with Local, Azure and Status columns (inline edit, context menu), the Azure draft / Local JSON views and
/// <see cref="BrowseInspector"/>. The view is loaded through the operation runner into <see cref="ProjectSession.SetView"/> and
/// reloaded whenever the session drops it. Azure edits go into the draft (<see cref="BrowseEditor"/>); a protected, locked
/// environment disables them. Secret values are never rendered here — only masks; Reveal lives in the inspector.
/// S2c (ADR 0017 D6): the project's configuration layers for <see cref="ProjectSession.RuntimeEnvironment"/> are read into
/// <see cref="ProjectSession.Layers"/> (inspector Layers section); a <see cref="ProjectSession.LayerFilter"/> limits the rows to the
/// keys of that file, adds the keys only that file has and shows its values in a column of its own.
/// </summary>
public sealed partial class BrowseView : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly List<IDisposable> _targets = [];
    private ElementReference _search;
    private ElementReference _editInput;
    private CodeEditor? _editor;
    private string? _loadingFor;
    private string? _failedFor;
    private OperationResult<ConfigurationView>.Failed? _error;
    private string? _editingKey;
    private string _editText = string.Empty;
    private bool _focusEdit;
    private bool _adding;
    private string _addKey = string.Empty;
    private string _addValue = string.Empty;
    private bool _addSecret;
    private bool _addReference;
    private IReadOnlyList<string> _secretNames = [];
    private string? _secretNamesError;
    private (double X, double Y, ConfigRow Row)? _menu;
    private InspectorRequest? _request;
    private bool _disposed;

    private ConfigurationView? _rowsView;
    private RemoteDraft? _rowsDraft;
    private IReadOnlyList<ConfigRow> _rows = [];
    private IReadOnlyDictionary<DraftKey, PendingEdit?> _pending = new Dictionary<DraftKey, PendingEdit?>();
    private KeyTreeModel<ConfigRow>? _model;
    private (IReadOnlyList<ConfigRow> Rows, ConfigFilter Filter, string? Source, string? Layer, ConfigLayers? Layers)? _modelSource;
    private IReadOnlyList<ConfigRow> _layerRows = [];
    private (string Runtime, int Version)? _layersLoading;
    private string? _layersFailedFor;
    private string? _layersError;
    private ConfigurationView? _jsonView;
    private string _remoteJson = string.Empty;
    private IReadOnlyDictionary<DraftKey, PendingEdit?>? _draftKeysFor;
    private IReadOnlySet<string> _draftKeys = new HashSet<string>();
    private string _jsonText = string.Empty;
    private string? _jsonSource;

    [Inject] private IConfigurationService Config { get; set; } = default!;

    [Inject] private IRemoteService Remotes { get; set; } = default!;

    [Inject] private IConfigLayersService LayersService { get; set; } = default!;

    [Inject] private IDraftService Drafts { get; set; } = default!;

    [Inject] private BrowseEditor Editor { get; set; } = default!;

    [Inject] private ISecretNameCatalog SecretNames { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Inject] private ProtectedUnlockState Unlock { get; set; } = default!;

    [Inject] private ProtectionFlow Protection { get; set; } = default!;

    [Inject] private ProjectCommandTargets Targets { get; set; } = default!;

    [Inject] private IBindingFlow BindingFlow { get; set; } = default!;

    [Inject] private IJSRuntime Js { get; set; } = default!;

    [Parameter, EditorRequired] public ProjectSession Session { get; set; } = default!;

    private ProjectBinding? Binding => Workspace.FindProject(Session.ProjectId)?.Binding;

    private ConfigEnvironment? Environment => SyncSelection.EnvironmentOf(Workspace, Session, Binding);

    /// <summary>True while a remote other than App Configuration is selected (ADR 0014 amendment 3): the view is read-only.</summary>
    private bool OnRemote => Session.SelectedRemote is not null;

    /// <summary>Azure edits are possible unless the environment is protected and still locked (AD-7); never on a remote.</summary>
    private bool Editable => !OnRemote && Environment is { } env && !Protection.IsLocked(env);

    private RemoteDraft? Draft => !OnRemote && Environment is { } env ? Session.DraftFor(env.Name) : null;

    /// <summary>The environment the view is loaded for: <see cref="Environment"/> resolved with the selected remote (falls back when it is not bound).</summary>
    private ConfigEnvironment LoadEnvironment(ProjectBinding binding, ConfigEnvironment env)
    {
        if (Session.SelectedRemote is null)
        {
            return env;
        }

        try
        {
            return Remotes.Resolve(binding, env, Session.SelectedRemote);
        }
        catch (InvalidOperationException)
        {
            return env;
        }
    }

    private ConfigRow? SelectedRow => Session.SelectedKey is { } key ? _rows.FirstOrDefault(r => r.Key == key) ?? _layerRows.FirstOrDefault(r => r.Key == key) : null;

    /// <summary>The project's <c>appsettings.{Env}.json</c> environment names (runtime picker of the Layers section).</summary>
    private IReadOnlyList<string> RuntimeEnvironments =>
        Workspace.FindProject(Session.ProjectId)?.Project.ConfigFiles
            .Where(f => f.Kind == ConfigFileKind.AppSettingsEnvironment && f.EnvironmentName is not null)
            .Select(f => f.EnvironmentName!)
            .ToList() ?? [];

    protected override async Task OnInitializedAsync()
    {
        Session.Changed += OnChanged;
        Workspace.Changed += OnChanged;
        Unlock.Changed += OnChanged;
        RegisterCommands();
        await LoadIfNeededAsync();
        await LoadLayersIfNeededAsync();
    }

    private void RegisterCommands()
    {
        var id = Session.ProjectId;
        _targets.Add(Targets.Register(id, new UiCommand(CommandIds.ProjectRefresh, "Refresh", "Project", null, () => Run(Reload))));
        _targets.Add(Targets.Register(id, new UiCommand(CommandIds.BrowseFind, "Find keys", "Browse", null, () => Run(() => _search.FocusAsync().AsTask()))));
        _targets.Add(Targets.Register(id, new UiCommand(CommandIds.BrowseAddKey, "Add key", "Browse", null, () => Run(StartAdd), () => Session.View is not null && Editable)));
        _targets.Add(Targets.Register(id, new UiCommand(CommandIds.BrowseEdit, "Edit selected value", "Browse", null,
            () => Run(() => SelectedRow is { } row ? StartEditAsync(row) : Task.CompletedTask), () => Editable && SelectedRow is not null)));
        _targets.Add(Targets.Register(id, new UiCommand(CommandIds.BrowseDelete, "Delete selected key", "Browse", null,
            () => Run(() => SelectedRow is { } row ? DeleteAsync(row) : Task.CompletedTask),
            () => Editable && SelectedRow is { } row && BrowseRows.CanDelete(row, PendingOf(row)))));
    }

    /// <summary>Runs a command handler on the renderer's context and re-renders.</summary>
    private Task Run(Func<Task> action) => InvokeAsync(async () =>
    {
        await action();
        StateHasChanged();
    });

    private void OnChanged() => _ = InvokeAsync(async () =>
    {
        if (_disposed)
        {
            return;
        }

        await LoadIfNeededAsync();
        await LoadLayersIfNeededAsync();
        StateHasChanged();
    });

    private async Task Reload()
    {
        _failedFor = null;
        _error = null;
        _layersFailedFor = null;
        _layersError = null;
        Session.Invalidate(InvalidationCause.Refresh);
        await Task.CompletedTask;
    }

    /// <summary>The "File changed outside azcfg" bar: re-reads the local files (and records their new stamps); drafts are untouched.</summary>
    private Task ReloadLocalAsync()
    {
        _failedFor = null;
        _error = null;
        Session.Invalidate(InvalidationCause.LocalWrite);
        return Task.CompletedTask;
    }

    private async Task LoadIfNeededAsync()
    {
        if (Session.View is not null || Binding is not { } binding || Environment is not { } env || _loadingFor is not null
            || string.Equals(_failedFor, LoadEnvironment(binding, env).DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var loadEnv = LoadEnvironment(binding, env);
        _loadingFor = loadEnv.DisplayName;
        _error = null;
        StateHasChanged();
        var version = Session.ViewVersion;
        var reuse = Session.Remote;
        var result = await Runner.RunAsync($"Load {loadEnv.DisplayName}", OperationKind.Read, ct => Config.LoadAsync(binding, loadEnv, reuse, ct), _cts.Token);
        _loadingFor = null;
        if (_disposed)
        {
            return;
        }

        switch (result)
        {
            case OperationResult<ConfigurationView>.Success success when string.Equals(Environment is { } current ? LoadEnvironment(binding, current).DisplayName : null, success.Value.Environment.DisplayName, StringComparison.OrdinalIgnoreCase):
                if (!Session.TrySetView(success.Value, version))
                {
                    // Invalidated while loading: the result is stale, read again from the current state.
                    await LoadIfNeededAsync();
                }

                break;
            case OperationResult<ConfigurationView>.Success:
                await LoadIfNeededAsync();
                break;
            case OperationResult<ConfigurationView>.Failed failed:
                _error = failed;
                _failedFor = loadEnv.DisplayName;
                break;
        }

        StateHasChanged();
    }

    /// <summary>
    /// Reads the layers of <see cref="ProjectSession.RuntimeEnvironment"/> once per runtime environment (local files and the
    /// last-pull snapshot only, no network, so not an operation of the status bar); a failure (file errors only) is shown in the
    /// Layers section and not retried until Refresh or another runtime.
    /// </summary>
    private async Task LoadLayersIfNeededAsync()
    {
        var runtime = Session.RuntimeEnvironment;
        var request = (runtime, Session.LayersVersion);
        var version = request.LayersVersion;
        if (Session.Layers is not null || Binding is not { } binding || _layersLoading == request
            || string.Equals(_layersFailedFor, runtime, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _layersLoading = request;
        _layersError = null;
        ConfigLayers? layers = null;
        string? error = null;
        try
        {
            layers = await LayersService.GetAsync(binding, runtime, _cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            error = ex.Message;
        }

        // Only the result of the request that still matches the session is kept; a newer request (runtime change, Invalidate)
        // was started by the change itself, so nothing is re-read here.
        var current = Session.LayersVersion == request.LayersVersion
            && string.Equals(Session.RuntimeEnvironment, runtime, StringComparison.OrdinalIgnoreCase);
        if (_layersLoading == request)
        {
            _layersLoading = null;
        }

        if (_disposed || !current)
        {
            return;
        }

        if (error is not null)
        {
            _layersError = error;
            _layersFailedFor = runtime;
        }
        else if (layers is not null)
        {
            Session.TrySetLayers(layers, version);
        }

        StateHasChanged();
    }

    private Task RetryAsync()
    {
        _failedFor = null;
        return LoadIfNeededAsync();
    }

    /// <summary>Rows of the view plus a row per key added in the draft; recomputed when the view or the draft changes.</summary>
    private void Prepare(ConfigurationView view)
    {
        var draft = Draft;
        if (ReferenceEquals(view, _rowsView) && ReferenceEquals(draft, _rowsDraft))
        {
            return;
        }

        var pendingKeys = draft is null ? [] : Drafts.PendingKeys(draft);
        _pending = pendingKeys.ToDictionary(k => k, k => draft is null ? null : PendingEdit.Describe(draft, k));
        var existing = view.Rows.Select(BrowseRows.DraftKeyOf).ToHashSet();
        var added = pendingKeys.Where(k => !existing.Contains(k) && _pending[k] is { Removed: false })
            .Select(k => new ConfigRow(k.Key, null, _pending[k]!.AfterIsSecret, false, null,
                new RemoteCell(null, _pending[k]!.AfterIsSecret, null, null, null, k.Scope, null, null)));
        var rows = view.Rows.Concat(added).OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        var structureChanged = !ReferenceEquals(view, _rowsView) || rows.Count != _rows.Count;
        _rowsView = view;
        _rowsDraft = draft;
        _rows = rows;
        if (structureChanged)
        {
            _model = null;
        }
    }

    /// <summary>
    /// The tree of the filtered rows (rebuilt only when rows, filters or layers change); null when nothing matches. With a Layers
    /// filter: the rows whose key that file sets, plus a row per key only that file has (<see cref="_layerRows"/>).
    /// </summary>
    private KeyTreeModel<ConfigRow>? Model()
    {
        var sourceFilter = _rowsView is { IsRemoteOnly: false } ? Session.SourceFilter : null;
        var source = (_rows, Session.Filter, sourceFilter, Session.LayerFilter, Session.Layers);
        if (_model is null || !source.Equals(_modelSource))
        {
            IEnumerable<ConfigRow> rows = _rows;
            _layerRows = [];
            if (Session.LayerFilter is { } layer)
            {
                var keys = Session.Layers is { } layers ? LayerLookup.KeysIn(layers, layer).ToHashSet(StringComparer.Ordinal) : [];
                var known = _rows.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
                _layerRows = [.. keys.Where(k => !known.Contains(k)).Order(StringComparer.Ordinal)
                    .Select(k => new ConfigRow(k, null, LayerValue(k) is StateValue.Secret, false, null, null))];
                rows = _rows.Where(r => keys.Contains(r.Key)).Concat(_layerRows).OrderBy(r => r.Key, StringComparer.Ordinal);
            }

            var filtered = ConfigFilters.Apply([.. rows], Session.Filter).Where(r => LocalSources.Matches(r.Local, sourceFilter)).ToList();
            _model = filtered.Count == 0
                ? null
                : new KeyTreeModel<ConfigRow>(filtered, r => r.Key, r => r.Status is not null and not DiffKind.Unchanged, initiallyExpanded: true);
            _modelSource = source;
        }

        return _model;
    }

    /// <summary>The value of <paramref name="key"/> in the file of the Layers filter; null when it does not set the key.</summary>
    private StateValue? LayerValue(string key) =>
        Session is { LayerFilter: { } file, Layers: { } layers } && LayerLookup.IndexOf(layers, file) is { } index
            ? LayerLookup.ValueIn(layers, key, index)
            : null;

    private PendingEdit? PendingOf(ConfigRow row) => _pending.GetValueOrDefault(BrowseRows.DraftKeyOf(row));

    private bool HasDraftEdit(ConfigRow row) => _pending.ContainsKey(BrowseRows.DraftKeyOf(row));

    private static bool ExistsRemotely(ConfigRow row) => row.Remote is { IsSecret: true } or { Value: not null };

    private bool CanDelete(ConfigRow row) => BrowseRows.CanDelete(row, PendingOf(row));

    private string RemoteJson(ConfigurationView view)
    {
        SyncJson(view);
        return _remoteJson;
    }

    /// <summary>The File lens is shown (ADR 0021 D1); never for a remote-only view, which has no local files.</summary>
    private bool ShowsLens(bool remoteOnly) => !remoteOnly && Session.LensFile is not null && !Session.JsonView;

    /// <summary>Keys with a pending Azure draft edit, for the File lens Draft mark; the same instance while the pending edits do not change.</summary>
    private IReadOnlySet<string> DraftKeys
    {
        get
        {
            if (!ReferenceEquals(_draftKeysFor, _pending))
            {
                _draftKeysFor = _pending;
                _draftKeys = _pending.Keys.Select(k => k.Key).ToHashSet(StringComparer.Ordinal);
            }

            return _draftKeys;
        }
    }

    private void SyncJson(ConfigurationView view)
    {
        if (ReferenceEquals(view, _jsonView))
        {
            return;
        }

        _jsonView = view;
        _remoteJson = Config.ToJson(view, ConfigSide.Remote);
    }

    /// <summary>The text of the Azure editor: the draft's JSON, else the remote JSON; replaced only when that source changes.</summary>
    private string AzureJsonText(ConfigurationView view)
    {
        var source = Draft?.Json ?? RemoteJson(view);
        if (source != _jsonSource)
        {
            _jsonSource = source;
            _jsonText = source;
        }

        return _jsonText;
    }

    private async Task OnJsonChangedAsync(string json)
    {
        if (Session.View is not { } view)
        {
            return;
        }

        var diagnostics = await Editor.ReplaceJsonAsync(Session, view, json, _cts.Token);
        if (_editor is not null)
        {
            await _editor.SetMarkersAsync(diagnostics);
        }

        if (diagnostics.Count == 0)
        {
            var applied = Draft?.Json ?? RemoteJson(view);
            _jsonSource = applied;
            if (Draft is not null && applied != json)
            {
                _jsonText = applied;
            }
        }
    }

    private void Search(ChangeEventArgs e) => Session.SetFilter(Session.Filter with { Text = e.Value as string });

    private void ClearSearchOnEscape(KeyboardEventArgs e)
    {
        if (e.Key == "Escape")
        {
            Session.SetFilter(Session.Filter with { Text = null });
        }
    }

    private void SetScope(ChangeEventArgs e) =>
        Session.SetFilter(Session.Filter with { Scope = ScopeFrom(e.Value as string) });

    private static ConfigScope? ScopeFrom(string? value) => value switch
    {
        "service" => ConfigScope.Service,
        "global" => ConfigScope.Global,
        _ => null,
    };

    /// <summary>The project's bound local targets (values, then secrets; deduped) plus the current filter when it names another source.</summary>
    private IReadOnlyList<string> SourceOptions(ProjectBinding binding)
    {
        IEnumerable<string> sources = [LocalSources.Of(binding.ValuesTarget), LocalSources.Of(binding.SecretsTarget)];
        if (Session.SourceFilter is { } current)
        {
            sources = sources.Append(current);
        }

        return [.. sources.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private void SetSource(ChangeEventArgs e) =>
        Session.SetSourceFilter(e.Value as string is { Length: > 0 } source ? source : null);

    private void ToggleChanged() => Session.SetFilter(Session.Filter with { ChangedOnly = !Session.Filter.ChangedOnly });

    private void ToggleSecrets() => Session.SetFilter(Session.Filter with { SecretsOnly = !Session.Filter.SecretsOnly });

    private void ToggleIgnored() => Session.SetFilter(Session.Filter with { IgnoredOnly = !Session.Filter.IgnoredOnly });

    private void ExpandAll() => _model?.ExpandAll();

    private void CollapseAll() => _model?.CollapseAll();

    private Task ActivateAsync(KeyTreeRow<ConfigRow> row) => row.Item is { } item ? StartEditAsync(item) : Task.CompletedTask;

    private Task StartEditAsync(ConfigRow row)
    {
        if (!Editable)
        {
            return Task.CompletedTask;
        }

        Session.Select(row.Key);
        if (row.Remote?.IsSecret == true || PendingOf(row)?.AfterIsSecret == true)
        {
            _request = new InspectorRequest(row.Key, InspectorEdit.AzureSecret);
            return Task.CompletedTask;
        }

        _editingKey = row.Key;
        _editText = PendingOf(row) is { Removed: false, After: { } after } ? after : BrowseRows.PlainRemote(row) ?? string.Empty;
        _focusEdit = true;
        return Task.CompletedTask;
    }

    private async Task CommitEditAsync(ConfigRow row, ConfigurationView view)
    {
        var text = _editText;
        _editingKey = null;
        await Editor.SetValueAsync(Session, view, BrowseRows.DraftKeyOf(row), text, _cts.Token);
    }

    private void CancelEdit() => _editingKey = null;

    private async Task EditKeyDownAsync(KeyboardEventArgs e, ConfigRow row, ConfigurationView view)
    {
        if (e.Key == "Enter")
        {
            await CommitEditAsync(row, view);
        }
        else if (e.Key == "Escape")
        {
            CancelEdit();
        }
    }

    private async Task DeleteAsync(ConfigRow row)
    {
        if (Session.View is { } view && Editable && CanDelete(row))
        {
            await Editor.DeleteAsync(Session, view, BrowseRows.DraftKeyOf(row), _cts.Token);
        }
    }

    private Task StartAdd()
    {
        _adding = true;
        return Task.CompletedTask;
    }

    private void CancelAdd()
    {
        _adding = false;
        _addKey = string.Empty;
        _addValue = string.Empty;
        _addSecret = false;
        _addReference = false;
    }

    private async Task ToggleReferenceAsync(bool reference)
    {
        _addReference = reference;
        _addSecret = false;
        _addValue = string.Empty;
        if (reference)
        {
            await LoadSecretNamesAsync();
        }
    }

    /// <summary>Loads the names of the vault's secrets for the picker (cached per session); a failure shows the message and leaves the field free text.</summary>
    private async Task LoadSecretNamesAsync()
    {
        _secretNamesError = null;
        if (Binding is not { } binding || Environment is not { } env)
        {
            return;
        }

        var result = await Runner.RunAsync($"List secret names of {env.DisplayName}", OperationKind.Read, ct => SecretNames.GetAsync(binding, env, false, ct), _cts.Token);
        if (_disposed)
        {
            return;
        }

        switch (result)
        {
            case OperationResult<SecretNameList>.Success { Value: var list }:
                _secretNames = [.. list.Names.Where(n => n.Enabled).Select(n => n.Name)];
                break;
            case OperationResult<SecretNameList>.Failed failed:
                _secretNames = [];
                _secretNamesError = failed.Message;
                break;
        }
    }

    private async Task AddAsync(ConfigurationView view)
    {
        var key = _addKey.Trim();
        if (key.Length == 0)
        {
            return;
        }

        var draftKey = new DraftKey(Session.Filter.Scope ?? ConfigScope.Service, key);
        var added = _addReference
            ? _addValue.Trim().Length > 0 && await Editor.SetReferenceAsync(Session, view, draftKey, _addValue.Trim(), _cts.Token)
            : _addSecret
            ? await Editor.SetSecretAsync(Session, view, draftKey, new SecretString(_addValue), _cts.Token)
            : await Editor.SetValueAsync(Session, view, draftKey, _addValue, _cts.Token);
        if (added)
        {
            Session.Select(key);
            CancelAdd();
        }
    }

    private void OpenMenu(MouseEventArgs e, ConfigRow row)
    {
        Session.Select(row.Key);
        _menu = (e.ClientX, e.ClientY, row);
    }

    private void CloseMenu() => _menu = null;

    private async Task RunMenuAsync(Func<Task> action)
    {
        _menu = null;
        await action();
    }

    private Task CopyAsync(string? text) => text is null ? Task.CompletedTask : Js.InvokeVoidAsync("navigator.clipboard.writeText", text).AsTask();

    private void CompareAcrossEnvironments(ConfigRow row)
    {
        Session.Select(row.Key);
        Session.SetMode(ProjectMode.Compare);
    }

    private void RequestSecretEdit(ConfigRow row) => _request = new InspectorRequest(row.Key, InspectorEdit.AzureSecret);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_focusEdit && _editingKey is not null && _editInput.Id is not null)
        {
            await _editInput.FocusAsync();
        }
    }

    /// <summary>Keeps the inline input focused after every render until the user types (a later click on the row must not steal it).</summary>
    private void OnEditInput(ChangeEventArgs e)
    {
        _focusEdit = false;
        _editText = e.Value as string ?? string.Empty;
    }

    public void Dispose()
    {
        _disposed = true;
        Session.Changed -= OnChanged;
        Workspace.Changed -= OnChanged;
        Unlock.Changed -= OnChanged;
        foreach (var target in _targets)
        {
            target.Dispose();
        }

        _cts.Cancel();
        _cts.Dispose();
    }
}
