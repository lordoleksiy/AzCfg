using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.InMemory;

/// <summary>Returns the App Configuration stores, Key Vaults and apps added by the scenario (no Azure Resource Graph).</summary>
public sealed class FixedResourceDiscovery : IResourceDiscovery
{
    private readonly List<AzureResource> _stores = [];
    private readonly List<AzureResource> _vaults = [];
    private readonly List<AzureResource> _apps = [];

    public void AddStore(string name, string endpoint, IReadOnlyDictionary<string, string>? tags = null) =>
        _stores.Add(Resource("Microsoft.AppConfiguration/configurationStores", name, endpoint, tags));

    public void AddVault(string name, string endpoint) => _vaults.Add(Resource("Microsoft.KeyVault/vaults", name, endpoint, null));

    /// <summary>Adds a Web App / Function App; returns its ARM resource id (use it with <see cref="InMemoryAppSettingsStore"/>).</summary>
    public string AddApp(string name, string defaultHostName, IReadOnlyDictionary<string, string>? tags = null)
    {
        var app = Resource("Microsoft.Web/sites", name, "https://" + defaultHostName, tags);
        _apps.Add(app);
        return app.Id;
    }

    public Task<IReadOnlyList<AzureResource>> FindAppConfigStoresAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AzureResource>>([.. _stores]);

    public Task<IReadOnlyList<AzureResource>> FindKeyVaultsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AzureResource>>([.. _vaults]);

    public Task<IReadOnlyList<AzureResource>> FindAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AzureResource>>([.. _apps]);

    private static AzureResource Resource(string type, string name, string endpoint, IReadOnlyDictionary<string, string>? tags) =>
        new($"/subscriptions/sub/resourceGroups/rg/providers/{type}/{name}", name, new Uri(endpoint), "sub", "rg", tags ?? new Dictionary<string, string>());
}
