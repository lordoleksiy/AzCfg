using AzCfg.Core.Abstractions;
using AzCfg.Core.Health;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Ui.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Demo;

[Collection("Demo")]
public sealed class DemoMapTests
{
    private static async Task<EnvironmentMap> BuildAsync(DemoApp demo, EnvironmentMapOptions? options = null)
    {
        var profile = (await demo.World.State.LoadProfileAsync(CancellationToken.None))!;
        var environments = demo.Services.GetRequiredService<IEnvironmentResolver>().Resolve(profile);
        return await demo.Services.GetRequiredService<IEnvironmentMapService>()
            .GetAsync(environments, options ?? new EnvironmentMapOptions(Secrets: true), CancellationToken.None);
    }

    private static MapRow Row(EnvironmentMap map, string service, string key) =>
        map.Services.Single(s => s.Name == service).Rows.Single(r => r.Key == key);

    // Columns: local, dev, stage, prod.
    private const int Dev = 1, Stage = 2, Prod = 3;

    [Fact]
    public async Task Services_without_a_project_are_on_the_map_with_all_environments_readable()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var map = await BuildAsync(demo);

        Assert.Equal(["local", "dev", "stage", "prod"], map.Columns.Select(c => c.Name));
        Assert.All(map.Columns, c => Assert.Equal(EnvironmentAccess.Ok, c.Access));
        foreach (var name in new[] { "billing", "notifications", "identity" })
        {
            Assert.Null(map.Services.Single(s => s.Name == name).Project);
        }

        Assert.NotNull(map.Services.Single(s => s.Name == "orders").Project);
    }

    [Fact]
    public async Task Missing_keys_and_different_values_are_present()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var map = await BuildAsync(demo);

        var capture = Row(map, "notifications", "Debug:CaptureOutbox");
        Assert.True(capture.HasMissing);
        Assert.Equal([MapRelation.Missing, MapRelation.Missing], [capture.Cells[Stage]!.Relation, capture.Cells[Prod]!.Relation]);

        var google = Row(map, "identity", "Providers:Google:Enabled");
        Assert.Equal(MapRelation.Missing, google.Cells[Dev]!.Relation);

        var provider = Row(map, "notifications", "Email:Provider");
        Assert.True(provider.HasDifference);
        Assert.Equal(MapRelation.Different, provider.Cells[Stage]!.Relation);
        Assert.True(Row(map, "billing", "Worker:Interval").HasDifference);
        Assert.False(Row(map, "identity", "Tokens:LifetimeMinutes").HasDifference);
    }

    [Fact]
    public async Task Key_Vault_references_are_same_everywhere_different_in_one_and_plain_against_reference()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var map = await BuildAsync(demo);

        var same = Row(map, "notifications", "Sms:AuthToken");
        Assert.All(new[] { Dev, Stage, Prod }, i => Assert.True(same.Cells[i]!.IsSecret));
        Assert.All(new[] { Stage, Prod }, i => Assert.Equal(MapRelation.Same, same.Cells[i]!.Relation));
        Assert.Equal("notifications--Sms--AuthToken", same.Cells[Prod]!.SecretName);
        Assert.NotEqual(same.Cells[Dev]!.Vault, same.Cells[Prod]!.Vault);

        var differs = Row(map, "notifications", "Email:ApiKey");
        Assert.NotEqual(differs.Cells[Dev]!.SecretName, differs.Cells[Stage]!.SecretName);
        Assert.Equal(MapRelation.Different, differs.Cells[Stage]!.Relation);
        Assert.Equal(differs.Cells[Stage]!.SecretName, differs.Cells[Prod]!.SecretName);

        var mixed = Row(map, "identity", "Admin:Password");
        Assert.False(mixed.Cells[Dev]!.IsSecret);
        Assert.True(mixed.Cells[Stage]!.IsSecret);
        Assert.Equal(MapRelation.Different, mixed.Cells[Stage]!.Relation);
    }

    [Fact]
    public async Task A_global_key_overridden_by_a_service_in_one_environment_is_inherited_elsewhere()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var map = await BuildAsync(demo);

        var row = Row(map, "notifications", "Logging:LogLevel:Default");
        Assert.Equal(ConfigScope.Service, row.Cells[Dev]!.Scope);
        Assert.Equal("Trace", row.Cells[Dev]!.Plain);
        Assert.Equal(ConfigScope.Global, row.Cells[Stage]!.Scope);
        Assert.Equal("Information", row.Cells[Stage]!.Plain);
        Assert.Equal(MapRelation.Different, row.Cells[Stage]!.Relation);
        // a global key a service does not override is only in the global group
        Assert.DoesNotContain(map.Services.Single(s => s.Name == "billing").Rows, r => r.Key.StartsWith("Logging", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unreferenced_secrets_are_listed_per_vault_with_one_disabled_and_referenced_ones_are_not()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var secrets = (await BuildAsync(demo)).Secrets!;

        var counts = secrets.Vaults.ToDictionary(v => v.Vault.Host, v => v.Unreferenced.Count);
        Assert.Equal(3, counts["kv-shop-dev.vault.azure.net"]);
        Assert.Equal(2, counts["kv-shop-stage.vault.azure.net"]);
        Assert.Equal(4, counts["kv-shop-prod.vault.azure.net"]);
        var all = secrets.Vaults.SelectMany(v => v.Unreferenced).ToList();
        Assert.Equal(1, all.Count(s => !s.Enabled));
        Assert.DoesNotContain(all, s => s.Name is "notifications--Sms--AuthToken" or "identity--Signing--Key" or "orders--Payments--Stripe--ApiKey");
    }

    [Fact]
    public async Task The_serialized_map_holds_no_secret_value()
    {
        await using var demo = await DemoApp.StartAsync("--demo");
        var map = await BuildAsync(demo);
        var json = System.Text.Json.JsonSerializer.Serialize(map);

        var values = new List<string>();
        foreach (var env in new[] { "dev", "stage", "prod" })
        {
            var vault = DemoAzure.VaultUri(env).ToString();
            foreach (var info in await demo.World.Secrets.ListNamesAsync(new Uri(vault), CancellationToken.None))
            {
                values.Add(demo.World.Secrets.Value(new Uri($"{vault.TrimEnd('/')}/secrets/{info.Name}"))!);
            }
        }

        Assert.True(values.Count > 20);
        Assert.All(values, v => Assert.DoesNotContain(v, json));
    }
}
