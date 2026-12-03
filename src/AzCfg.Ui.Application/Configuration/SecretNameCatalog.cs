using System.Collections.Concurrent;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Application.Configuration;

internal sealed class SecretNameCatalog(ISyncService sync) : ISecretNameCatalog
{
    private readonly ConcurrentDictionary<(string Repo, string Environment, string Vault), SecretNameList> _cache = new();

    public async Task<SecretNameList> GetAsync(ProjectBinding binding, ConfigEnvironment env, bool refresh, CancellationToken ct)
    {
        var key = (binding.RepoPath, env.Name, binding.VaultByEnvironment.GetValueOrDefault(env.Name)?.AbsoluteUri ?? string.Empty);
        if (!refresh && _cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var list = await sync.ListSecretNamesAsync(binding, env, ct);
        _cache[key] = list;
        return list;
    }
}
