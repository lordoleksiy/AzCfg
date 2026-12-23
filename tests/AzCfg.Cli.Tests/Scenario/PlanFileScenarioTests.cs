using System.Text.Json;
using System.Text.Json.Nodes;
using AzCfg.Cli.Tests.Plans;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;

namespace AzCfg.Cli.Tests.Scenario;

/// <summary>
/// ADR 0024 end to end over the real <c>PlanFileService</c> and in-memory Azure: make a plan, check it, complete it at the prompts, apply it,
/// and the ways a plan file can go wrong (stale, tampered, protected environment). Every secret value (typed, or held by the source
/// environment) is a canary that must never reach the file, an output or the user state.
/// </summary>
[Collection("stderr")]
public sealed class PlanFileScenarioTests : IDisposable
{
    private const string Dev = "https://orders-dev.azconfig.io";
    private const string Stage = "https://orders-stage.azconfig.io";
    private const string Prod = "https://orders-prod.azconfig.io";
    private const string DevVault = "https://kv-orders-dev.vault.azure.net";
    private const string StageVault = "https://kv-orders-stage.vault.azure.net";
    private const string ProdVault = "https://kv-orders-prod.vault.azure.net";
    private const string DevSecret = "dev-vault-CANARY";
    private const string TypedBus = "typed-CANARY-bus";
    private const string TypedDb = "typed-CANARY-db";

    private static readonly string[] ReadyKeys = ["Api:Url", "Feature:Flag", "Retry:Count"];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "azcfg-planscenario-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _outputs = [];

    public PlanFileScenarioTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string PathOf(string name) => Path.Combine(_dir, name);

    private static async Task<ScenarioHost> HostAsync()
    {
        var host = new ScenarioHost { CaptureError = true };
        host.Discovery.AddStore("appcs-orders-dev", Dev);
        host.Discovery.AddStore("appcs-orders-stage", Stage);
        host.Discovery.AddStore("appcs-orders-prod", Prod);

        host.AppConfig.Set(Dev, "orders:Api:Url", "https://dev-api", "Development");
        host.AppConfig.Set(Dev, "orders:Feature:Flag", "on", "Development");
        host.AppConfig.Set(Dev, "orders:Retry:Count", "3", "Development");
        host.AppConfig.SetSecretReference(Dev, "orders:Db:Password", host.Secrets.Add(DevVault, "orders--Db--Password", DevSecret), "Development");
        host.AppConfig.SetSecretReference(Dev, "orders:Bus:Key", host.Secrets.Add(DevVault, "orders--Bus--Key", DevSecret), "Development");

        // Stage and prod each already reference a secret of their vault (that is how azcfg knows the vault) and hold a Key Vault reference
        // under a key whose name does not look like a secret.
        foreach (var (store, vault) in new[] { (Stage, StageVault), (Prod, ProdVault) })
        {
            host.AppConfig.SetSecretReference(store, "orders:Existing:Secret", host.Secrets.Add(vault, "orders--Existing--Secret", "existing-value"), "Development");
            host.AppConfig.SetSecretReference(store, "orders:Conn:Main", host.Secrets.Add(vault, "orders--Conn--Main", "conn-value"), "Development");
        }

        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        return host;
    }

    private async Task<(int Exit, string Output)> RunAsync(ScenarioHost host, params string[] args)
    {
        var result = await host.RunAsync(args);
        _outputs.Add(result.Output);
        return result;
    }

    private static Dictionary<string, (string? Status, string? Reason)> Rows(string json) =>
        ScenarioJson.Parse(json).GetProperty("rows").EnumerateArray().ToDictionary(
            r => r.GetProperty("key").GetString()!,
            r => (r.GetProperty("status").GetString(), r.TryGetProperty("reason", out var reason) ? reason.GetString() : null));

    private async Task<string> MakeTransferAsync(ScenarioHost host, string target = "stage", params string[] more)
    {
        var path = PathOf($"{target}-{Guid.NewGuid():N}.json");
        var (exit, output) = await RunAsync(host, ["promote", "dev", target, "--plan", path, .. more]);
        Assert.Equal(0, exit);
        Assert.Contains(path, output);
        return path;
    }

    private static async Task MutateAsync(string path, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        change(node);
        await File.WriteAllTextAsync(path, node.ToJsonString());
    }

    private static JsonObject RowOf(JsonObject file, string key) =>
        file["changes"]!.AsArray().Select(r => r!.AsObject()).Single(r => r["key"]!.GetValue<string>() == key);

