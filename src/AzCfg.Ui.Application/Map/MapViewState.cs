namespace AzCfg.Ui.Application.Map;

/// <summary>
/// Choices of the person looking at the map: the services (none chosen = all), the filters and the groups opened or closed by hand.
/// With everything selected groups start collapsed; with one to <see cref="MaxExpandedByDefault"/> chosen services they start expanded.
/// Changing the selection forgets the hand-made toggles.
/// </summary>
public sealed class MapViewState
{
    public const int MaxExpandedByDefault = 3;

    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _toggled = new(StringComparer.OrdinalIgnoreCase);

    public MapFilters Filters { get; private set; } = new();

    /// <summary>Chosen service names; empty means all.</summary>
    public IReadOnlySet<string> Selected => _selected;

    public bool AllSelected => _selected.Count == 0;

    public bool IsSelected(string service) => _selected.Contains(service);

    public bool ExpandedByDefault => _selected.Count is > 0 and <= MaxExpandedByDefault;

    public bool IsExpanded(string service) => ExpandedByDefault != _toggled.Contains(service);

    public void SetFilters(MapFilters filters) => Filters = filters;

    /// <summary>Adds the service to the selection or removes it; an empty selection means all again.</summary>
    public void ToggleService(string service)
    {
        if (!_selected.Remove(service))
        {
            _selected.Add(service);
        }

        _toggled.Clear();
    }

    /// <summary>"All": resets the selection.</summary>
    public void SelectAll()
    {
        _selected.Clear();
        _toggled.Clear();
    }

    /// <summary>Selects exactly this service (e.g. from a group header link).</summary>
    public void SelectOnly(string service)
    {
        _selected.Clear();
        _selected.Add(service);
        _toggled.Clear();
    }

    public void ToggleExpanded(string service)
    {
        if (!_toggled.Remove(service))
        {
            _toggled.Add(service);
        }
    }
}
