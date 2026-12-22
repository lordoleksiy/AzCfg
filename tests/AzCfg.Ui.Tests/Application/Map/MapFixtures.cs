using AzCfg.Core.Health;
using AzCfg.Core.Map;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Tests.Application.Map;

/// <summary>Builders of small environment maps: columns local, dev, prod (protected).</summary>
internal static class MapFixtures
{
    public const string Sentinel = "AZCFG-TEST-SECRET-7f3a";

    public static readonly Uri Vault = new("https://kv-dev.vault.azure.net");

    public static IReadOnlyList<MapColumn> Columns(EnvironmentAccess prod = EnvironmentAccess.Ok) =>
    [
        new("local", true, false, EnvironmentAccess.Ok),
        new("dev", false, false, EnvironmentAccess.Ok),
        new("prod", false, true, prod, prod == EnvironmentAccess.Ok ? null : "no access to prod"),
    ];

    public static MapCell Plain(string value, MapRelation relation = MapRelation.Same) => new(relation) { Plain = value, Scope = ConfigScope.Service };

    public static MapCell Secret(string name, MapRelation relation = MapRelation.Same) =>
        new(relation) { IsSecret = true, SecretName = name, Vault = Vault, Scope = ConfigScope.Service, Label = "dev" };

    public static MapCell Missing() => new(MapRelation.Missing);

    public static MapCell Unavailable() => new(MapRelation.Unavailable);

    public static MapRow Row(string key, MapCell? local, MapCell dev, MapCell prod, bool ignored = false) =>
        new(key, [local, dev, prod],
            HasMissing: !ignored && (dev.Relation == MapRelation.Missing || prod.Relation == MapRelation.Missing),
            HasDifference: !ignored && (dev.Relation == MapRelation.Different || prod.Relation == MapRelation.Different),
            ignored);

    public static MapService Service(string name, MapProject? project, params MapRow[] rows) => new(name, name == "global", project, rows);

    public static EnvironmentMap Map(params MapService[] services) => new(Columns(), services);

    /// <summary>global (1 row), orders (4 rows: same, different, missing, secret), billing (1 row).</summary>
    public static EnvironmentMap Sample() => Map(
        Service("global", null, Row("Log:Level", null, Plain("Info"), Plain("Warn", MapRelation.Different))),
        Service("orders", new MapProject("C:/src/Orders", "C:/src/Orders/Orders.csproj"),
            Row("Db:Host", Plain("localhost", MapRelation.Different), Plain("dev-db"), Plain("dev-db")),
            Row("Db:Port", Plain("1", MapRelation.Different), Plain("1"), Plain("2", MapRelation.Different)),
            Row("Feature:New", null, Plain("on"), Missing()),
            Row("Db:Password", new MapCell(MapRelation.NotCompared) { IsSecret = true, Source = "secrets.json" }, Secret("orders--Db--Password"), Secret("orders--Db--Password")),
            Row("Skip:Me", null, Plain("a"), Missing(), ignored: true)),
        Service("billing", null, Row("Url", null, Plain("u"), Plain("u"))));
}
