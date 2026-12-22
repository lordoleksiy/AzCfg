using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>Turns an <see cref="EnvironmentMap"/> and a <see cref="MapViewState"/> into the flat list the view renders.</summary>
public static class MapProjection
{
    public static MapListing Build(EnvironmentMap map, MapViewState state)
    {
        var filters = state.Filters;
        var items = new List<MapListItem>();
        var groups = 0;
        var matched = 0;
        foreach (var service in map.Services.Where(s => state.AllSelected || state.IsSelected(s.Name)))
        {
            var rows = service.Rows.Where(r => Matches(service, r, filters)).ToList();
            if (filters.IsActive && rows.Count == 0)
            {
                continue;
            }

            groups++;
            matched += rows.Count;
            var expanded = state.IsExpanded(service.Name);
            items.Add(new MapGroupItem(service, service.Rows.Count(r => r.HasMissing), service.Rows.Count(r => r.HasDifference), expanded));
            if (expanded)
            {
                items.AddRange(rows.Select(r => new MapRowItem(service, r)));
            }
        }

        return new MapListing(items, groups, matched);
    }

    /// <summary>Whether the row passes every active filter; <see cref="MapFilters.IsActive"/> false matches everything.</summary>
    public static bool Matches(MapService service, MapRow row, MapFilters filters)
    {
        if (filters.Differences || filters.Missing)
        {
            if (!(filters.Differences && row.HasDifference) && !(filters.Missing && row.HasMissing))
            {
                return false;
            }
        }

        if (filters.Secrets && !row.Cells.Any(c => c is { IsSecret: true }))
        {
            return false;
        }

        var text = filters.Text?.Trim();
        return string.IsNullOrEmpty(text)
            || row.Key.Contains(text, StringComparison.OrdinalIgnoreCase)
            || service.Name.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Service names for the picker, ordered as on the map, narrowed by <paramref name="query"/> (ignoring case).</summary>
    public static IReadOnlyList<string> ServiceNames(EnvironmentMap map, string? query) =>
        [.. map.Services.Select(s => s.Name).Where(n => string.IsNullOrWhiteSpace(query) || n.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))];
}
