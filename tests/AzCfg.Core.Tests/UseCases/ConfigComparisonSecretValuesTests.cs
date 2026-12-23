using System.Text.Json;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0024 D8: comparing secrets between environments by fingerprint, on request only.</summary>
public sealed class ConfigComparisonSecretValuesTests
{
    private const string Canary = "CANARY-secret-value-123";
    private static readonly HmacSecretFingerprinter Fingerprinter = new(new byte[32]);
    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly ConfigEnvironment Prod = new("prod", new Uri("https://prod.azconfig.io"), null, true);
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly ProjectBinding Binding = new("/repo", "orders", Target, Target, new Dictionary<string, Uri>());

    private static readonly Uri DevA = new("https://kv-dev.vault.azure.net/secrets/a/v1");
    private static readonly Uri ProdA = new("https://kv-prod.vault.azure.net/secrets/a/v1");
    private static readonly Uri DevB = new("https://kv-dev.vault.azure.net/secrets/b/v1");
    private static readonly Uri ProdB = new("https://kv-prod.vault.azure.net/secrets/b/v1");
    private static readonly Uri DevC = new("https://kv-dev.vault.azure.net/secrets/c/v1");
    private static readonly Uri ProdC = new("https://kv-prod.vault.azure.net/secrets/c/v1");
    private static readonly Uri Shared = new("https://kv-shared.vault.azure.net/secrets/s/v1");

    private static ConfigEntry Ref(string key, Uri uri) => new(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(uri), "etag");

    private static (ConfigComparisonService Service, FakeSecretStore Secrets) Create(ConfigEntry[] dev, ConfigEntry[] prod, Dictionary<Uri, string> values)
    {
        var secrets = new FakeSecretStore(values) { ExistsByDefault = true };
        var store = new FakeConfigStore([], new() { ["dev"] = dev, ["prod"] = prod });
        var sync = new SyncService(store, secrets, new FakeUserStateStore(), Fingerprinter, [new FakeLocalTarget(LocalTargetKind.AppSettingsLocal)]);
        return (new(sync, new SecretFingerprints(secrets, Fingerprinter)), secrets);
    }

    private static Dictionary<Uri, string> Values() => new()
    {
        [DevA] = Canary,
        [ProdA] = Canary,
        [DevB] = Canary,
        [ProdB] = "another-value",
        [Shared] = "s",
    };

    [Fact]
    public async Task WithoutTheOption_NoSecretIsReadAndNoValueComparisonIsGiven()
    {
        var (sut, secrets) = Create([Ref("A", DevA)], [Ref("A", ProdA)], Values());

        var result = await sut.CompareAsync(Binding, new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), new CompareOptions(), default);

        Assert.Null(result.Items.Single().SecretValues);
        Assert.Empty(secrets.ListCalls);
        Assert.Empty(secrets.Reads);
    }

    [Fact]
    public async Task WithTheOption_EverySecretOnBothSidesIsSameDifferentOrUnreadable_AndNothingElseIsGiven()
    {
        var (sut, _) = Create(
            [Ref("A", DevA), Ref("B", DevB), Ref("C", DevC), new("Plain", ConfigScope.Service, new ConfigValue.Plain("x")), Ref("OnlyDev", DevA)],
            [Ref("A", ProdA), Ref("B", ProdB), Ref("C", ProdC), new("Plain", ConfigScope.Service, new ConfigValue.Plain("x"))],
            Values());

        var result = await sut.CompareAsync(Binding, new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), new CompareOptions(SecretValues: true), default);

        var byKey = result.Items.ToDictionary(i => i.Key, i => i.SecretValues);
        Assert.Equal(SecretValueComparison.Same, byKey["A"]);
        Assert.Equal(SecretValueComparison.Different, byKey["B"]);
        Assert.Equal(SecretValueComparison.Unreadable, byKey["C"]);
        Assert.Null(byKey["Plain"]);
        Assert.Null(byKey["OnlyDev"]);
        var json = JsonSerializer.Serialize(result);
        Assert.DoesNotContain(Canary, json, StringComparison.Ordinal);
        Assert.DoesNotContain("another-value", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneUnreadableSecret_NeverHidesTheOthers()
    {
        var values = Values();
        var (sut, _) = Create([Ref("A", DevA), Ref("C", DevC)], [Ref("A", ProdA), Ref("C", ProdC)], values);

        var result = await sut.CompareAsync(Binding, new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), new CompareOptions(true), default);

        Assert.Equal([SecretValueComparison.Same, SecretValueComparison.Unreadable], result.Items.Select(i => i.SecretValues!.Value));
    }

    [Fact]
    public async Task TheSameSecretInTheSameVault_IsMarkedWithoutOptionAndIsSameWithoutAnyRead()
    {
        var (sut, secrets) = Create([Ref("S", Shared)], [Ref("S", new("https://KV-SHARED.vault.azure.net/secrets/S/v1")), Ref("Other", DevA)], Values());

        var plain = await sut.CompareAsync(Binding, new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), default);
        var withValues = await sut.CompareAsync(Binding, new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), new CompareOptions(true), default);

        Assert.True(plain.Items.Single(i => i.Key == "S").SameSecret);
        Assert.False(plain.Items.Single(i => i.Key == "Other").SameSecret);
        Assert.Null(plain.Items.Single(i => i.Key == "S").SecretValues);
        Assert.Equal(SecretValueComparison.Same, withValues.Items.Single(i => i.Key == "S").SecretValues);
        Assert.Empty(secrets.Reads);
    }

    [Fact]
    public async Task EachDistinctSecretIsReadOnce_AndAVaultIsListedOncePerCall()
    {
        var values = new Dictionary<Uri, string> { [DevA] = "1", [ProdA] = "1", [DevB] = "2", [ProdB] = "2" };
        var (sut, secrets) = Create([Ref("A", DevA), Ref("A2", DevA), Ref("B", DevB)], [Ref("A", ProdA), Ref("A2", ProdA), Ref("B", ProdB)], values);

        var result = await sut.CompareAsync(Binding, new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), new CompareOptions(true), default);

        Assert.All(result.Items, i => Assert.Equal(SecretValueComparison.Same, i.SecretValues));
        Assert.Equal(4, secrets.Reads.Count);
        Assert.Equal(4, secrets.Reads.Distinct().Count());
    }

    [Fact]
    public async Task WithALocalSide_TheOptionChangesNothing()
    {
        var (sut, _) = Create([Ref("A", DevA)], [], Values());

        var plain = await sut.CompareAsync(Binding, new CompareSide.Local(), new CompareSide.Environment(Dev), default);
        var withOption = await sut.CompareAsync(Binding, new CompareSide.Local(), new CompareSide.Environment(Dev), new CompareOptions(true), default);

        Assert.Equal(plain.Items.Select(i => (i.Key, i.Kind, i.SameSecret, i.SecretValues)), withOption.Items.Select(i => (i.Key, i.Kind, i.SameSecret, i.SecretValues)));
    }
}
