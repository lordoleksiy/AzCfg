using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;

namespace AzCfg.Core.Tests.Remotes;

public sealed class AppServiceSettingsProviderTests
{
    private const string Id = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly RemoteLocation Location = new(RemoteKind.AppServiceSettings, Id);

    private static (AppServiceSettingsProvider Provider, FakeAppSettingsStore Store) Create(params (string Key, string Value)[] settings)
    {
        var store = new FakeAppSettingsStore();
        store.Set(Id, null, settings.ToDictionary(s => s.Key, s => s.Value));
        return (new(store), store);
    }

    private static ConfigEntry Plain(string key, string value) => new(key, ConfigScope.Service, new ConfigValue.Plain(value));

    private static async Task<List<ConfigEntry>> Read(AppServiceSettingsProvider p, IReadOnlyList<string>? keep = null) =>
        await p.ReadAsync(Location, "api", keep, Ct).ToListAsync(Ct);

    [Fact]
    public void Describes_Capabilities()
    {
        var (p, _) = Create();

        Assert.Equal(RemoteKind.AppServiceSettings, p.Kind);
        Assert.Equal(RemoteCapabilities.Delete | RemoteCapabilities.KeyVaultReferences | RemoteCapabilities.RestartsOnWrite, p.Capabilities);
    }

    [Fact]
    public async Task Read_MapsDoubleUnderscoreAndColonKeysToCanonical_AllServiceScope()
    {
        var (p, _) = Create(("A__B", "1"), ("C:D", "2"), ("E", "3"));

        var entries = await Read(p);

        Assert.Equal(["A:B", "C:D", "E"], entries.Select(e => e.Key).Order().ToArray());
        Assert.All(entries, e =>
        {
            Assert.Equal(ConfigScope.Service, e.Scope);
            Assert.Null(e.Label);
            Assert.Null(e.ETag);
        });
    }

    [Fact]
    public async Task Read_ParsesKeyVaultReferences()
    {
        var (p, _) = Create(
            ("S1", "@Microsoft.KeyVault(SecretUri=https://v.vault.azure.net/secrets/one/abc)"),
            ("S2", "@Microsoft.KeyVault(VaultName=v;SecretName=two)"));

        var entries = (await Read(p)).ToDictionary(e => e.Key);

        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://v.vault.azure.net/secrets/one/abc")), entries["S1"].Value);
        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://v.vault.azure.net/secrets/two")), entries["S2"].Value);
    }

    [Fact]
    public async Task Read_ExcludesPlatformAndKeepKeys()
    {
        var (p, _) = Create(("WEBSITE_RUN", "1"), ("FUNCTIONS_X", "1"), ("AzureWebJobsStorage", "x"), ("APPINSIGHTS_KEY", "k"),
            ("APPLICATIONINSIGHTS_CONNECTION_STRING", "c"), ("SCM_DO", "1"), ("Mine", "m"), ("Trigger__Conn", "t"));

        var entries = await Read(p, ["Trigger:*"]);

        Assert.Equal(["Mine"], entries.Select(e => e.Key).ToArray());
    }

    [Fact]
    public async Task Apply_AddUpdateDelete_WritesDoubleUnderscoreAndPreservesPlatformAndKeep()
    {
        var (p, store) = Create(("WEBSITE_X", "w"), ("Trigger__Conn", "t"), ("Old", "1"), ("Gone", "g"));
        var changes = new Change[]
        {
            new(ChangeKind.Add, null, Plain("A:B", "new")),
            new(ChangeKind.Update, Plain("Old", "1"), Plain("Old", "2")),
            new(ChangeKind.Delete, Plain("Gone", "g"), null),
        };

        var result = await p.ApplyAsync(Location, "api", changes, ["Trigger:*"], Ct);

        Assert.Equal(new ApplyResult(3, []), result);
        var settings = store.Get(Id);
        Assert.Equal("w", settings["WEBSITE_X"]);
        Assert.Equal("t", settings["Trigger__Conn"]);
        Assert.Equal("new", settings["A__B"]);
        Assert.Equal("2", settings["Old"]);
        Assert.False(settings.ContainsKey("Gone"));
    }

    [Fact]
    public async Task Apply_KeyVaultRef_IsWrittenAsReferenceSyntax()
    {
        var (p, store) = Create();
        var reference = new ConfigEntry("Db:Pwd", ConfigScope.Service, new ConfigValue.KeyVaultRef(new("https://v.vault.azure.net/secrets/pwd")));

        await p.ApplyAsync(Location, "api", [new(ChangeKind.Add, null, reference)], Ct);

        Assert.Equal("@Microsoft.KeyVault(SecretUri=https://v.vault.azure.net/secrets/pwd)", store.Get(Id)["Db__Pwd"]);
    }

    [Fact]
    public async Task Apply_BeforeNoLongerMatches_FailsKeyAndWritesNothing()
    {
        var (p, store) = Create(("A", "changed-remotely"), ("B", "1"));
        var changes = new Change[]
        {
            new(ChangeKind.Update, Plain("A", "1"), Plain("A", "2")),
            new(ChangeKind.Update, Plain("B", "1"), Plain("B", "2")),
        };

        var result = await p.ApplyAsync(Location, "api", changes, Ct);

        Assert.Equal(["A"], result.Failed);
        Assert.Equal(0, result.Applied);
        Assert.DoesNotContain("replace", string.Join(",", store.Calls));
        Assert.Equal("1", store.Get(Id)["B"]);
    }

    [Fact]
    public async Task Apply_AddWhenKeyAppearedMeanwhile_Fails()
    {
        var (p, _) = Create(("A", "x"));

        var result = await p.ApplyAsync(Location, "api", [new(ChangeKind.Add, null, Plain("A", "1"))], Ct);

        Assert.Equal(["A"], result.Failed);
    }

    [Fact]
    public async Task Apply_UsesTheEtagOfTheRead_StaleEtagFails()
    {
        var (_, store) = Create(("Db__Host", "1"), ("Other", "x"));
        var provider = new AppServiceSettingsProvider(new RacingStore(store, Id));

        var result = await provider.ApplyAsync(Location, "api", [new(ChangeKind.Update, Plain("Db:Host", "1"), Plain("Db:Host", "2"))], Ct);

        Assert.Equal(["Db:Host"], result.Failed);
        Assert.Equal("1", store.Get(Id)["Db__Host"]);
    }

    private sealed class RacingStore(FakeAppSettingsStore inner, string id) : AzCfg.Core.Abstractions.IAppSettingsStore
    {
        public async Task<AzCfg.Core.Abstractions.AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct)
        {
            var snapshot = await inner.ReadAsync(resourceId, slot, ct);
            inner.Set(id, null, new Dictionary<string, string>(inner.Get(id)) { ["Other"] = "x" });
            return snapshot;
        }

        public Task<ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct) =>
            inner.ReplaceAsync(resourceId, slot, settings, expectedETag, ct);
    }
}
