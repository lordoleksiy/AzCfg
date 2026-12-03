using AzCfg.Core.Layers;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Application.State;

/// <summary>
/// State of one open project tab (AD-4): selected environment, mode, filter, selection, the cached Browse view and
/// comparison, and the drafts per environment (OrdinalIgnoreCase). Caches are cleared on environment change and
/// <see cref="Invalidate"/>; drafts survive both. Layers (ADR 0017 D6): <see cref="RuntimeEnvironment"/> for the inspector's
/// Layers section, the cached <see cref="Layers"/>, and <see cref="LayerFilter"/> for file rows that are not a bound target.
/// </summary>
public sealed class ProjectSession(string projectId)
{
    private readonly Dictionary<string, RemoteDraft> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _pending = new(StringComparer.OrdinalIgnoreCase);

    public string ProjectId { get; } = projectId;

    public string? EnvironmentName { get; private set; }

    public ProjectMode Mode { get; private set; } = ProjectMode.Browse;

    public SyncView SyncView { get; private set; } = SyncView.Push;

    public ConfigFilter Filter { get; private set; } = new();

    public string? SelectedKey { get; private set; }

    /// <summary>
    /// The local source the Browse rows are limited to (<see cref="LocalSources"/> names), <c>null</c> = all. Survives mode
    /// and environment changes and <see cref="Invalidate"/>.
    /// </summary>
    public string? SourceFilter { get; private set; }

    /// <summary>
    /// A config file name whose keys the Browse rows are limited to (Layers filter, ADR 0017 D6), <c>null</c> = none. Exclusive
    /// with <see cref="SourceFilter"/>: setting one clears the other.
    /// </summary>
    public string? LayerFilter { get; private set; }

    /// <summary>The runtime environment the Layers section shows (UI picker), default <c>Development</c>; never guessed by azcfg.</summary>
    public string RuntimeEnvironment { get; private set; } = "Development";

    /// <summary>Cached <see cref="IConfigLayersService.GetAsync"/> result for <see cref="RuntimeEnvironment"/>; null until loaded.</summary>
    public ConfigLayers? Layers { get; private set; }

    /// <summary>
    /// Bumped whenever <see cref="Layers"/> is dropped (runtime change, <see cref="Invalidate"/>): a reader captures it before
    /// reading and stores its result only when it is unchanged, so a read in flight never brings stale layers back.
    /// </summary>
    public int LayersVersion { get; private set; }

    /// <summary>
    /// The remote the project views read (ADR 0014 amendment 3): <c>null</c> = App Configuration (primary), else a
    /// <c>ProjectBinding.Remotes</c> name (the header's remote picker). Survives environment and mode changes.
    /// </summary>
    public string? SelectedRemote { get; private set; }

    public bool JsonView { get; private set; }

    public ConfigurationView? View { get; private set; }

    /// <summary>Cached <see cref="ISyncService.StatusAsync"/> result of the active environment; null until loaded or after <see cref="Invalidate"/>.</summary>
    public SyncSummary? Summary { get; private set; }

    public CompareSide? CompareLeft { get; private set; }

    public CompareSide? CompareRight { get; private set; }

    public ComparisonView? Comparison { get; private set; }

    public IReadOnlyDictionary<string, RemoteDraft> Drafts => _drafts;

    public int TotalPending => _pending.Values.Sum();

    public event Action? Changed;

    /// <summary>A different name (OrdinalIgnoreCase) clears <see cref="View"/> and <see cref="Comparison"/>.</summary>
    public void SetEnvironment(string name)
    {
        if (!string.Equals(EnvironmentName, name, StringComparison.OrdinalIgnoreCase))
        {
            View = null;
            Comparison = null;
        }

        EnvironmentName = name;
        Changed?.Invoke();
    }

    /// <summary>A different remote (OrdinalIgnoreCase) clears <see cref="View"/>, <see cref="Comparison"/> and <see cref="Summary"/>; drafts are kept.</summary>
    public void SetRemote(string? remote) => Update(() =>
    {
        if (!string.Equals(SelectedRemote, remote, StringComparison.OrdinalIgnoreCase))
        {
            View = null;
            Comparison = null;
            Summary = null;
        }

        SelectedRemote = remote;
    });

    public void SetMode(ProjectMode mode) => Update(() => Mode = mode);

    public void SetSyncView(SyncView view) => Update(() => SyncView = view);

    public void SetFilter(ConfigFilter filter) => Update(() => Filter = filter);

    public void SetSourceFilter(string? source) => Update(() =>
    {
        SourceFilter = source;
        if (source is not null)
        {
            LayerFilter = null;
        }
    });

    public void SetLayerFilter(string? fileName) => Update(() =>
    {
        LayerFilter = fileName;
        if (fileName is not null)
        {
            SourceFilter = null;
        }
    });

    /// <summary>A different name (OrdinalIgnoreCase) clears <see cref="Layers"/>.</summary>
    public void SetRuntimeEnvironment(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Update(() =>
        {
            if (!string.Equals(RuntimeEnvironment, name, StringComparison.OrdinalIgnoreCase))
            {
                Layers = null;
                LayersVersion++;
            }

            RuntimeEnvironment = name;
        });
    }

    public void SetLayers(ConfigLayers? layers) => Update(() => Layers = layers);

    public void Select(string? key) => Update(() => SelectedKey = key);

    public void SetJsonView(bool on) => Update(() => JsonView = on);

    public void SetView(ConfigurationView? view) => Update(() => View = view);

    public void SetSummary(SyncSummary? summary) => Update(() => Summary = summary);

    public void SetComparison(CompareSide left, CompareSide right, ComparisonView? view) => Update(() =>
    {
        CompareLeft = left;
        CompareRight = right;
        Comparison = view;
    });

    /// <summary>A <c>null</c> <paramref name="draft"/> removes the environment's draft and pending count.</summary>
    public void SetDraft(string environment, RemoteDraft? draft, int pendingCount) => Update(() =>
    {
        if (draft is null)
        {
            _drafts.Remove(environment);
            _pending.Remove(environment);
            return;
        }

        _drafts[environment] = draft;
        _pending[environment] = pendingCount;
    });

    public RemoteDraft? DraftFor(string environment) => _drafts.GetValueOrDefault(environment);

    public int PendingCount(string environment) => _pending.GetValueOrDefault(environment);

    /// <summary><see cref="View"/> = <see cref="Comparison"/> = <see cref="Summary"/> = <see cref="Layers"/> = null; drafts are kept.</summary>
    public void Invalidate() => Update(() =>
    {
        View = null;
        Layers = null;
        LayersVersion++;
        Summary = null;
        Comparison = null;
    });

    private void Update(Action change)
    {
        change();
        Changed?.Invoke();
    }
}
