using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>Header of a service group; the counts cover every key of the service, whatever the filters.</summary>
public sealed record MapGroupItem(MapService Service, int MissingCount, int DifferenceCount, bool Expanded) : MapListItem;
