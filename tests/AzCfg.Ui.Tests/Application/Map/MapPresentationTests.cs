using System.Text.Json;
using AzCfg.Core.Health;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Map;
using AzCfg.Ui.Application.Security;

namespace AzCfg.Ui.Tests.Application.Map;

public sealed class MapPresentationTests
{
    private static readonly MapService Orders = MapFixtures.Service("orders", null);
    private static readonly MapColumn Dev = new("dev", false, false, EnvironmentAccess.Ok);
    private static readonly MapColumn Local = new("local", true, false, EnvironmentAccess.Ok);

    [Fact]
    public void Present_Plain_ShowsTheValue()
    {
        var view = MapCellPresenter.Present("Db:Host", MapFixtures.Plain("v"), Dev, Orders);
        Assert.Equal((MapCellKind.Value, "v", false, false), (view.Kind, view.Text, view.Different, view.Inherited));
    }

    [Fact]
    public void Present_Different_IsFlagged_ButNotInTheLocalColumn()
    {
        Assert.True(MapCellPresenter.Present("Db:Host", MapFixtures.Plain("v", MapRelation.Different), Dev, Orders).Different);
        Assert.False(MapCellPresenter.Present("Db:Host", MapFixtures.Plain("v", MapRelation.Different), Local, Orders).Different);
    }

    [Fact]
    public void Present_InheritedGlobalValue_IsMarkedInAServiceGroupOnly()
    {
        var cell = MapFixtures.Plain("v") with { Scope = ConfigScope.Global };
        Assert.True(MapCellPresenter.Present("Db:Host", cell, Dev, Orders).Inherited);
        Assert.False(MapCellPresenter.Present("Db:Host", cell, Dev, MapFixtures.Service("global", null)).Inherited);
    }

    [Fact]
    public void Present_Secret_ShowsTheNameAndTheTitleSaysSameReference()
    {
        var view = MapCellPresenter.Present("Db:Host", MapFixtures.Secret("orders--Db--Password"), Dev, Orders);
        Assert.Equal(MapCellKind.Secret, view.Kind);
        Assert.Equal("orders--Db--Password", view.Text);
        Assert.Contains("same reference", view.Title);
        Assert.DoesNotContain("same value", view.Title);
    }

    [Fact]
    public void Present_SecretOfTheSameVault_CarriesTheHint_WithoutBeingDifferent()
    {
        var same = MapPresentation(MapFixtures.Secret("orders--Db--Password") with { SameSecret = true });
        var other = MapPresentation(MapFixtures.Secret("orders--Db--Password"));

        Assert.True(same.SameSecret);
        Assert.False(same.Different);
        Assert.False(other.SameSecret);

        static MapCellView MapPresentation(MapCell cell) => MapCellPresenter.Present("Db:Password", cell, Dev, Orders);
    }

    [Fact]
    public void Present_LocalSecret_IsMasked()
    {
        var view = MapCellPresenter.Present("Db:Host", new MapCell(MapRelation.NotCompared) { IsSecret = true }, Local, Orders);
        Assert.Equal(MapCellKind.Secret, view.Kind);
        Assert.Equal(SecretPolicy.Mask, view.Text);
    }

    [Fact]
    public void Present_MissingUnavailableAndNull()
    {
        Assert.Equal(MapCellKind.Missing, MapCellPresenter.Present("Db:Host", MapFixtures.Missing(), Dev, Orders).Kind);
        var unavailable = MapCellPresenter.Present("Db:Host", MapFixtures.Unavailable(), new MapColumn("prod", false, true, EnvironmentAccess.Forbidden, "no access"), Orders);
        Assert.Equal((MapCellKind.Unavailable, "no access"), (unavailable.Kind, unavailable.Title));
        Assert.Equal(MapCellKind.Empty, MapCellPresenter.Present("Db:Host", null, Local, Orders).Kind);
    }

