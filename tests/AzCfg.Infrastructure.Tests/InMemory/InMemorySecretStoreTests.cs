using AzCfg.Core.Model;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Infrastructure.Tests.InMemory;

public sealed class InMemorySecretStoreTests
{
    private const string Vault = "https://v.vault.azure.net/";

    [Fact]
    public async Task GetPresenceAsync_MissingEnabledAndDisabled()
    {
        var store = new InMemorySecretStore();
        var enabled = store.Add(Vault, "on", "x");
        var disabled = store.Add(Vault, "off", "y");
        store.Disable(disabled);

        Assert.Equal(SecretPresence.Enabled, await store.GetPresenceAsync(enabled, default));
        Assert.Equal(SecretPresence.Disabled, await store.GetPresenceAsync(disabled, default));
        Assert.Equal(SecretPresence.Missing, await store.GetPresenceAsync(new(Vault + "secrets/none"), default));
    }

    [Fact]
    public async Task DisabledSecret_ExistsIsFalseAndListNamesReportsItDisabled()
    {
        var store = new InMemorySecretStore();
        store.Add(Vault, "on", "x");
        store.Disable(store.Add(Vault, "off", "y"));

        Assert.False(await store.ExistsAsync(new(Vault + "secrets/off/v9"), default));
        Assert.True(await store.ExistsAsync(new(Vault + "secrets/on"), default));
        Assert.Equal([new SecretNameInfo("off", false), new("on", true)], await store.ListNamesAsync(new(Vault), default));
    }

    [Fact]
    public async Task SetAsync_WritingADisabledSecret_EnablesItAgainAsKeyVaultDoesWithANewVersion()
    {
        var store = new InMemorySecretStore();
        store.Disable(store.Add(Vault, "off", "y"));

        await store.SetAsync(new(Vault), "off", "z", default);

        Assert.Equal(SecretPresence.Enabled, await store.GetPresenceAsync(new(Vault + "secrets/off"), default));
    }
}
