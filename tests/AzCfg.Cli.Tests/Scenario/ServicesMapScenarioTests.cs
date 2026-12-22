using System.Text.Json;
using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary><c>diff --services</c> over real Core services (ADR 0023): all services of the stores, with and without a local project.</summary>
public sealed class ServicesMapScenarioTests
{
    private const string Dev = "https://dev.azconfig.io";
    private const string Prod = "https://prod.azconfig.io";
    private const string Vault = "https://kv.vault.azure.net";
    private const string Canary = "CANARY-s3cret";

    private static async Task<ScenarioHost> HostAsync()
    {
        var host = new ScenarioHost();
        await host.State.SaveProfileAsync(new([new("dev", new Uri(Dev), null, false), new("prod", new Uri(Prod), null, true)]), default);
        host.AppConfig.Set(Dev, "orders:Db:Host", "dev-db");
        host.AppConfig.Set(Prod, "orders:Db:Host", "prod-db");
        host.AppConfig.Set(Dev, "orders:Same", "1");
        host.AppConfig.Set(Prod, "orders:Same", "1");
        host.AppConfig.Set(Dev, "billing:Retry", "3");
        host.AppConfig.Set(Dev, "billing:Smtp:Password", Canary);
        host.AppConfig.SetSecretReference(Dev, "orders:Db:Password", host.Secrets.Add(Vault, "orders-db", Canary));
        host.AppConfig.SetSecretReference(Prod, "orders:Db:Password", new Uri($"{Vault}/secrets/orders-db"));
        host.Secrets.Add(Vault, "forgotten", Canary);
        return host;
    }

    private static JsonElement[] Rows(JsonElement root, string service) =>
        [.. root.GetProperty("services").EnumerateArray().Single(s => s.GetProperty("name").GetString() == service).GetProperty("rows").EnumerateArray()];

    private static string Relations(JsonElement row) =>
        string.Join(' ', row.GetProperty("cells").EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Null ? "-" : c.GetProperty("relation").GetString()));

    [Fact]
    public async Task Json_without_a_bound_project_lists_gaps_differences_and_unreferenced_secrets()
    {
        var host = await HostAsync();

        var (exit, output) = await host.RunAsync("diff", "--services", "--json");

        Assert.Equal(0, exit);
        Assert.DoesNotContain(Canary, output);
        var root = JsonDocument.Parse(output).RootElement;
        Assert.Equal(["local", "dev", "prod"], root.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        var orders = Assert.Single(Rows(root, "orders"));
        Assert.Equal("Db:Host", orders.GetProperty("key").GetString());
        Assert.Equal("- same different", Relations(orders));
        Assert.Equal("- same missing", Relations(Rows(root, "billing")[0]));
        var vault = root.GetProperty("secrets").GetProperty("vaults")[0];
        Assert.Equal("forgotten", Assert.Single(vault.GetProperty("unreferenced").EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Same_lists_every_key_of_the_named_services_only()
    {
        var host = await HostAsync();

        var (_, output) = await host.RunAsync("diff", "--services", "Orders", "--same", "--json");

        var root = JsonDocument.Parse(output).RootElement;
        Assert.Equal(["Db:Host", "Db:Password", "Same"], Rows(root, "orders").Select(r => r.GetProperty("key").GetString()));
        Assert.Equal(1, root.GetProperty("services").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("secrets").ValueKind);
    }

    [Fact]
    public async Task Text_shows_values_masks_secret_like_keys_and_names_unreferenced_secrets()
    {
        var host = await HostAsync();

        var (_, output) = await host.RunAsync("diff", "--services");

        Assert.Contains("≠ prod-db", output);
        Assert.Contains("missing", output);
        Assert.Contains("***", output);
        Assert.Contains("1 of 2 secrets not referenced by App Configuration or bound apps", output);
        Assert.Contains("2 keys without differences hidden", output);
        Assert.DoesNotContain(Canary, output);
    }

    [Fact]
    public async Task Unknown_service_is_an_error_naming_it()
    {
        var host = await HostAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("diff", "--services", "orders,nope", "--json"));

        Assert.Contains("'nope'", error.Message);
        Assert.DoesNotContain("orders", error.Message);
    }
}
