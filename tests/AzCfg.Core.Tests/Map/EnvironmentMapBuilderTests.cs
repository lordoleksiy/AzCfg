using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Tests.Map;

public sealed class EnvironmentMapBuilderTests
{
    private static readonly IReadOnlyDictionary<string, LocalServiceValues> NoLocals = new Dictionary<string, LocalServiceValues>();
    private static readonly MapProject Project = new("/repo", "/repo/Orders.csproj");

    private static ConfigEnvironment Env(string name, string? label = null) => new(name, new Uri($"https://{name}.azconfig.io"), label, name == "prod");

    private static StoreEntry Plain(string? service, string key, string value, string? label = null) =>
        new(service, new ConfigEntry(key, service is null ? ConfigScope.Global : ConfigScope.Service, new ConfigValue.Plain(value), null, label));

    private static StoreEntry Ref(string? service, string key, string uri) =>
        new(service, new ConfigEntry(key, service is null ? ConfigScope.Global : ConfigScope.Service, new ConfigValue.KeyVaultRef(new Uri(uri, UriKind.RelativeOrAbsolute))));

    private static StoreRead Read(string env, params StoreEntry[] entries) => new(Env(env), entries);

    private static Dictionary<string, LocalServiceValues> Local(string service, params (string Key, StateValue Value)[] values) => new()
    {
        [service] = new(Project, new ConfigLayers("Development", [new(ConfigLayerKind.AppSettings, "appsettings.json", true)],
            [.. values.Select(v => new KeyLayers(v.Key, [new(0, v.Value)], 0, null, AzureRelation.Unknown))])),
    };

    private static MapRow Single(EnvironmentMap map, string service) => map.Services.Single(s => s.Name == service).Rows.Single();

    private static MapRelation?[] Relations(MapRow row) => [.. row.Cells.Select(c => c?.Relation)];

    [Fact]
    public void Build_ServicesWithoutProject_ListsEveryPrefixAndGlobalFirst()
    {
        var map = EnvironmentMapBuilder.Build(
            [Read("dev", Plain("orders", "A", "1"), Plain(null, "G", "1")), Read("prod", Plain("Billing", "B", "1"))], NoLocals);

        Assert.Equal(["local", "dev", "prod"], map.Columns.Select(c => c.Name));
        Assert.Equal([("global", true), ("Billing", false), ("orders", false)], map.Services.Select(s => (s.Name, s.IsGlobal)));
        Assert.All(map.Services, s => Assert.Null(s.Project));
        Assert.All(map.Services.SelectMany(s => s.Rows), r => Assert.Null(r.Cells[0]));
        Assert.True(map.Columns[2].IsProtected);
    }

    [Fact]
    public void Build_PlainValues_RelateToFirstEnvironmentWithTheKey()
    {
        var row = Single(EnvironmentMapBuilder.Build(
            [Read("dev"), Read("stage", Plain("orders", "A", "1")), Read("test", Plain("orders", "A", "1")), Read("prod", Plain("orders", "A", "2"))], NoLocals), "orders");

        Assert.Equal([null, MapRelation.Missing, MapRelation.Same, MapRelation.Same, MapRelation.Different], Relations(row));
        Assert.True(row.HasMissing);
        Assert.True(row.HasDifference);
        Assert.Equal("2", row.Cells[4]!.Plain);
    }

    [Fact]
    public void Build_References_CompareBySecretNameAcrossVaults()
    {
        var row = Single(EnvironmentMapBuilder.Build(
            [Read("dev", Ref("orders", "Pwd", "https://kv-dev.vault.azure.net/secrets/pwd/v1")), Read("prod", Ref("orders", "Pwd", "https://kv-prod.vault.azure.net/secrets/pwd"))], NoLocals), "orders");

        Assert.Equal([null, MapRelation.Same, MapRelation.Same], Relations(row));
        var cell = row.Cells[2]!;
        Assert.Equal((true, "pwd", new Uri("https://kv-prod.vault.azure.net"), null), (cell.IsSecret, cell.SecretName, cell.Vault, cell.Plain));
    }

