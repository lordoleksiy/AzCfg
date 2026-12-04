using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0019: <see cref="ISyncService.InspectAsync"/> is one remote read with the same results as the three separate calls.</summary>
public sealed class SyncServiceInspectTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri SecretUri = new("https://vault.vault.azure.net/secrets/Db--Password/v1");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false, "Development");
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly ProjectBinding Binding = new("/repo", "orders", Target, Target, new Dictionary<string, Uri>()) { ActiveEnvironment = "dev" };

    private static readonly ConfigEntry[] Entries =
    [
        new("A", ConfigScope.Service, new ConfigValue.Plain("1"), "e1"),
        new("Db:Password", ConfigScope.Service, new ConfigValue.KeyVaultRef(SecretUri), "e2"),
    ];

    private sealed class CountingSecretStore : ISecretStore
    {
        public int Gets { get; private set; }

        public Task<string> GetAsync(Uri secretUri, CancellationToken ct)
        {
            Gets++;
            return Task.FromResult("AZCFG-TEST-SECRET-7f3a");
        }

        public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct) => throw new NotSupportedException();
    }

    private static (SyncService Service, FakeConfigStore Store, CountingSecretStore Secrets) Create()
    {
        var store = new FakeConfigStore([], new() { ["dev"] = Entries });
        var secrets = new CountingSecretStore();
        var target = new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) { Contents = [new LocalValue("A", "2")] };
        return (new SyncService(store, secrets, new FakeUserStateStore(), new HmacSecretFingerprinter(new byte[32]), [target]), store, secrets);
    }

    [Fact]
    public async Task InspectAsync_ReadsAppConfigurationOnceAndEachSecretOnce()
    {
        var (service, store, secrets) = Create();

        await service.InspectAsync(Binding, Env, Ct);

        Assert.Equal(1, store.ReadCount);
        Assert.Equal(1, secrets.Gets);
    }

    [Fact]
    public async Task InspectAsync_GivesTheSameResultsAsTheSeparateCalls()
    {
        var (service, _, _) = Create();

        var inspection = await service.InspectAsync(Binding, Env, Ct);

        Assert.Equivalent(await service.ReadRemoteConfigAsync(Binding, Env, Ct), inspection.Remote);
        Assert.Equivalent(await service.DiffAsync(Binding, Env, Ct), inspection.Diff);
        Assert.Equivalent(await service.StatusAsync(Binding, Env, Ct), inspection.Summary);
    }

    [Fact]
    public async Task InspectAsync_ForANonActiveEnvironment_HasAnInactiveSummary()
    {
        var (service, _, _) = Create();

        var inspection = await service.InspectAsync(Binding with { ActiveEnvironment = "stage" }, Env, Ct);

        Assert.False(inspection.Summary.IsActive);
    }

    [Fact]
    public async Task InspectAsync_WithPrefetchedRemote_ReadsNoAppConfigurationAndSeesNewLocalFiles()
    {
        var store = new FakeConfigStore([], new() { ["dev"] = Entries });
        var target = new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) { Contents = [new LocalValue("A", "2")] };
        var service = new SyncService(store, new CountingSecretStore(), new FakeUserStateStore(), new HmacSecretFingerprinter(new byte[32]), [target]);
        var first = await service.InspectAsync(Binding, Env, Ct);
        var reads = store.ReadCount;

        target.Contents = [new LocalValue("A", "1")];
        var second = await service.InspectAsync(Binding, Env, first.Remote, Ct);

        Assert.Equal(reads, store.ReadCount);
        Assert.Same(first.Remote, second.Remote);
        Assert.NotEqual(first.Diff.Items.Single(i => i.Key == "A").Kind, second.Diff.Items.Single(i => i.Key == "A").Kind);
    }
}
