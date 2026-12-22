namespace AzCfg.Core.Map;

/// <summary><see cref="Services"/> limits the map to these names (ignoring case; <c>global</c> is one); <c>null</c> = all. <see cref="Secrets"/> also lists unreferenced secrets.</summary>
public sealed record EnvironmentMapOptions(IReadOnlyList<string>? Services = null, bool Secrets = false);
