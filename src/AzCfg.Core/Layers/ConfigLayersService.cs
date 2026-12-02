using AzCfg.Core.Model;

namespace AzCfg.Core.Layers;

/// <summary>
/// <see cref="IConfigLayersService"/> (ADR 0017 D6). Contract placeholder: returns no layers and no keys until session S2b
/// implements the layer reading; the signature and result shape are final.
/// </summary>
public sealed class ConfigLayersService : IConfigLayersService
{
    public Task<ConfigLayers> GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeEnvironment);

        return Task.FromResult(new ConfigLayers(runtimeEnvironment, [], []));
    }
}
