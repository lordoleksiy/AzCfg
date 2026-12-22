using System.Diagnostics;
using System.Text.Json;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Infrastructure.Tests.Map;

/// <summary><see cref="EnvironmentMapService"/> over the in-memory Azure world (ADR 0023).</summary>
public sealed class EnvironmentMapServiceTests
{
    private const string Dev = "https://dev.azconfig.io";
    private const string Prod = "https://prod.azconfig.io";
    private const string Vault = "https://kv.vault.azure.net";
    private const string AppId = "/subscriptions/s/app";

    private static readonly ConfigEnvironment[] Environments = [new("dev", new Uri(Dev), null, false), new("prod", new Uri(Prod), null, true)];

    private readonly InMemoryAppConfig _config = new();
    private readonly NamesOnlySecrets _secrets = new();
    private readonly InMemoryUserStateStore _state = new();
    private readonly StubLayers _layers = new();
    private readonly StubApps _apps = new();

    private EnvironmentMapService Service(IConfigStore? store = null) =>
        new(store ?? _config, _secrets, _state, _layers, [new AppServiceSettingsProvider(_apps)], new StubErrors());

    private static ProjectBinding Binding(string repo, string service, IReadOnlyList<RemoteBinding>? remotes = null, Dictionary<string, Uri>? vaults = null)
    {
        var target = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, $"{repo}/P.csproj", LocalFileFormat.NestedJson);
        return new(repo, service, target, target, vaults ?? [], Remotes: remotes);
    }

    [Fact]
    public async Task GetAsync_ReadsEachStoreOnce_AndNeverASecretValue()
    {
        _config.Set(Dev, "orders:A", "1");
        _config.SetSecretReference(Prod, "billing:Pwd", _secrets.Inner.Add(Vault, "pwd", "CANARY"));
        await _state.SaveBindingAsync(Binding("/orders", "orders"), default);

        var map = await Service().GetAsync(Environments, new(Secrets: true), default);

        Assert.Equal(["billing", "orders"], map.Services.Select(s => s.Name));
        Assert.Equal(2, _config.FullReads);
        Assert.Equal([new Uri(Vault)], _secrets.Listed);
        Assert.DoesNotContain("CANARY", JsonSerializer.Serialize(map), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_WithoutSecretsOption_ListsNoVault()
    {
        _config.SetSecretReference(Dev, "orders:Pwd", _secrets.Inner.Add(Vault, "pwd", "x"));

        var map = await Service().GetAsync(Environments, new(), default);

        Assert.Null(map.Secrets);
        Assert.Empty(_secrets.Listed);
    }

    [Fact]
    public async Task GetAsync_StoreDenied_OtherColumnsWork_AndSecretsSayWhatWasNotRead()
    {
        _config.SetSecretReference(Dev, "orders:Pwd", _secrets.Inner.Add(Vault, "pwd", "x"));

        var map = await Service(new DeniedStore(_config, "prod")).GetAsync(Environments, new(Secrets: true), default);

        Assert.Equal([EnvironmentAccess.Ok, EnvironmentAccess.Ok, EnvironmentAccess.Forbidden], map.Columns.Select(c => c.Access));
        Assert.Equal(["prod"], map.Secrets!.Unread);
        Assert.Single(map.Services);
    }

    [Fact]
    public async Task GetAsync_UnreferencedSecrets_CountOverriddenLabelCopiesAndPlatformSettings()
    {
        foreach (var name in new[] { "Used", "other-label", "overridden", "webjobs", "orphan" })
        {
            _secrets.Inner.Add(Vault, name, "x");
        }

        _config.SetSecretReference(Dev, "orders:A", new Uri($"{Vault}/secrets/used/v1"));
        _config.SetSecretReference(Dev, "orders:A", new Uri($"{Vault}/secrets/other-label"), "x");
        _config.SetSecretReference(Dev, "global:B", new Uri($"{Vault}/secrets/overridden"));
        _config.Set(Dev, "orders:B", "plain");
        _apps.Settings["AzureWebJobsStorage"] = $"@Microsoft.KeyVault(SecretUri={Vault}/secrets/webjobs)";
        await _state.SaveBindingAsync(Binding("/orders", "orders", [Web()]), default);

        var vault = Assert.Single((await Service().GetAsync(Environments, new(Secrets: true), default)).Secrets!.Vaults);

        Assert.Equal((5, "orphan"), (vault.SecretCount, Assert.Single(vault.Unreferenced).Name));
    }

    [Fact]
    public async Task GetAsync_AppUnreadable_IsNamedInUnread()
    {
        _apps.Denied = true;
        await _state.SaveBindingAsync(Binding("/orders", "orders", [Web()]), default);

        Assert.Equal(["orders: dev@web"], (await Service().GetAsync(Environments, new(Secrets: true), default)).Secrets!.Unread);
    }

    [Fact]
    public async Task GetAsync_VaultDenied_IsUnavailable_AndBoundVaultsAreListedToo()
    {
        _secrets.Denied = new Uri("https://kv2.vault.azure.net");
        _secrets.Inner.Add(Vault, "orphan", "x");
        await _state.SaveBindingAsync(Binding("/orders", "orders", vaults: new() { ["dev"] = new(Vault + "/"), ["prod"] = _secrets.Denied }), default);

        var vaults = (await Service().GetAsync(Environments, new(Secrets: true), default)).Secrets!.Vaults;

        Assert.Equal([EnvironmentAccess.Ok, EnvironmentAccess.Forbidden], vaults.Select(v => v.Access));
        Assert.Single(vaults[0].Unreferenced);
        Assert.Empty(vaults[1].Unreferenced);
    }

    [Fact]
    public async Task GetAsync_SeveralProjects_UsesTheFirstWithFiles()
    {
        _config.Set(Dev, "orders:A", "1");
        await _state.SaveBindingAsync(Binding("/a-deleted", "orders"), default);
        await _state.SaveBindingAsync(Binding("/b", "orders"), default);
        _layers.WithFiles.Add("/b");

        var service = Assert.Single((await Service().GetAsync(Environments, new(), default)).Services);

        Assert.Equal("/b", service.Project!.RepoPath);
        Assert.NotNull(service.Rows[0].Cells[0]);
    }

    [Fact]
    public async Task GetAsync_OnlyDeletedOrBrokenProjects_DoNotBreakTheMap()
    {
        _config.Set(Dev, "orders:A", "1");
        _config.Set(Dev, "billing:A", "1");
        await _state.SaveBindingAsync(Binding("/deleted", "orders"), default);
        await _state.SaveBindingAsync(Binding("/broken", "billing"), default);
        _layers.Broken.Add("/broken");

        var services = (await Service().GetAsync(Environments, new(), default)).Services;

        Assert.Equal(MapRelation.Unavailable, services[0].Rows[0].Cells[0]!.Relation);
        Assert.Null(services[1].Rows[0].Cells[0]);
        Assert.Equal("/deleted", services[1].Project!.RepoPath);
    }

    [Fact]
    public async Task GetAsync_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(new CancelledStore()).GetAsync(Environments, new(), cts.Token));
    }

    [Fact]
    public async Task GetAsync_HundredServicesThreeEnvironments_IsFastAndReadsThreeTimes()
    {
        ConfigEnvironment[] environments = [.. Environments, new("stage", new Uri("https://stage.azconfig.io"), null, false)];
        foreach (var env in environments)
        {
            for (var service = 0; service < 100; service++)
            {
                for (var key = 0; key < 50; key++)
                {
                    _config.Set(env.StoreEndpoint.OriginalString, $"svc{service:D3}:Section:Key{key}", $"{env.Name}-{key % 3}");
                }
            }
        }

        var watch = Stopwatch.StartNew();
        var map = await Service().GetAsync(environments, new(Secrets: true), default);
        watch.Stop();

        Assert.Equal((100, 5000), (map.Services.Count, map.Services.Sum(s => s.Rows.Count)));
        Assert.Equal(3, _config.FullReads);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Took {watch.Elapsed}.");
    }

    private static RemoteBinding Web() =>
        new("web", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = new(RemoteKind.AppServiceSettings, AppId) });

    /// <summary>Lists names; any read of a value fails the test.</summary>
    private sealed class NamesOnlySecrets : ISecretStore
    {
        public InMemorySecretStore Inner { get; } = new();

        public List<Uri> Listed { get; } = [];

        public Uri? Denied { get; set; }

        public Task<string> GetAsync(Uri secretUri, CancellationToken ct) => throw new InvalidOperationException("The map must not read a secret value.");

        public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct)
        {
            Listed.Add(vaultUri);
            return vaultUri == Denied ? throw new UnauthorizedAccessException() : Inner.ListNamesAsync(vaultUri, ct);
        }
    }

    private sealed class StubLayers : IConfigLayersService
    {
        public HashSet<string> WithFiles { get; } = [];

        public HashSet<string> Broken { get; } = [];

        public Task<ConfigLayers> GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct) =>
            Broken.Contains(binding.RepoPath) ? throw new JsonException()
            : Task.FromResult(new ConfigLayers(runtimeEnvironment, WithFiles.Contains(binding.RepoPath) ? [new(ConfigLayerKind.AppSettings, "appsettings.json", true)] : [], []));
    }

    private sealed class StubApps : IAppSettingsStore
    {
        public Dictionary<string, string> Settings { get; } = [];

        public bool Denied { get; set; }

        public Task<AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct) =>
            Denied ? throw new UnauthorizedAccessException() : Task.FromResult(new AppSettingsSnapshot(Settings, null));

        public Task<ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class StubErrors : IAccessErrorClassifier
    {
        public AccessFailure Classify(Exception ex) => new(EnvironmentAccess.Forbidden, "no access");
    }

    private abstract class ReadOnlyStore : IConfigStore
    {
        public abstract IAsyncEnumerable<StoreEntry> ReadAllAsync(ConfigEnvironment env, CancellationToken ct);

        public IAsyncEnumerable<ConfigEntry> ReadAsync(ConfigEnvironment env, string service, CancellationToken ct) => throw new NotSupportedException();

        public IAsyncEnumerable<string> ListServicePrefixesAsync(ConfigEnvironment env, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApplyResult> ApplyAsync(ConfigEnvironment env, string service, IReadOnlyList<Change> changes, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListLabelsAsync(Uri storeEndpoint, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class DeniedStore(InMemoryAppConfig inner, string denied) : ReadOnlyStore
    {
        public override IAsyncEnumerable<StoreEntry> ReadAllAsync(ConfigEnvironment env, CancellationToken ct) =>
            env.Name == denied ? throw new UnauthorizedAccessException() : inner.ReadAllAsync(env, ct);
    }

    private sealed class CancelledStore : ReadOnlyStore
    {
        public override IAsyncEnumerable<StoreEntry> ReadAllAsync(ConfigEnvironment env, CancellationToken ct) => throw new OperationCanceledException(ct);
    }
}
