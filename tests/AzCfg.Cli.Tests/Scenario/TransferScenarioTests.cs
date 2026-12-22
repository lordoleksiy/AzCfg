using System.Text.Json;
using System.Text.Json.Nodes;
using AzCfg.Core.Model;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0018 amendment 2 (B5): <c>promote dev stage --changed --with-global</c> transfers missing, changed and global keys over the target's own
/// export. A secret value is never copied between vaults: the person types one (new secret, or a new version of an existing one) or removes
/// <c>"value"</c> to link to the secret of that name in the stage vault. A key removed in the editor is never deleted.
/// </summary>
public sealed class TransferScenarioTests : IDisposable
{
    private const string Dev = "https://orders-dev.azconfig.io";
    private const string Stage = "https://orders-stage.azconfig.io";
    private const string DevVault = "https://kv-orders-dev.vault.azure.net";
    private const string StageVault = "https://kv-orders-stage.vault.azure.net";
    private const string DevSecret = "dev-vault-CANARY";
    private const string Typed = "typed-CANARY-1";
    private const string TypedVersion = "typed-CANARY-2";

    private readonly string _file = Path.Combine(Path.GetTempPath(), "azcfg-transfer-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        if (File.Exists(_file))
        {
            File.Delete(_file);
        }
    }

    [Fact]
    public async Task Dev_to_stage_moves_missing_changed_and_global_keys_with_every_secret_action()
    {
        var host = await HostAsync();
        List<string> outputs = [];

        // Export: only what differs. Secrets are compared by name, so Db:Password (same name in both vaults) is left out.
        var (exit, export) = await host.RunAsync("promote", "dev", "stage", "--changed", "--with-global", "--json");
        outputs.Add(export);
        Assert.Equal(0, exit);
        var edit = JsonNode.Parse(export)!.AsObject();
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {
              "Api": { "Url": "https://dev-api" },
              "Bus": { "Key": { "@kv": "orders--Bus--Key", "value": null } },
              "Cache": { "Key": { "@kv": "orders--Cache--Key", "value": null } },
              "Feature": { "Flag": "on" },
              "Smtp": { "Password": { "@kv": "orders--Smtp--Password", "value": null } },
              "@global": { "Feature": { "Rollout": "10" }, "Logging": { "Level": "Debug" } }
            }
            """), edit), export);

        // Edit: type a value for a new secret, type one for a secret that exists (a new version), remove "value" to link.
        edit["Bus"]!["Key"]!["value"] = Typed;
        edit["Smtp"]!["Password"]!["value"] = TypedVersion;
        edit["Cache"]!["Key"]!.AsObject().Remove("value");
        await File.WriteAllTextAsync(_file, edit.ToJsonString());

        // Without --overwrite-secrets the plan is refused and shows every action.
        (exit, var refused) = await host.RunAsync("promote", "dev", "stage", "--changed", "--with-global", "--in", _file, "--yes", "--json");
        outputs.Add(refused);
        Assert.Equal(1, exit);
        var plan = ScenarioJson.Parse(refused);
        var actions = plan.GetProperty("changes").EnumerateArray()
            .Where(c => c.TryGetProperty("secretAction", out _))
            .ToDictionary(
                c => (c.TryGetProperty("after", out var a) && a.ValueKind == JsonValueKind.Object ? a : c.GetProperty("before")).GetProperty("key").GetString()!,
                c => (c.GetProperty("secretAction").GetString(), c.GetProperty("vault").GetString(), c.GetProperty("secretName").GetString()));
        Assert.Equal(
            new Dictionary<string, (string?, string?, string?)>
            {
                ["Bus:Key"] = ("newSecret", "kv-orders-stage.vault.azure.net", "orders--Bus--Key"),
                ["Smtp:Password"] = ("newVersion", "kv-orders-stage.vault.azure.net", "orders--Smtp--Password"),
                ["Cache:Key"] = ("linkExisting", "kv-orders-stage.vault.azure.net", "orders--Cache--Key"),
            },
            actions);
        Assert.Contains(("secretExists", "Smtp:Password"), ScenarioJson.Warnings(plan));
        Assert.True(plan.GetProperty("touchesGlobal").GetBoolean());
        Assert.Equal(0, host.AppConfig.Writes);

        // The human plan names the action and vault/secret.
        (exit, var human) = await host.RunAsync("promote", "dev", "stage", "--changed", "--with-global", "--in", _file, "--yes");
        outputs.Add(human);
        Assert.Equal(1, exit);
        ScenarioOutput.AssertLine(human, "Add secret", "Bus:Key", "New secret", "kv-orders-stage.vault.azure.net/orders--Bus--Key");
        ScenarioOutput.AssertLine(human, "Smtp:Password", "New version", "kv-orders-stage.vault.azure.net/orders--Smtp--Password");
        ScenarioOutput.AssertLine(human, "Cache:Key", "Link to existing secret", "kv-orders-stage.vault.azure.net/orders--Cache--Key");

        // With the flag everything is applied (--yes also confirms the global keys).
        (exit, var applied) = await host.RunAsync("promote", "dev", "stage", "--changed", "--with-global", "--in", _file, "--yes", "--overwrite-secrets", "--json");
        outputs.Add(applied);
        Assert.True(exit == 0, applied);
        ScenarioJson.AssertApplied(applied, 7);

        Assert.Equal("https://dev-api", host.AppConfig.Get(Stage, "orders:Api:Url", "Development")!.Text);
        Assert.Equal("on", host.AppConfig.Get(Stage, "orders:Feature:Flag", "Development")!.Text);
        Assert.Equal("10", host.AppConfig.Get(Stage, "global:Feature:Rollout", "Development")!.Text);
        Assert.Equal("Debug", host.AppConfig.Get(Stage, "global:Logging:Level", "Development")!.Text);
        Assert.Equal("stage-secret-value", host.Secrets.Value(Reference(host, "orders:Db:Password")));
        Assert.Equal(Typed, host.Secrets.Value(Reference(host, "orders:Bus:Key")));
        Assert.Equal(TypedVersion, host.Secrets.Value(Reference(host, "orders:Smtp:Password")));
        Assert.StartsWith(StageVault + "/secrets/orders--Smtp--Password", Reference(host, "orders:Smtp:Password").AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(new Uri(StageVault + "/secrets/orders--Cache--Key"), Reference(host, "orders:Cache:Key"));
        Assert.Equal("stage-cache-value", host.Secrets.Value(Reference(host, "orders:Cache:Key")));

        // Nothing leaves dev and no secret value is copied between vaults or printed.
        Assert.Equal("https://dev-api", host.AppConfig.Get(Dev, "orders:Api:Url", "Development")!.Text);
        Assert.Equal(DevSecret, host.Secrets.Value(new Uri(DevVault + "/secrets/orders--Bus--Key")));
        Assert.All(outputs, o => Assert.DoesNotContain(DevSecret, o, StringComparison.Ordinal));
        Assert.All(outputs, o => Assert.DoesNotContain(Typed, o, StringComparison.Ordinal));
        Assert.All(outputs, o => Assert.DoesNotContain(TypedVersion, o, StringComparison.Ordinal));
        Assert.DoesNotContain(DevSecret, host.State.SnapshotJson(host.Repo, "stage") ?? "", StringComparison.Ordinal);

        // Applied: the stage export now only differs by what the transfer left alone.
        (exit, export) = await host.RunAsync("promote", "dev", "stage", "--changed", "--with-global", "--json");
        Assert.Equal(0, exit);
        Assert.DoesNotContain("Url", export, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_changed_key_removed_in_the_editor_is_left_alone()
    {
        var host = await HostAsync();
        await File.WriteAllTextAsync(_file, """{"Feature":{"Flag":"on"}}""");

        var (exit, output) = await host.RunAsync("promote", "dev", "stage", "--changed", "--in", _file, "--yes", "--json");

        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal("https://stage-api", host.AppConfig.Get(Stage, "orders:Api:Url", "Development")!.Text);
        Assert.Equal("on", host.AppConfig.Get(Stage, "orders:Feature:Flag", "Development")!.Text);
    }

    [Fact]
    public async Task A_global_key_that_the_source_service_overrides_is_transferred_as_the_service_key()
    {
        var host = await HostAsync();
        host.AppConfig.Set(Dev, "global:Limits:Max", "10", "Development");
        host.AppConfig.Set(Dev, "orders:Limits:Max", "20", "Development");

        var (exit, export) = await host.RunAsync("promote", "dev", "stage", "--with-global", "--key", "Limits:*", "--key", "global:Limits:*", "--json");
        Assert.Equal(0, exit);
        await File.WriteAllTextAsync(_file, export);
        (exit, var output) = await host.RunAsync("promote", "dev", "stage", "--with-global", "--in", _file, "--yes", "--json");

        Assert.True(exit == 0, output);
        Assert.Equal("20", host.AppConfig.Get(Stage, "orders:Limits:Max", "Development")!.Text);
        Assert.Null(host.AppConfig.Get(Stage, "global:Limits:Max", "Development"));
    }

    [Fact]
    public async Task Without_the_new_flags_promote_still_only_adds_missing_service_keys()
    {
        var host = await HostAsync();

        var (exit, export) = await host.RunAsync("promote", "dev", "stage", "--json");

        Assert.Equal(0, exit);
        var keys = JsonNode.Parse(export)!.AsObject().Select(p => p.Key).Order().ToList();
        Assert.Equal(["Bus", "Cache", "Feature"], keys);
    }

    [Fact]
    public async Task The_new_flags_are_refused_with_global_delete_and_a_remote()
    {
        var host = await HostAsync();

        var global = await Assert.ThrowsAnyAsync<Exception>(() => host.RunAsync("promote", "dev", "stage", "--with-global", "--global", "--json"));
        var remote = await Assert.ThrowsAnyAsync<Exception>(() => host.RunAsync("promote", "dev@app1", "stage", "--changed", "--json"));
        var delete = await Assert.ThrowsAnyAsync<Exception>(() => host.RunAsync("promote", "dev", "stage", "--changed", "--delete", "--json"));

        Assert.Contains("--global", global.Message, StringComparison.Ordinal);
        Assert.Contains("ENV@REMOTE", remote.Message, StringComparison.Ordinal);
        Assert.Contains("--delete", delete.Message, StringComparison.Ordinal);
    }

    private static Uri Reference(ScenarioHost host, string key) =>
        ((ConfigValue.KeyVaultRef)host.AppConfig.Settings(Stage).Single(s => s.Key == key).Value).SecretUri;

    /// <summary>Two stores, one vault each. Dev holds everything the transfer takes; stage holds what it must not touch.</summary>
    private static async Task<ScenarioHost> HostAsync()
    {
        var host = new ScenarioHost();
        host.Discovery.AddStore("appcs-orders-dev", Dev);
        host.Discovery.AddStore("appcs-orders-stage", Stage);

        host.AppConfig.Set(Dev, "orders:Api:Url", "https://dev-api", "Development");
        host.AppConfig.Set(Dev, "orders:Same:Key", "same", "Development");
        host.AppConfig.Set(Dev, "orders:Feature:Flag", "on", "Development");
        host.AppConfig.SetSecretReference(Dev, "orders:Db:Password", host.Secrets.Add(DevVault, "orders--Db--Password", DevSecret), "Development");
        host.AppConfig.SetSecretReference(Dev, "orders:Smtp:Password", host.Secrets.Add(DevVault, "orders--Smtp--Password", DevSecret), "Development");
        host.AppConfig.SetSecretReference(Dev, "orders:Bus:Key", host.Secrets.Add(DevVault, "orders--Bus--Key", DevSecret), "Development");
        host.AppConfig.SetSecretReference(Dev, "orders:Cache:Key", host.Secrets.Add(DevVault, "orders--Cache--Key", DevSecret), "Development");
        host.AppConfig.Set(Dev, "global:Feature:Rollout", "10", "Development");
        host.AppConfig.Set(Dev, "global:Logging:Level", "Debug", "Development");

        host.AppConfig.Set(Stage, "orders:Api:Url", "https://stage-api", "Development");
        host.AppConfig.Set(Stage, "orders:Same:Key", "same", "Development");
        host.AppConfig.SetSecretReference(Stage, "orders:Db:Password", host.Secrets.Add(StageVault, "orders--Db--Password", "stage-secret-value"), "Development");
        host.AppConfig.SetSecretReference(Stage, "orders:Smtp:Password", host.Secrets.Add(StageVault, "orders--Smtp--Old", "stage-old"), "Development");
        host.Secrets.Add(StageVault, "orders--Smtp--Password", "stage-existing");
        host.Secrets.Add(StageVault, "orders--Cache--Key", "stage-cache-value");
        host.AppConfig.Set(Stage, "global:Feature:Rollout", "5", "Development");

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        return host;
    }
}
