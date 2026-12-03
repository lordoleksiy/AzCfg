using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>Secret names of the vault an environment's new Key Vault references point at, for the Browse › Add key picker (names only, never values).</summary>
public interface ISecretNameCatalog
{
    /// <summary>
    /// <c>ISyncService.ListSecretNamesAsync</c>, cached for the UI session per project, environment and bound vault; a failure is not
    /// cached (it throws, the next call asks Azure again). <paramref name="refresh"/> bypasses and replaces the cache.
    /// </summary>
    Task<SecretNameList> GetAsync(ProjectBinding binding, ConfigEnvironment env, bool refresh, CancellationToken ct);
}
