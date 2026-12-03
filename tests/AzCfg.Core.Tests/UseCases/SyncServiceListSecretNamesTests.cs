using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>1.1.1: names of the vault new references of an environment point at (bound vault, else the most frequent one).</summary>
public sealed class SyncServiceListSecretNamesTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri Vault = new("https://vault.vault.azure.net/");
    private static readonly Uri Other = new("https://other.vault.azure.net/");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static ProjectBinding Binding(Uri? vault) =>
        new("/repo", "orders", Target, Target, vault is null ? new Dictionary<string, Uri>() : new Dictionary<string, Uri> { ["dev"] = vault }, "dev");

    private static ConfigEntry Ref(string key, Uri vault) => new(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(new($"{vault}secrets/{key}")), "etag");

    private static (SyncService Service, FakeSecretStore Secrets) Create(params ConfigEntry[] entries)
    {
        var secrets = new FakeSecretStore([]);
        secrets.Names.AddRange([new("orders--Db--Password", true), new("old", false)]);
        var service = new SyncService(new FakeConfigStore([], new() { ["dev"] = entries }), secrets, new FakeUserStateStore(), new HmacSecretFingerprinter(new byte[32]), [new FakeLocalTarget(LocalTargetKind.AppSettingsLocal)]);
        return (service, secrets);
    }

    [Fact]
    public async Task BoundVault_ListsItsNamesWithoutReadingAzure()
    {
        var (service, secrets) = Create(Ref("A", Other));

        var list = await service.ListSecretNamesAsync(Binding(Vault), Env, Ct);

        Assert.Equal(Vault, list.Vault);
        Assert.Equal([new SecretNameInfo("orders--Db--Password", true), new("old", false)], list.Names);
        Assert.Equal(Vault, Assert.Single(secrets.ListCalls));
    }

    [Fact]
    public async Task NoBoundVault_UsesMostFrequentVaultOfReferences()
    {
        var (service, secrets) = Create(Ref("A", Other), Ref("B", Vault), Ref("C", Vault));

        var list = await service.ListSecretNamesAsync(Binding(null), Env, Ct);

        Assert.Equal(new Uri("https://vault.vault.azure.net"), list.Vault);
        Assert.Equal(new Uri("https://vault.vault.azure.net"), Assert.Single(secrets.ListCalls));
    }

    [Fact]
    public async Task NoKnownVault_ListsNothing()
    {
        var (service, secrets) = Create(new ConfigEntry("A", ConfigScope.Service, new ConfigValue.Plain("1"), "etag"));

        var list = await service.ListSecretNamesAsync(Binding(null), Env, Ct);

        Assert.Equal(new SecretNameList(null, []), list);
        Assert.Empty(secrets.ListCalls);
    }

    [Fact]
    public async Task ForbiddenVault_Throws()
    {
        var (service, secrets) = Create();
        secrets.ListThrows = true;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListSecretNamesAsync(Binding(Vault), Env, Ct));
    }
}