    private void AssertNoCanary(ScenarioHost host, params string[] files)
    {
        var everything = string.Join('\n', _outputs.Concat(files.Select(File.ReadAllText)).Append(host.LastError).Append(host.State.SnapshotJson(host.Repo, "dev") ?? string.Empty).Append(host.State.SnapshotJson(host.Repo, "stage") ?? string.Empty));
        foreach (var canary in new[] { DevSecret, TypedBus, TypedDb })
        {
            Assert.DoesNotContain(canary, everything);
        }
    }

    [Fact]
    public async Task The_whole_workflow_in_the_cli_alone_with_two_unknown_secrets_and_three_ready_keys()
    {
        var host = await HostAsync();
        var path = await MakeTransferAsync(host);

        // Check: all five rows are listed, nothing is written.
        var writes = host.AppConfig.Writes;
        var (exit, output) = await RunAsync(host, "plan", "--in", path, "--json");
        Assert.Equal(1, exit);
        var rows = Rows(output);
        Assert.Equal(5, rows.Count);
        Assert.All(ReadyKeys, k => Assert.Equal("ready", rows[k].Status));
        Assert.Equal("requiresInput", rows["Db:Password"].Status);
        Assert.Equal("requiresInput", rows["Bus:Key"].Status);
        Assert.Equal(writes, host.AppConfig.Writes);
        (exit, output) = await RunAsync(host, "plan", "--in", path);
        Assert.Equal(1, exit);
        ScenarioOutput.AssertLine(output, "Db:Password", "kv-orders-stage.vault.azure.net", "orders--Db--Password");

        // --yes and --json never ask: the two keys that need a value refuse the push, nothing is written.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, "push", "--in", path, "--yes"));
        Assert.Contains("Db:Password", ex.Message);
        Assert.Contains("Bus:Key", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, "push", "--in", path, "--yes", "--json"));
        Assert.Equal(writes, host.AppConfig.Writes);
        Assert.Null(host.AppConfig.Get(Stage, "orders:Api:Url", "Development"));

