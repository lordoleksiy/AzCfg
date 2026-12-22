using AzCfg.Core.Model;

namespace AzCfg.Core.Map;

public interface IEnvironmentMapService
{
    /// <summary>
    /// Builds the map with one read per environment (resolved ones, in column order). An inaccessible store, app or vault becomes an
    /// unavailable part of the result, never an exception. Never reads a secret value.
    /// </summary>
    Task<EnvironmentMap> GetAsync(IReadOnlyList<ConfigEnvironment> environments, EnvironmentMapOptions options, CancellationToken ct);
}
