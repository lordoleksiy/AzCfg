using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

internal sealed class FakeSecretNameCatalog : ISecretNameCatalog
{
    public List<SecretNameInfo> Names { get; } = [];

    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    public Task<SecretNameList> GetAsync(ProjectBinding binding, ConfigEnvironment env, bool refresh, CancellationToken ct)
    {
        Calls++;
        return Failure is { } failure
            ? throw failure
            : Task.FromResult(new SecretNameList(new Uri("https://kv.vault.azure.net"), [.. Names]));
    }
}
