using AzCfg.Core.Model;

namespace AzCfg.Core.Abstractions;

public interface IResourceDiscovery
{
    Task<IReadOnlyList<AzureResource>> FindAppConfigStoresAsync(CancellationToken ct);
    Task<IReadOnlyList<AzureResource>> FindKeyVaultsAsync(CancellationToken ct);

    /// <summary>App Services and Function Apps (<c>Microsoft.Web/sites</c>) visible to the signed-in account, binding candidates for remotes (ADR 0014).</summary>
    Task<IReadOnlyList<AzureResource>> FindAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AzureResource>>([]);
}