        // --key applies the ready ones.
        (exit, output) = await RunAsync(host, ["push", "--in", path, "--yes", "--json", .. ReadyKeys.SelectMany(k => new[] { "--key", k })]);
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 3);
        Assert.Equal("https://dev-api", host.AppConfig.Get(Stage, "orders:Api:Url", "Development")!.Text);
        Assert.Null(host.AppConfig.Get(Stage, "orders:Db:Password", "Development"));

        // An interactive push asks for the rest, hidden, and says what the value becomes.
        host.Typed = $"{TypedBus}\n{TypedDb}\ny\n";
        (exit, output) = await RunAsync(host, "push", "--in", path);
        host.Typed = null;
        Assert.Equal(0, exit);
        Assert.Contains("Key Vault secret", output);
        Assert.Contains("orders--Bus--Key", output);
        Assert.Contains("kv-orders-stage.vault.azure.net", output);
        Assert.Contains("Applied 2 change(s).", output);
        var bus = Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Stage, "orders:Bus:Key", "Development")!.Value);
        var db = Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Stage, "orders:Db:Password", "Development")!.Value);
        Assert.Equal((TypedBus, TypedDb), (host.Secrets.Value(bus.SecretUri), host.Secrets.Value(db.SecretUri)));
        Assert.Contains("kv-orders-stage.vault.azure.net", bus.SecretUri.Host);

        // Applying again changes nothing: plain rows need no change, a secret row never writes a second version (secretUpdated).
        var after = host.AppConfig.Writes;
        (exit, output) = await RunAsync(host, "push", "--in", path, "--yes", "--json");
        Assert.Equal(1, exit);
        var again = Rows(output);
        Assert.All(ReadyKeys, k => Assert.Equal("noChange", again[k].Status));
        Assert.Equal(("blocked", "secretUpdated"), again["Db:Password"]);
        Assert.Equal(("blocked", "secretUpdated"), again["Bus:Key"]);
        (exit, output) = await RunAsync(host, ["push", "--in", path, "--yes", "--json", .. ReadyKeys.SelectMany(k => new[] { "--key", k })]);
        Assert.Equal(0, exit);
        ScenarioJson.AssertApplied(output, 0);
        Assert.Equal(after, host.AppConfig.Writes);
        Assert.Equal(TypedBus, host.Secrets.Value(bus.SecretUri));

        AssertNoCanary(host, path);
    }

    [Fact]
    public async Task A_reference_row_needs_no_value_and_a_plain_key_that_looks_like_a_secret_can_be_kept_plain()
    {
        var host = await HostAsync();
        host.Secrets.Add(StageVault, "orders--Db--Password", "stage-db-value");
        var path = PathOf("edit.json");

        var (exit, _) = await RunAsync(host, "edit", "--env", "stage", "--plan", path, "--set", "Feature:New=on", "--secret", "Db:Password=orders--Db--Password", "--set", "Auth:TokenLifetime");
        Assert.Equal(0, exit);

        var rows = Rows((await RunAsync(host, "plan", "--in", path, "--json")).Output);
        Assert.Equal(["Auth:TokenLifetime", "Db:Password", "Feature:New"], rows.Keys.Order());
        Assert.Equal("ready", rows["Db:Password"].Status);
        Assert.Equal("requiresInput", rows["Auth:TokenLifetime"].Status);

        host.Typed = "45\ny\n";
        (exit, var output) = await RunAsync(host, "push", "--in", path, "--plain", "Auth:TokenLifetime");
        host.Typed = null;
        Assert.Equal(0, exit);
        Assert.Contains("plain setting", output);
        Assert.Equal("45", host.AppConfig.Get(Stage, "orders:Auth:TokenLifetime", "Development")!.Text);
        Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Stage, "orders:Db:Password", "Development")!.Value);
        Assert.Equal("on", host.AppConfig.Get(Stage, "orders:Feature:New", "Development")!.Text);
    }

    [Fact]
    public async Task A_stale_plan_is_refused_with_nothing_written()
    {
        var host = await HostAsync();
        var path = await MakeTransferAsync(host);

        // Someone changed stage after the plan was made: a plain key appeared, and a secret of the plan was created.
        host.AppConfig.Set(Stage, "orders:Api:Url", "https://someone-else", "Development");
        host.Secrets.Add(StageVault, "orders--Bus--Key", "created-by-someone");
        var writes = host.AppConfig.Writes;

        var (exit, output) = await RunAsync(host, "plan", "--in", path, "--json");
        Assert.Equal(1, exit);
        var rows = Rows(output);
        Assert.Equal(("blocked", "stale"), rows["Api:Url"]);
        Assert.Equal("blocked", rows["Bus:Key"].Status);

        (exit, output) = await RunAsync(host, "push", "--in", path, "--yes", "--json", "--key", "Api:Url", "--key", "Feature:Flag");
        Assert.Equal(1, exit);
        Assert.Equal("blocked", Rows(output)["Api:Url"].Status);
        (exit, output) = await RunAsync(host, "push", "--in", path, "--yes", "--key", "Api:Url", "--key", "Feature:Flag");
        Assert.Equal(1, exit);
        Assert.Contains("nothing was written", output);

        Assert.Equal(writes, host.AppConfig.Writes);
        Assert.Equal("https://someone-else", host.AppConfig.Get(Stage, "orders:Api:Url", "Development")!.Text);
        Assert.Null(host.AppConfig.Get(Stage, "orders:Feature:Flag", "Development"));
        AssertNoCanary(host, path);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("sensitive")]
    [InlineData("secretValue")]
    [InlineData("otherStore")]
    [InlineData("otherEnvironment")]
    [InlineData("version")]
    public async Task A_tampered_plan_file_is_never_trusted(string tamper)
    {
        var host = await HostAsync();
        var path = await MakeTransferAsync(host);
        var writes = host.AppConfig.Writes;
        await MutateAsync(path, file =>
        {
            switch (tamper)
            {
                case "status":
                    RowOf(file, "Db:Password")["status"] = "ready";
                    break;
                case "sensitive":
                    RowOf(file, "Db:Password")["sensitive"] = false;
                    break;
                case "secretValue":
                    RowOf(file, "Db:Password")["value"] = TypedDb;
                    break;
                case "otherStore":
                    file["target"]!["store"] = Prod;
                    break;
                case "otherEnvironment":
                    file["target"]!["environment"] = "prod";
                    break;
                default:
                    file["version"] = 2;
                    break;
            }
        });

        if (tamper is "status" or "sensitive")
        {
            // Read as written: the check computes the status again and only ever raises sensitive.
            var (exit, output) = await RunAsync(host, "plan", "--in", path, "--json");
            Assert.Equal(1, exit);
            Assert.Equal("requiresInput", Rows(output)["Db:Password"].Status);
            Assert.True(ScenarioJson.Parse(output).GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "Db:Password").GetProperty("sensitive").GetBoolean());
            await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, "push", "--in", path, "--yes"));
        }
        else
        {
            await Assert.ThrowsAsync<PlanFileException>(() => RunAsync(host, "plan", "--in", path));
            await Assert.ThrowsAsync<PlanFileException>(() => RunAsync(host, "push", "--in", path, "--yes"));
        }

        Assert.Equal(writes, host.AppConfig.Writes);
        Assert.Null(host.AppConfig.Get(Stage, "orders:Db:Password", "Development"));
        Assert.Null(host.AppConfig.Get(Prod, "orders:Api:Url", "Development"));
        AssertNoCanary(host);
    }

    [Fact]
    public async Task A_value_for_a_key_that_is_a_reference_in_the_target_is_blocked_by_the_check()
    {
        var host = await HostAsync();
        var path = PathOf("conn.json");
        var (exit, _) = await RunAsync(host, "edit", "--env", "stage", "--plan", path, "--set", "Conn:Main=somevalue", "--set", "Feature:New=on");
        Assert.Equal(0, exit);
        var writes = host.AppConfig.Writes;

        // azcfg itself drops the value; a file edited by hand may hold it again and hide that it is a secret.
        Assert.DoesNotContain("somevalue", await File.ReadAllTextAsync(path));
        await MutateAsync(path, file =>
        {
            RowOf(file, "Conn:Main")["value"] = "somevalue";
            RowOf(file, "Conn:Main")["sensitive"] = false;
        });

        // The file alone cannot show that Conn:Main holds a secret in stage; the check can, and the value is never written over it.
        (exit, var output) = await RunAsync(host, "plan", "--in", path, "--json");

        Assert.Equal(1, exit);
        Assert.Equal(("blocked", "secretValueInFile"), Rows(output)["Conn:Main"]);
        Assert.DoesNotContain("somevalue", output);
        (exit, output) = await RunAsync(host, "push", "--in", path, "--yes", "--key", "Conn:Main");
        Assert.Equal(1, exit);
        Assert.Contains("nothing was written", output);
        Assert.Equal(writes, host.AppConfig.Writes);
        Assert.IsType<ConfigValue.KeyVaultRef>(host.AppConfig.Get(Stage, "orders:Conn:Main", "Development")!.Value);
    }

    [Fact]
    public async Task A_protected_environment_still_needs_its_typed_name()
    {
        var host = await HostAsync();
        var path = await MakeTransferAsync(host, "prod");
        var keys = ReadyKeys.SelectMany(k => new[] { "--key", k }).ToArray();
        var writes = host.AppConfig.Writes;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, ["push", "--in", path, "--yes", .. keys]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, ["push", "--in", path, "--yes", "--json", .. keys]));
        Assert.Equal(writes, host.AppConfig.Writes);

        host.Typed = "stage\n";
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, ["push", "--in", path, .. keys]));
        host.Typed = null;
        Assert.Equal(writes, host.AppConfig.Writes);

        // --confirm is the non-interactive form of the same.
        Assert.Equal(0, (await RunAsync(host, "push", "--in", path, "--yes", "--confirm", "prod", "--key", "Api:Url")).Exit);
        Assert.Equal("https://dev-api", host.AppConfig.Get(Prod, "orders:Api:Url", "Development")!.Text);

        host.Typed = "prod\n";
        var (exit, output) = await RunAsync(host, "push", "--in", path, "--key", "Feature:Flag", "--key", "Retry:Count");
        host.Typed = null;
        Assert.Equal(0, exit);
        Assert.Contains("Applied 2 change(s).", output);
        Assert.Equal("3", host.AppConfig.Get(Prod, "orders:Retry:Count", "Development")!.Text);
    }

    [Fact]
    public async Task A_file_for_another_environment_than_the_given_one_is_an_error_and_no_secret_value_reaches_the_file()
    {
        var host = await HostAsync();
        var path = await MakeTransferAsync(host);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(host, "plan", "--in", path, "--env", "prod"));

        Assert.Contains("stage", ex.Message);
        var text = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain(DevSecret, text);
        using var json = JsonDocument.Parse(text);
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        Assert.All(json.RootElement.GetProperty("changes").EnumerateArray().Where(r => r.TryGetProperty("sensitive", out var s) && s.GetBoolean()), r => Assert.True(!r.TryGetProperty("value", out var v) || v.ValueKind == JsonValueKind.Null));
        AssertNoCanary(host, path);
    }
}
