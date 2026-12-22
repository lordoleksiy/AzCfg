using AzCfg.Core.Layers;

namespace AzCfg.Core.Map;

/// <summary>The local side of one service: its project, its layers (<c>null</c> = no local column) or the fact that they could not be read.</summary>
public sealed record LocalServiceValues(MapProject Project, ConfigLayers? Layers, IReadOnlyList<string>? Ignore = null, bool Unreadable = false);
