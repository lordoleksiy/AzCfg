using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Application.State;

/// <summary>
/// State of one open project tab (AD-4): selected environment, mode, filter, selection, the cached Browse view and
/// comparison, the drafts and the Sync baskets (ADR 0021 D3) per environment (OrdinalIgnoreCase). Caches are cleared on environment change and
/// <see cref="Invalidate"/>; drafts survive both. Layers (ADR 0017 D6): <see cref="RuntimeEnvironment"/> for the inspector's
/// Layers section, the cached <see cref="Layers"/>, and <see cref="LayerFilter"/> for file rows that are not a bound target.
/// <paramref name="onRefresh"/> runs on every <see cref="InvalidationCause.Refresh"/> (the Key Vault fingerprint cache is cleared).
/// </summary>
public sealed class ProjectSession(string projectId, Action? onRefresh = null)
{
    private readonly Dictionary<string, RemoteDraft> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<SyncLane, SyncBasket>> _baskets = new(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>
    /// The project file the Browse File lens shows (ADR 0021 D1), <c>null</c> = Tree or JSON. Exclusive with <see cref="JsonView"/>;
    /// survives <see cref="Invalidate"/> (the lens re-reads the file).
    /// </summary>
    public LocalTargetBinding? LensFile { get; private set; }

    /// <summary>Cached Browse view (rows incl. local cells); dropped by every <see cref="Invalidate"/> cause.</summary>
    public ConfigurationView? View { get; private set; }

    /// <summary>
    /// Cached remote read (configuration, diff, summary) behind <see cref="View"/> (ADR 0019): kept by
    /// <see cref="InvalidationCause.LocalWrite"/> so a local edit does not read App Configuration again; null until a view loaded.
    /// </summary>
    public RemoteSnapshot? Remote { get; private set; }

    /// <summary>Bumped whenever <see cref="View"/> is dropped; see <see cref="TrySetView"/>.</summary>
    public int ViewVersion { get; private set; }

    /// <summary>Bumped whenever <see cref="Comparison"/> is dropped; see <see cref="TrySetComparison"/>.</summary>
    public int ComparisonVersion { get; private set; }

    /// <summary>The message of the last refused local write because a file changed outside azcfg ("File changed outside azcfg · Reload" bar); null = none.</summary>
    public string? ExternalChange { get; private set; }

    /// <summary>Sync summary of the active environment, from the loaded view (<see cref="ConfigurationView.Snapshot"/>); null until loaded or after a remote-side <see cref="Invalidate"/>.</summary>
    public SyncSummary? Summary { get; private set; }

    public CompareSide? CompareLeft { get; private set; }

    public CompareSide? CompareRight { get; private set; }

    public ComparisonView? Comparison { get; private set; }

    public IReadOnlyDictionary<string, RemoteDraft> Drafts => _drafts;

    public int TotalPending => _pending.Values.Sum();

    /// <summary>Number of keys in every basket of the session (ADR 0021 D3), counted per environment and lane.</summary>
    public int BasketCount => _baskets.Values.SelectMany(lanes => lanes.Values).Sum(b => b.Keys.Count);

    public event Action? Changed;

    /// <summary>A different name (OrdinalIgnoreCase) clears <see cref="View"/> and <see cref="Comparison"/>.</summary>
    public void SetEnvironment(string name)
    {
        if (!string.Equals(EnvironmentName, name, StringComparison.OrdinalIgnoreCase))
        {
            DropView();
            Remote = null;
            DropComparison();
        }

        EnvironmentName = name;
        Changed?.Invoke();
    }

    /// <summary>A different remote (OrdinalIgnoreCase) clears <see cref="View"/>, <see cref="Comparison"/> and <see cref="Summary"/>; drafts are kept.</summary>
    public void SetRemote(string? remote) => Update(() =>
    {
        if (!string.Equals(SelectedRemote, remote, StringComparison.OrdinalIgnoreCase))
        {
            DropView();
            Remote = null;
            DropComparison();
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

    /// <summary>Tree (<c>false</c>) or the Azure JSON (<c>true</c>); either leaves the File lens.</summary>
    public void SetJsonView(bool on) => Update(() =>
    {
        JsonView = on;
        LensFile = null;
    });

    /// <summary>Shows <paramref name="file"/> in the File lens (JSON off); <c>null</c> = back to the Tree.</summary>
    public void SetLensFile(LocalTargetBinding? file) => Update(() =>
    {
        LensFile = file;
        JsonView = false;
    });

    public void SetView(ConfigurationView? view) => Update(() => StoreView(view));

    /// <summary>Stores <paramref name="view"/> (and its remote snapshot and summary) only when <see cref="ViewVersion"/> still equals <paramref name="version"/>; a late result never restores stale data.</summary>
    public bool TrySetView(ConfigurationView view, int version)
    {
        if (version != ViewVersion)
        {
            return false;
        }

        Update(() => StoreView(view));
        return true;
    }

    /// <summary>As <see cref="SetLayers"/>, only when <see cref="LayersVersion"/> still equals <paramref name="version"/>.</summary>
    public bool TrySetLayers(ConfigLayers layers, int version)
    {
        if (version != LayersVersion)
        {
            return false;
        }

        Update(() => Layers = layers);
        return true;
    }

    /// <summary>As <see cref="SetComparison"/>, only when <see cref="ComparisonVersion"/> still equals <paramref name="version"/>.</summary>
    public bool TrySetComparison(CompareSide left, CompareSide right, ComparisonView view, int version)
    {
        if (version != ComparisonVersion)
        {
            return false;
        }

        Update(() =>
        {
            CompareLeft = left;
            CompareRight = right;
            Comparison = view;
        });
        return true;
    }

    /// <summary>Sets or clears the "file changed outside azcfg" message.</summary>
    public void SetExternalChange(string? message) => Update(() => ExternalChange = message);

    private void StoreView(ConfigurationView? view)
    {
        View = view;
        if (view?.Snapshot is { } snapshot)
        {
            Remote = snapshot;
            Summary = snapshot.Summary ?? Summary;
        }
    }

    private void DropView()
    {
        View = null;
        ViewVersion++;
    }

    private void DropComparison()
    {
        Comparison = null;
        ComparisonVersion++;
    }

    private void DropLayers()
    {
        Layers = null;
        LayersVersion++;
    }

    public void SetSummary(SyncSummary? summary) => Update(() => Summary = summary);

    public void SetComparison(CompareSide left, CompareSide right, ComparisonView? view) => Update(() =>
    {
        ComparisonVersion++;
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

    /// <summary>The basket of <paramref name="environment"/> (OrdinalIgnoreCase) and <paramref name="lane"/>; <see cref="SyncBasket.Empty"/> when none.</summary>
    public SyncBasket BasketFor(string environment, SyncLane lane) =>
        _baskets.GetValueOrDefault(environment)?.GetValueOrDefault(lane) ?? SyncBasket.Empty;

    /// <summary>
    /// Adds keys to a lane's basket (ADR 0021 D3). The basket lives for the session: it survives mode and environment changes and
    /// every <see cref="Invalidate"/> cause, like drafts.
    /// </summary>
    public void AddToBasket(string environment, SyncLane lane, IEnumerable<string> keys) =>
        Update(() => StoreBasket(environment, lane, BasketFor(environment, lane).Add(keys)));

    /// <summary>Removes keys from a lane's basket; nothing changes on disk or in Azure.</summary>
    public void RemoveFromBasket(string environment, SyncLane lane, IEnumerable<string> keys) =>
        Update(() => StoreBasket(environment, lane, BasketFor(environment, lane).Remove(keys)));

    /// <summary>After apply (<see cref="SyncBasket.AfterApply"/>): applied keys leave the basket, failed keys stay marked.</summary>
    public void CompleteBasket(string environment, SyncLane lane, IEnumerable<string> applied, IEnumerable<string> failed) =>
        Update(() => StoreBasket(environment, lane, BasketFor(environment, lane).AfterApply(applied, failed)));

    /// <summary>The lanes of <paramref name="environment"/> whose basket holds <paramref name="key"/> (ordinal), in lane order; two or more = the two-lane warning.</summary>
    public IReadOnlyList<SyncLane> LanesOf(string environment, string key) =>
        [.. Enum.GetValues<SyncLane>().Where(lane => BasketFor(environment, lane).Keys.Contains(key))];

    private void StoreBasket(string environment, SyncLane lane, SyncBasket basket)
    {
        if (!_baskets.TryGetValue(environment, out var lanes))
        {
            lanes = [];
            _baskets[environment] = lanes;
        }

        if (basket.IsEmpty)
        {
            lanes.Remove(lane);
            return;
        }

        lanes[lane] = basket;
    }

    /// <summary>
    /// Drops cached view data by <paramref name="cause"/> (ADR 0019): <see cref="InvalidationCause.LocalWrite"/> = view, comparison
    /// and layers (the <see cref="Remote"/> snapshot is reused); <see cref="InvalidationCause.RemoteWrite"/> = everything but layers;
    /// <see cref="InvalidationCause.Binding"/> and <see cref="InvalidationCause.Refresh"/> = everything. Every dropped cache bumps
    /// its version, so a read in flight never brings stale data back. Drafts are kept.
    /// </summary>
    public void Invalidate(InvalidationCause cause) => Update(() =>
    {
        if (cause == InvalidationCause.Refresh)
        {
            onRefresh?.Invoke();
        }

        DropView();
        DropComparison();
        ExternalChange = null;
        if (cause != InvalidationCause.RemoteWrite)
        {
            DropLayers();
        }

        if (cause != InvalidationCause.LocalWrite)
        {
            Remote = null;
            Summary = null;
        }
    });

    private void Update(Action change)
    {
        change();
        Changed?.Invoke();
    }
}
