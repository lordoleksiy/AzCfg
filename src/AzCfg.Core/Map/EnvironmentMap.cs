namespace AzCfg.Core.Map;

/// <summary>
/// Every service of the stores × <c>local</c> and the profile's environments (ADR 0023). Read-only and without secret values.
/// <see cref="Services"/>: <c>global</c> first (when it has keys), then services by name (ordinal).
/// </summary>
public sealed record EnvironmentMap(IReadOnlyList<MapColumn> Columns, IReadOnlyList<MapService> Services)
{
    /// <summary><c>null</c> unless <see cref="EnvironmentMapOptions.Secrets"/> was set.</summary>
    public MapSecrets? Secrets { get; init; }
}
