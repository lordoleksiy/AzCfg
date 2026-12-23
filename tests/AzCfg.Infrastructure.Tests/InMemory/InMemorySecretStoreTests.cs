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
        Assert.Equal([("off", false), ("on", true)], (await store.ListNamesAsync(new(Vault), default)).Select(n => (n.Name, n.Enabled)));
    }

    [Fact]
    public async Task SetAsync_WritingADisabledSecret_EnablesItAgainAsKeyVaultDoesWithANewVersion()
    {
        var store = new InMemorySecretStore();
        store.Disable(store.Add(Vault, "off", "y"));

        await store.SetAsync(new(Vault), "off", "z", default);

        Assert.Equal(SecretPresence.Enabled, await store.GetPresenceAsync(new(Vault + "secrets/off"), default));
    }

    [Fact]
    public async Task EveryWrite_StampsAStrictlyLaterWholeSecondUpdatedOn_EvenWithAFrozenClock()
    {
        var store = new InMemorySecretStore(new FrozenClock());
        store.Add(Vault, "a", "x");
        var first = (await store.ListNamesAsync(new(Vault), default)).Single().UpdatedOn;
        await store.SetAsync(new(Vault), "a", "y", default);
        var second = (await store.ListNamesAsync(new(Vault), default)).Single().UpdatedOn;
        await store.SetAsync(new(Vault), "b", "z", default);
        var third = (await store.ListNamesAsync(new(Vault), default)).Single(n => n.Name == "b").UpdatedOn;

        Assert.True(first < second && second < third);
        Assert.All(new[] { first, second, third }, t => Assert.Equal(0, t!.Value.Ticks % TimeSpan.TicksPerSecond));
    }

    [Fact]
    public async Task DisablingASecret_DoesNotChangeItsUpdatedOn()
    {
        var store = new InMemorySecretStore();
        var uri = store.Add(Vault, "a", "x");
        var before = (await store.ListNamesAsync(new(Vault), default)).Single().UpdatedOn;

        store.Disable(uri);

        Assert.Equal(before, (await store.ListNamesAsync(new(Vault), default)).Single().UpdatedOn);
    }

    private sealed class FrozenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 12, 0, 0, 500, TimeSpan.Zero);
    }
}
