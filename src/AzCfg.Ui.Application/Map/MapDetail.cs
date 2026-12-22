using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>The inspector of a map row: key, service and every column.</summary>
public sealed record MapDetail(string Key, string Service, MapProject? Project, bool Ignored, IReadOnlyList<MapDetailColumn> Columns)
{
    public static MapDetail Build(EnvironmentMap map, MapService service, MapRow row) =>
        new(row.Key, service.Name, service.Project, row.Ignored, [.. map.Columns.Select((column, i) => Column(row.Key, column, service, row.Cells.ElementAtOrDefault(i)))]);

    private static MapDetailColumn Column(string key, MapColumn column, MapService service, MapCell? cell) =>
        new(column.Name, MapCellPresenter.Present(key, cell, column, service), MapWording.Relation(cell),
            cell?.Vault?.Host, cell is { Scope: not null } ? MapWording.Scope(cell) : null, cell?.Label, cell?.Source);
}
