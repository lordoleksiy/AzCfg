using System.Collections.Concurrent;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0019 amendment (1.4.1): view reads fingerprint Key Vault references through the cache; pull still reads values.</summary>
public sealed class SyncServiceKeyVaultReadsTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri Versioned = new("https://kv.vault.azure.net/secrets/Db--Password/v1");
    private static readonly Uri Versionless = new("https://kv.vault.azure.net/secrets/Api--Key");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false, "Development");
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.UserSecrets, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly ProjectBinding Binding = new("/repo", "orders", Target, Target, new Dictionary<string, Uri>()) { ActiveEnvironment = "dev" };

    private static readonly ConfigEntry[] Entries =
    [
        new("A", ConfigScope.Service, new ConfigValue.Plain("1"), "e1"),
        new("Db:Password", ConfigScope.Service, new ConfigValue.KeyVaultRef(Versioned), "e2"),
        new("Api:Key", ConfigScope.Service, new ConfigValue.KeyVaultRef(Versionless), "e3"),
    ];

    private sealed class CountingSecretStore : ISecretStore
    {
        public ConcurrentQueue<Uri> Gets { get; } = new();
        public ConcurrentQueue<Uri> Lists { get; } = new();

        public Task<string> GetAsync(Uri secretUri, CancellationToken ct)
        {
            Gets.Enqueue(secretUri);
            return Task.FromResult("AZCFG-TEST-SECRET-7f3a");
        }

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct)
        {
            Lists.Enqueue(vaultUri);
            return Task.FromResult<IReadOnlyList<SecretNameInfo>>([new SecretNameInfo("Api--Key", true) { UpdatedOn = DateTimeOffset.UnixEpoch }]);
        }

        public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => throw new NotSupportedException();
    }

    private static (SyncService Service, CountingSecretStore Secrets, SecretFingerprints Cache) Create()
    {
        var secrets = new CountingSecretStore();
        var fingerprinter = new HmacSecretFingerprinter(new byte[32]);
        var cache = new SecretFingerprints(secrets, fingerprinter);
        var store = new FakeConfigStore([], new() { ["dev"] = Entries });
        var target = new FakeLocalTarget(LocalTargetKind.UserSecrets);
        return (new SyncService(store, secrets, new FakeUserStateStore(), fingerprinter, [target], null, cache), secrets, cache);
    }

    [Fact]
    public async Task SecondReadOfAnUnchangedView_ListsTheVaultOnly()
    {
        var (service, secrets, _) = Create();

        var first = await service.InspectAsync(Binding, Env, Ct);
        var gets = secrets.Gets.Count;
        var second = await service.InspectAsync(Binding, Env, Ct);

        Assert.Equal(2, gets);
        Assert.Equal(gets, secrets.Gets.Count);
        Assert.Equal(2, secrets.Lists.Count);
        Assert.Equal((first.Summary.RemoteChanges, first.Summary.LocalChanges), (second.Summary.RemoteChanges, second.Summary.LocalChanges));
    }

    [Fact]
    public async Task Clear_MakesTheNextViewReadGetEverySecret()
    {
        var (service, secrets, cache) = Create();
        await service.InspectAsync(Binding, Env, Ct);

        cache.Clear();
        await service.StatusAsync(Binding, Env, Ct);

        Assert.Equal(4, secrets.Gets.Count);
    }

    [Fact]
    public async Task Pull_StillReadsEverySecretValue()
    {
        var (service, secrets, _) = Create();
        await service.InspectAsync(Binding, Env, Ct);

        await service.PullAsync(Binding, Env, null, true, Ct);

        Assert.Equal(4, secrets.Gets.Count);
    }
}
