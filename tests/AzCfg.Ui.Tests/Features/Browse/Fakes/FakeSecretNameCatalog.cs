using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

internal sealed class FakeSecretNameCatalog : ISecretNameCatalog
{
    public List<SecretNameInfo> Names { get; } = [];

    /// <summary>False: the environment has no vault yet (<c>SecretNameList.Vault</c> is <c>null</c>).</summary>
    public bool VaultKnown { get; set; } = true;

    public Exception? Failure { get; set; }

    /// <summary>When set, the listing completes only after this task (a slow vault).</summary>
    public Task? Gate { get; set; }

    public int Calls { get; private set; }

    /// <summary>The names of the environments whose vault was asked for, in order.</summary>
    public List<string> Environments { get; } = [];

    public async Task<SecretNameList> GetAsync(ProjectBinding binding, ConfigEnvironment env, bool refresh, CancellationToken ct)
    {
        Calls++;
        Environments.Add(env.Name);
        if (Gate is { } gate)
        {
            await gate;
        }

        return Failure is { } failure
            ? throw failure
            : new SecretNameList(VaultKnown ? new Uri("https://kv.vault.azure.net") : null, [.. Names]);
    }
}
