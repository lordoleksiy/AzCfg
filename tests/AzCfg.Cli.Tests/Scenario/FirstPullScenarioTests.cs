using System.Text.Json;
using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>ADR 0013 amendment 2: a pull without a snapshot never removes or changes local keys silently.</summary>
public sealed class FirstPullScenarioTests
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Vault = "https://kv-orders-dev.vault.azure.net";
    private const string LocalCanary = "CANARY-local-legacy";
    private const string RemoteCanary = "CANARY-remote-secret";

    private static async Task<ScenarioHost> HostAsync()
    {
        var host = new ScenarioHost();
        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", host.Secrets.Add(Vault, "orders--Db--Password", RemoteCanary), "Development");
        host.AppConfig.Set(Store, "other:Only", "1", "Development");
        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        return host;
    }

    private static Task SeedLocalAsync(ScenarioHost host, params LocalValue[] values) =>
        host.Files.WriteAsync(new(LocalTargetKind.UserSecrets, host.CsprojPath, LocalFileFormat.NestedJson), values, CancellationToken.None);

    [Fact]
    public async Task Unmanaged_local_key_blocks_pull_json_and_leaves_files_untouched()
    {
        var host = await HostAsync();
        await SeedLocalAsync(host, new("Legacy:Key", LocalCanary), new("Api:Url", "https://mine"));
        var (writes, values) = (host.Files.Writes, host.Files.Values());

        var (exit, output) = await host.RunAsync("pull", "--json", "--service", "orders");

        var result = ScenarioJson.Parse(output);
        Assert.Equal(1, exit);
        Assert.True(result.GetProperty("blocked").GetBoolean());
        Assert.Equal("unmanagedLocalKeys", Reason(result));
        Assert.Equal(["Api:Url", "Legacy:Key"], ScenarioJson.Strings(result, "localChanges"));
        Assert.Equal(writes, host.Files.Writes);
        Assert.Equal(values, host.Files.Values());
        Assert.Null(host.Binding!.ActiveEnvironment);
        Assert.DoesNotContain(LocalCanary, output);
        Assert.DoesNotContain(RemoteCanary, output);
    }

    [Theory]
    [InlineData("--yes")]
    [InlineData("--force")]
    public async Task Yes_and_force_continue(string flag)
    {
        var host = await HostAsync();
        await SeedLocalAsync(host, new LocalValue("Legacy:Key", LocalCanary));

        var (exit, output) = await host.RunAsync("pull", "--json", "--service", "orders", flag);

        Assert.Equal(0, exit);
        Assert.False(ScenarioJson.Parse(output).GetProperty("blocked").GetBoolean());
        Assert.DoesNotContain("Legacy:Key", host.Files.Values().Keys);
        Assert.Equal("https://api", host.Files.Local("Api:Url"));
        Assert.Equal("dev", host.Binding!.ActiveEnvironment);
        Assert.DoesNotContain(RemoteCanary, output);
    }

    [Fact]
    public async Task Equal_local_values_do_not_block_even_for_a_secret()
    {
        var host = await HostAsync();
        await SeedLocalAsync(host, new("Api:Url", "https://api"), new("Db:Password", RemoteCanary));

        var (exit, output) = await host.RunAsync("pull", "--json", "--service", "orders");

        Assert.Equal(0, exit);
        Assert.False(ScenarioJson.Parse(output).GetProperty("blocked").GetBoolean());
        Assert.DoesNotContain(RemoteCanary, output);
    }

    [Fact]
    public async Task After_the_service_changes_the_next_pull_is_blocked_again()
    {
        var host = await HostAsync();
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json", "--service", "orders")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.service", "other")).Exit);
        var values = host.Files.Values();

        var (exit, output) = await host.RunAsync("pull", "--json");

        var result = ScenarioJson.Parse(output);
        Assert.Equal(1, exit);
        Assert.Equal("unmanagedLocalKeys", Reason(result));
        Assert.Contains("Api:Url", ScenarioJson.Strings(result, "localChanges"));
        Assert.Equal(values, host.Files.Values());
        Assert.DoesNotContain(RemoteCanary, output);
    }

    private static string? Reason(JsonElement result) => result.GetProperty("blockReason").ValueKind == JsonValueKind.String
        ? result.GetProperty("blockReason").GetString()
        : result.GetProperty("blockReason").ToString();
}
