namespace AzCfg.Core.Remotes;

/// <summary>A resolved non-primary remote of one environment: its binding name and location (ADR 0014, amendment 2).</summary>
public sealed record BoundRemote(string Name, RemoteLocation Location, IReadOnlyList<string>? Keep = null);