    [Fact]
    public void Build_PlainAgainstReference_IsDifferent()
    {
        var row = Single(EnvironmentMapBuilder.Build(
            [Read("dev", Plain("orders", "Pwd", "x")), Read("prod", Ref("orders", "Pwd", "https://kv.vault.azure.net/secrets/pwd"))], NoLocals), "orders");

        Assert.Equal(MapRelation.Different, row.Cells[2]!.Relation);
    }

    [Theory]
    [InlineData("https://kv.vault.azure.net/oops")]
    [InlineData("relative")]
    public void Build_MalformedReference_ShowsASecretWithoutName(string uri)
    {
        var row = Single(EnvironmentMapBuilder.Build(
            [Read("dev", Ref("orders", "Pwd", uri)), Read("prod", Ref("orders", "Pwd", "https://kv.vault.azure.net/secrets/pwd"))], NoLocals), "orders");

        Assert.Equal((true, null), (row.Cells[1]!.IsSecret, row.Cells[1]!.SecretName));
        Assert.Equal(MapRelation.Different, row.Cells[2]!.Relation);
    }

    [Fact]
    public void Build_GlobalInherited_IsNotMissing()
    {
        var map = EnvironmentMapBuilder.Build(
            [Read("dev", Plain(null, "A", "1"), Plain("orders", "A", "2")), Read("prod", Plain(null, "A", "1"))], NoLocals);

        var row = Single(map, "orders");
        Assert.Equal([null, MapRelation.Same, MapRelation.Different], Relations(row));
        Assert.Equal((ConfigScope.Service, ConfigScope.Global), (row.Cells[1]!.Scope, row.Cells[2]!.Scope));
        Assert.False(row.HasMissing);
        Assert.False(Single(map, "global").HasDifference);
    }

    [Fact]
    public void Build_GlobalOnlyKey_IsNotRepeatedInServices()
    {
        var map = EnvironmentMapBuilder.Build([Read("dev", Plain(null, "G", "1"), Plain("orders", "A", "2"))], NoLocals);

        Assert.Equal("A", Single(map, "orders").Key);
    }

    [Fact]
    public void Build_UnreadableStore_MarksColumnAndKeepsTheRest()
    {
        var map = EnvironmentMapBuilder.Build(
            [Read("dev", Plain("orders", "A", "1")), new(Env("prod"), [], new AccessFailure(EnvironmentAccess.Forbidden, "no role"))], NoLocals);

        Assert.Equal((EnvironmentAccess.Forbidden, "no role"), (map.Columns[2].Access, map.Columns[2].Reason));
        var row = Single(map, "orders");
        Assert.Equal([null, MapRelation.Same, MapRelation.Unavailable], Relations(row));
        Assert.False(row.HasMissing);
    }

    [Fact]
    public void Build_LabelMode_PicksTheEnvironmentLabelPerService()
    {
        var read = new StoreRead(Env("dev", "dev"), [Plain("orders", "A", "base"), Plain("orders", "A", "dev", "dev"), Plain("billing", "A", "base")]);

        var map = EnvironmentMapBuilder.Build([read], NoLocals);

        Assert.Equal(("dev", "dev"), (Single(map, "orders").Cells[1]!.Plain, Single(map, "orders").Cells[1]!.Label));
        Assert.Equal("base", Single(map, "billing").Cells[1]!.Plain);
    }

    [Fact]
    public void Build_LocalPlain_MatchesIgnoringCaseAndDoesNotCountAsDifference()
    {
        var map = EnvironmentMapBuilder.Build([Read("dev", Plain("orders", "Db:Host", "azure"))], Local("orders", ("db:host", new StateValue.Plain("localhost"))));

        var row = Single(map, "orders");
        Assert.Equal((MapRelation.Different, "localhost", "appsettings.json"), (row.Cells[0]!.Relation, row.Cells[0]!.Plain, row.Cells[0]!.Source));
        Assert.False(row.HasDifference);
        Assert.Equal(Project, map.Services.Single().Project);
    }

