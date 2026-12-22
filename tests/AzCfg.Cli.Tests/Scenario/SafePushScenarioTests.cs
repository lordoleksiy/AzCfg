using System.Text.Json.Nodes;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0018 amendment 1: a Functions project (<c>local.settings.json</c> for values and secrets). A new secret-like key becomes a Key Vault
/// secret unless <c>--plain</c>; an existing secret is overwritten only with <c>--overwrite-secrets</c>; tags survive; plain values under
/// secret-like keys never print.
/// </summary>
public sealed class SafePushScenarioTests : IDisposable
{
    private const string Store = "https://orders-dev.azconfig.io";
    private const string Vault = "https://kv-orders-dev.vault.azure.net";
    private const string Canary = "CANARY-safe-push-v4lue";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-scenario-safe", Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_root, "Orders", "local.settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task New_secret_like_key_is_a_key_vault_secret_and_the_value_never_prints()
    {
        var host = await FunctionsHostAsync();
        await SetLocalAsync("Api:Password", Canary);
        List<string> outputs = [];

        var (exit, output) = await host.RunAsync("plan");
        Assert.Equal(0, exit);
        outputs.Add(output);
        ScenarioOutput.AssertLine(output, "Add secret", "Api:Password", "orders--Api--Password");

        (exit, output) = await host.RunAsync("plan", "--json");
        outputs.Add(output);
        Assert.Equal([("createSecret", "service", "Api:Password", "Development", null)], ScenarioJson.Changes(ScenarioJson.Parse(output)));

        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        outputs.Add(output);
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        var reference = Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Store, "orders:Api:Password", "Development")!.Value);
        Assert.Equal(Canary, host.Secrets.Value(reference.SecretUri));
        Assert.All(outputs, o => Assert.DoesNotContain(Canary, o, StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, host.State.SnapshotJson(host.Repo, "dev"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plain_flag_keeps_the_key_a_plain_value_and_plan_json_masks_it()
    {
        var host = await FunctionsHostAsync();
        await SetLocalAsync("Api:Password", Canary);

        var (exit, output) = await host.RunAsync("plan", "--plain", "Api:Password", "--json");
        Assert.Equal(0, exit);
        Assert.DoesNotContain(Canary, output, StringComparison.Ordinal);
        var change = ScenarioJson.Parse(output).GetProperty("changes")[0];
        Assert.Equal("add", change.GetProperty("kind").GetString());
        Assert.Equal("***", change.GetProperty("after").GetProperty("value").GetString());

        (exit, output) = await host.RunAsync("push", "--plain", "Api:Password", "--yes", "--json");
        Assert.Equal(0, exit);
        Assert.DoesNotContain(Canary, output, StringComparison.Ordinal);
        Assert.Equal(Canary, host.AppConfig.Get(Store, "orders:Api:Password", "Development")!.Text);
    }

    [Fact]
    public async Task Existing_vault_secret_is_overwritten_only_with_the_flag()
    {
        var host = await FunctionsHostAsync();
        var existing = host.Secrets.Add(Vault, "orders--Api--Password", "old-value");
        await SetLocalAsync("Api:Password", Canary);
        List<string> outputs = [];

        var (exit, output) = await host.RunAsync("plan", "--json");
        outputs.Add(output);
        Assert.Contains(("secretExists", "Api:Password"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));

        (exit, output) = await host.RunAsync("push", "--yes");
        outputs.Add(output);
        Assert.Equal(1, exit);
        Assert.Contains("--overwrite-secrets", output, StringComparison.Ordinal);
        Assert.Equal("old-value", host.Secrets.Value(existing));
        Assert.Null(host.AppConfig.Get(Store, "orders:Api:Password", "Development"));

        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        outputs.Add(output);
        Assert.Equal(1, exit);
        Assert.Contains(("secretExists", "Api:Password"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));
        Assert.Equal("old-value", host.Secrets.Value(existing));

        (exit, output) = await host.RunAsync("push", "--yes", "--overwrite-secrets", "--json");
        outputs.Add(output);
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Store, "orders:Api:Password", "Development")!.Value);
        Assert.Equal(Canary, host.Secrets.Value(new Uri($"{Vault}/secrets/orders--Api--Password")));
        Assert.All(outputs, o => Assert.DoesNotContain(Canary, o, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Updating_the_secret_a_key_already_references_is_not_warned()
    {
        var host = await FunctionsHostAsync();
        await SetLocalAsync("Db:Password", Canary);

        var (exit, output) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        Assert.DoesNotContain(ScenarioJson.Warnings(ScenarioJson.Parse(output)), w => w.Kind == "secretExists");

        (exit, output) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 1);
        Assert.Equal(Canary, host.Secrets.Value(new Uri($"{Vault}/secrets/orders--Db--Password")));
    }

    [Fact]
    public async Task Failing_existence_check_still_plans_and_needs_the_flag()
    {
        var host = await FunctionsHostAsync();
        host.SecretStoreOverride = new ThrowingExistsStore(host.Secrets);
        await SetLocalAsync("Api:Password", Canary);

        var (exit, output) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        Assert.Contains(("secretExists", "Api:Password"), ScenarioJson.Warnings(ScenarioJson.Parse(output)));
        Assert.Equal("createSecret", ScenarioJson.Parse(output).GetProperty("changes")[0].GetProperty("kind").GetString());

        (exit, _) = await host.RunAsync("push", "--yes");
        Assert.Equal(1, exit);
        Assert.Null(host.AppConfig.Get(Store, "orders:Api:Password", "Development"));
    }

    [Fact]
    public async Task Tags_and_content_type_survive_an_update_and_a_key_that_becomes_a_reference()
    {
        var host = await FunctionsHostAsync(configure: h =>
        {
            h.AppConfig.Set(Store, "orders:Api:Timeout", "30", "Development", "text/plain", new Dictionary<string, string> { ["owner"] = "team-a" });
            h.AppConfig.Set(Store, "orders:Api:Token", "old", "Development", "text/plain", new Dictionary<string, string> { ["owner"] = "team-b" });
        });
        await SetLocalAsync("Api:Timeout", "60");
        await SetLocalAsync("Api:Token", Canary);

        var (exit, output) = await host.RunAsync("push", "--yes", "--json");
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 2);

        var timeout = host.AppConfig.Get(Store, "orders:Api:Timeout", "Development")!;
        Assert.Equal(("60", "text/plain", "team-a"), (timeout.Text, timeout.ContentType, timeout.Tags!["owner"]));
        var token = host.AppConfig.Get(Store, "orders:Api:Token", "Development")!;
        Assert.Equal(Canary, token.Text);
        Assert.Equal(("text/plain", "team-b"), (token.ContentType, token.Tags!["owner"]));
        Assert.DoesNotContain(Canary, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plain_values_of_secret_like_keys_are_masked_in_every_plan_side()
    {
        var host = await FunctionsHostAsync(configure: h => h.AppConfig.Set(Store, "orders:Api:Token", "remote-CANARY", "Development"));
        await SetLocalAsync("Api:Token", Canary);

        var (exit, output) = await host.RunAsync("plan", "--json");
        Assert.Equal(0, exit);
        Assert.DoesNotContain(Canary, output, StringComparison.Ordinal);
        Assert.DoesNotContain("remote-CANARY", output, StringComparison.Ordinal);
        var change = ScenarioJson.Parse(output).GetProperty("changes")[0];
        Assert.Equal("***", change.GetProperty("before").GetProperty("value").GetString());
        Assert.Equal("***", change.GetProperty("after").GetProperty("value").GetString());
    }

    private async Task SetLocalAsync(string key, string value)
    {
        var json = JsonNode.Parse(await File.ReadAllTextAsync(File_), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!.AsObject();
        json["Values"]![key] = value;
        await File.WriteAllTextAsync(File_, json.ToJsonString());
    }

    /// <summary>A Functions project, bound and pulled; <c>Db:Password</c> already references a vault secret, so the vault is known.</summary>
    private async Task<ScenarioHost> FunctionsHostAsync(Action<ScenarioHost>? configure = null)
    {
        var host = new ScenarioHost(null, _root);
        host.Detector = new(new ProjectInfo(host.Repo, host.CsprojPath, "Orders", true, null));
        host.ExtraTargets.Add(new LocalSettingsTarget());
        Directory.CreateDirectory(Path.GetDirectoryName(host.CsprojPath)!);
        await File.WriteAllTextAsync(Path.Combine(_root, ".gitignore"), "local.settings.json\n");
        using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["init", "-q", _root]) { RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            git.WaitForExit();
        }

        host.Discovery.AddStore("appcs-orders-dev", Store);
        host.AppConfig.Set(Store, "orders:Api:Url", "https://api", "Development");
        host.AppConfig.SetSecretReference(Store, "orders:Db:Password", host.Secrets.Add(Vault, "orders--Db--Password", "old"), "Development");
        configure?.Invoke(host);

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.values", "local-settings")).Exit);
        Assert.Equal(0, (await host.RunAsync("config", "set", "project.secrets", "local-settings")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--force", "--json")).Exit);
        return host;
    }

    private sealed class ThrowingExistsStore(ISecretStore inner) : ISecretStore
    {
        public Task<string> GetAsync(Uri secretUri, CancellationToken ct) => inner.GetAsync(secretUri, ct);

        public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) => inner.SetAsync(vaultUri, name, value, ct);

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => throw new UnauthorizedAccessException("no access");

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct) => inner.ListNamesAsync(vaultUri, ct);
    }
}
