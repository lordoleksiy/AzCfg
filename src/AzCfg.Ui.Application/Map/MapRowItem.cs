using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>A key row of a service group.</summary>
public sealed record MapRowItem(MapService Service, MapRow Row) : MapListItem;
