using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.Map;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Workspace;
using AzCfg.Ui.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.FluentUI.AspNetCore.Components;

namespace AzCfg.Ui.Features.Map;

/// <summary>
/// The environment map (ADR 0023 D9): every service of the stores × local and the environments, read-only. Reads the map through
/// <see cref="IOperationRunner"/> and again when the profile's environments change or on Refresh. "Unreferenced secrets" is a second
/// view whose data is read on demand. Filtering and projection live in <c>AzCfg.Ui.Application.Map</c>; nothing here writes.
/// </summary>
public sealed partial class MapTab : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly MapViewState _view = new();
    private IReadOnlyList<ConfigEnvironment>? _loadedFor;
    private int _version;
    private int _secretsVersion;
    private bool _loading;
    private bool _loadingSecrets;
    private bool _unreferenced;
    private EnvironmentMap? _map;
    private MapListing? _listing;
    private MapUnreferenced? _secrets;
    private MapSelection? _selected;
    private MapDetail? _detail;
    private OperationResult<EnvironmentMap>.Failed? _error;
    private OperationResult<EnvironmentMap>.Failed? _secretsError;

    [Inject] private IEnvironmentMapService MapService { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Inject] private ICommandRegistry Commands { get; set; } = default!;

    [Inject] private MapProjectOpener Opener { get; set; } = default!;

    [Inject] private INotificationService Notifications { get; set; } = default!;

    [Parameter, EditorRequired] public WorkbenchTab Tab { get; set; } = default!;

    private IReadOnlyList<ConfigEnvironment> Environments => Workspace.Environments?.Environments ?? [];

    private bool Busy => _loading || _loadingSecrets;

    protected override async Task OnInitializedAsync()
    {
        Workspace.Changed += OnWorkspaceChanged;
        if (Environments.Count > 0)
        {
            await LoadAsync();
        }
    }

    private void OnWorkspaceChanged() => _ = InvokeAsync(async () =>
    {
        if (!MapEnvironments.Same(Environments, _loadedFor))
        {
            _map = null;
            _listing = null;
            _secrets = null;
            _secretsVersion++;
            _loadingSecrets = false;
            _error = null;
            _secretsError = null;
            _detail = null;
            _loadedFor = null;
            if (Environments.Count > 0)
            {
                await LoadAsync();
                if (_unreferenced)
                {
                    await LoadSecretsAsync();
                }
            }
        }

        StateHasChanged();
    });

    private async Task LoadAsync()
    {
        var environments = Environments;
        var version = ++_version;
        _loadedFor = environments;
        _loading = true;
        _error = null;
        StateHasChanged();
        var result = await Runner.RunAsync("Read environment map", OperationKind.Read,
            ct => MapService.GetAsync(environments, new EnvironmentMapOptions(), ct), _cts.Token);
        if (version != _version)
        {
            return;
        }

        _loading = false;
        switch (result)
        {
            case OperationResult<EnvironmentMap>.Success success:
                _map = success.Value;
                Rebuild();
                break;
            case OperationResult<EnvironmentMap>.Failed failed:
                _error = failed;
                break;
        }

        StateHasChanged();
    }

    private async Task LoadSecretsAsync()
    {
        var environments = Environments;
        var version = ++_secretsVersion;
        _loadingSecrets = true;
        _secretsError = null;
        StateHasChanged();
        var result = await Runner.RunAsync("List unreferenced secrets", OperationKind.Read,
            ct => MapService.GetAsync(environments, new EnvironmentMapOptions(Secrets: true), ct), _cts.Token);
        if (version != _secretsVersion)
        {
            return;
        }

        _loadingSecrets = false;
        switch (result)
        {
            case OperationResult<EnvironmentMap>.Success success:
                _secrets = MapUnreferenced.From(success.Value.Secrets ?? new MapSecrets([], []));
                break;
            case OperationResult<EnvironmentMap>.Failed failed:
                _secretsError = failed;
                break;
        }

        StateHasChanged();
    }

    private async Task ShowUnreferencedAsync(bool on)
    {
        _unreferenced = on;
        if (on && _secrets is null && !_loadingSecrets)
        {
            await LoadSecretsAsync();
        }
    }

    private async Task RefreshAsync()
    {
        if (_unreferenced)
        {
            await LoadSecretsAsync();
            return;
        }

        _secrets = null;
        await LoadAsync();
    }

    private void Rebuild()
    {
        if (_map is null)
        {
            _listing = null;
            _detail = null;
            return;
        }

        _listing = MapProjection.Build(_map, _view);
        var service = _selected is null ? null : _map.Services.FirstOrDefault(s => s.Name == _selected.Service);
        var row = service?.Rows.FirstOrDefault(r => r.Key == _selected!.Key);
        _detail = service is not null && row is not null ? MapDetail.Build(_map, service, row) : null;
    }

    private void SetFilters(MapFilters filters)
    {
        _view.SetFilters(filters);
        Rebuild();
    }

    private void Search(ChangeEventArgs e) => SetFilters(_view.Filters with { Text = e.Value as string });

    private void ClearOnEscape(KeyboardEventArgs e)
    {
        if (e.Key == "Escape")
        {
            SetFilters(_view.Filters with { Text = null });
        }
    }

    private void ToggleGroup(string service)
    {
        _view.ToggleExpanded(service);
        Rebuild();
    }

    private Task SelectAsync(MapSelection selection)
    {
        _selected = selection;
        Rebuild();
        return Task.CompletedTask;
    }

    private async Task OpenProjectAsync(MapProjectRequest request)
    {
        var result = await Opener.OpenAsync(request.Project, request.Key, _cts.Token);
        if (!result.Opened)
        {
            await Notifications.ToastAsync(result.Error ?? "Could not open the project", ToastIntent.Error);
        }
    }

    public void Dispose()
    {
        Workspace.Changed -= OnWorkspaceChanged;
        _cts.Cancel();
        _cts.Dispose();
    }
}