    [Fact]
    public void Build_LocalOnlyKey_CreatesNoRow_AndAbsentLocalKeyIsMissing()
    {
        var row = Single(EnvironmentMapBuilder.Build([Read("dev", Plain("orders", "A", "1"))], Local("orders", ("Logging:Level", new StateValue.Plain("x")))), "orders");

        Assert.Equal("A", row.Key);
        Assert.Equal(MapRelation.Missing, row.Cells[0]!.Relation);
        Assert.False(row.HasMissing);
    }

    [Fact]
    public void Build_LocalPlainOfAKeyThatIsAReferenceAnywhere_IsNeverShown()
    {
        var map = EnvironmentMapBuilder.Build(
            [Read("dev", Plain("orders", "Pwd", "x")), Read("prod", Ref("orders", "Pwd", "https://kv.vault.azure.net/secrets/pwd"))],
            Local("orders", ("Pwd", new StateValue.Plain("CANARY"))));

        var cell = Single(map, "orders").Cells[0]!;
        Assert.Equal((MapRelation.NotCompared, true, null), (cell.Relation, cell.IsSecret, cell.Plain));
        Assert.DoesNotContain("CANARY", System.Text.Json.JsonSerializer.Serialize(map), StringComparison.Ordinal);
    }

    [Fact]
    public void Build_LocalSecret_IsNotCompared() =>
        Assert.Equal(MapRelation.NotCompared, Single(EnvironmentMapBuilder.Build(
            [Read("dev", Plain("orders", "Pwd", "x"))], Local("orders", ("Pwd", new StateValue.Secret(null, "fp")))), "orders").Cells[0]!.Relation);

    [Fact]
    public void Build_UnreadableLocalFiles_AreUnavailable()
    {
        var locals = new Dictionary<string, LocalServiceValues> { ["orders"] = new(Project, null, Unreadable: true) };

        Assert.Equal(MapRelation.Unavailable, Single(EnvironmentMapBuilder.Build([Read("dev", Plain("orders", "A", "1"))], locals), "orders").Cells[0]!.Relation);
    }

    [Fact]
    public void Build_IgnoredKey_StaysWithoutFlags()
    {
        var locals = new Dictionary<string, LocalServiceValues> { ["orders"] = new(Project, null, ["A"]) };

        var row = Single(EnvironmentMapBuilder.Build([Read("dev", Plain("orders", "A", "1")), Read("prod")], locals), "orders");

        Assert.Equal((true, false), (row.Ignored, row.HasMissing));
    }

    [Fact]
    public void Build_ServiceFilter_IgnoresCaseAndAcceptsGlobal()
    {
        var reads = new[] { Read("dev", Plain(null, "G", "1"), Plain("orders", "A", "1"), Plain("billing", "A", "1")) };

        Assert.Equal(["global", "orders"], EnvironmentMapBuilder.Build(reads, NoLocals, ["Orders", "global"]).Services.Select(s => s.Name));
    }

    [Fact]
    public void Build_SameSecretInTheSameVault_IsMarkedOnEveryEnvironmentCellButNotOnLocal()
    {
        var row = Single(EnvironmentMapBuilder.Build(
            [
                Read("dev", Ref("orders", "Pwd", "https://kv.vault.azure.net/secrets/pwd/v1")),
                Read("stage", Ref("orders", "Pwd", "https://KV.vault.azure.net/secrets/PWD")),
                Read("prod", Ref("orders", "Pwd", "https://kv-prod.vault.azure.net/secrets/pwd")),
            ],
            Local("orders", ("Pwd", new StateValue.Secret(null, "fp")))), "orders");

        Assert.Equal([false, true, true, false], row.Cells.Select(c => c!.SameSecret));
    }

    [Fact]
    public void Build_AloneInOneEnvironmentOrPlain_IsNeverSameSecret()
    {
        var row = Single(EnvironmentMapBuilder.Build(
            [Read("dev", Ref("orders", "Pwd", "https://kv.vault.azure.net/secrets/pwd")), Read("prod", Plain("orders", "Pwd", "x"))], NoLocals), "orders");

        Assert.All(row.Cells.Skip(1), c => Assert.False(c!.SameSecret));
    }
}