    [Fact]
    public void Detail_ListsEveryColumn_WithVaultScopeLabelAndLocalFile()
    {
        var map = MapFixtures.Sample();
        var orders = map.Services.Single(s => s.Name == "orders");
        var detail = MapDetail.Build(map, orders, orders.Rows.Single(r => r.Key == "Db:Password"));

        Assert.Equal(("Db:Password", "orders"), (detail.Key, detail.Service));
        Assert.Equal(["local", "dev", "prod"], detail.Columns.Select(c => c.Column));
        var dev = detail.Columns[1];
        Assert.Equal("orders--Db--Password", dev.View.Text);
        Assert.Equal(("kv-dev.vault.azure.net", "service", "dev"), (dev.Vault, dev.Scope, dev.Label));
        Assert.Equal("same reference", dev.Relation);
        Assert.Equal("secrets.json", detail.Columns[0].LocalFile);
        Assert.Equal("not compared (local secret)", detail.Columns[0].Relation);
        Assert.Equal(SecretPolicy.Mask, detail.Columns[0].View.Text);
    }

    [Fact]
    public void Detail_NeverSaysSameValueForASecret()
    {
        var map = MapFixtures.Sample();
        var orders = map.Services.Single(s => s.Name == "orders");
        var detail = MapDetail.Build(map, orders, orders.Rows.Single(r => r.Key == "Db:Password"));
        Assert.DoesNotContain(detail.Columns, c => c.Relation.Contains("same value", StringComparison.Ordinal));
        Assert.Equal("same value", MapWording.Relation(MapFixtures.Plain("x")));
    }

    [Fact]
    public void Unreferenced_ListsVaultsWithNamesCountsAndUnavailableReasons()
    {
        var secrets = new MapSecrets(
        [
            new MapVault(new Uri("https://kv-a.vault.azure.net"), EnvironmentAccess.Ok, null, 5, [new SecretNameInfo("zeta", true), new SecretNameInfo("alpha", false)]),
            new MapVault(new Uri("https://kv-b.vault.azure.net"), EnvironmentAccess.Forbidden, "no access", 0, []),
        ], []);

        var view = MapUnreferenced.From(secrets);

        Assert.Equal(2, view.TotalCount);
        Assert.Equal(["alpha", "zeta"], view.Vaults[0].Names.Select(n => n.Name));
        Assert.False(view.Vaults[0].Names[0].Enabled);
        Assert.Equal(5, view.Vaults[0].SecretCount);
        Assert.False(view.Vaults[1].Available);
        Assert.Equal("no access", view.Vaults[1].Reason);
        Assert.Null(view.UnreadWarning);
    }

    [Fact]
    public void Unreferenced_UnreadSources_ProduceAWarningNamingThem()
    {
        var view = MapUnreferenced.From(new MapSecrets([], ["prod", "orders-func-prod"]));
        Assert.NotNull(view.UnreadWarning);
        Assert.Contains("prod", view.UnreadWarning);
        Assert.Contains("orders-func-prod", view.UnreadWarning);
        Assert.Contains("may be referenced", view.UnreadWarning);
        Assert.DoesNotContain("unused", view.UnreadWarning, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Not referenced by App Configuration or bound apps", MapWording.Unreferenced);
    }

    [Fact]
    public void Views_NeverCarryASecretValue()
    {
        var map = MapFixtures.Sample();
        var orders = map.Services.Single(s => s.Name == "orders");
        var json = JsonSerializer.Serialize(MapDetail.Build(map, orders, orders.Rows[3]));
        Assert.DoesNotContain(MapFixtures.Sentinel, json);
    }

    [Fact]
    public void Environments_SameComparesBySequence()
    {
        var dev = new ConfigEnvironment("dev", new Uri("https://dev.azconfig.io"), null, false);
        Assert.True(MapEnvironments.Same([dev], [dev with { }]));
        Assert.False(MapEnvironments.Same([dev], [dev with { IsProtected = true }]));
        Assert.False(MapEnvironments.Same(null, [dev]));
    }
}
