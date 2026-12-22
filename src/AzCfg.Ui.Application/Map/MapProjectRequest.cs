using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>"Open project" from the map: the bound project and the key to select, if any.</summary>
public sealed record MapProjectRequest(MapProject Project, string? Key);
