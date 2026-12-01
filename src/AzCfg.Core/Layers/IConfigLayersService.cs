using AzCfg.Core.Model;

namespace AzCfg.Core.Layers;

/// <summary>Configuration layers of a bound project (ADR 0017 D6). Reads local files and the last-pull snapshot only; no network.</summary>
public interface IConfigLayersService
{
    /// <summary>
    /// Layers for <paramref name="runtimeEnvironment"/> (the <c>ASPNETCORE_ENVIRONMENT</c>/<c>DOTNET_ENVIRONMENT</c> the caller
    /// chose, e.g. <c>Development</c>; azcfg never reads <c>launchSettings.json</c>). Throws <see cref="ArgumentException"/> when blank.
    /// </summary>
    Task<ConfigLayers> GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct);
}
