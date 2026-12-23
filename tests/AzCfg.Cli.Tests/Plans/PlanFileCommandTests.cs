using System.Text.Json;
using AzCfg.Cli.Tests.Scenario;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Tests.Plans;

/// <summary>
/// The plan file commands (ADR 0024 D6) over a hand-written <see cref="IPlanFileService"/>: what the CLI asks of the service, what it prints and
/// when it refuses. The CLI reads and writes files only through <see cref="PlanFileSerializer"/>, so the tests that touch a file wait for S15a
/// (<see cref="SkipUntil.Serializer"/>).
/// </summary>
[Collection("stderr")]
public sealed class PlanFileCommandTests : IDisposable
{
    private const string Dev = "https://orders-dev.azconfig.io";
    private const string Stage = "https://orders-stage.azconfig.io";
    private const string Prod = "https://orders-prod.azconfig.io";
    private const string VaultHost = "kv-orders-stage.vault.azure.net";
    private const string Typed = "typed-CANARY-9";

    private static readonly ConfigEnvironment StageEnv = new("stage", new Uri(Stage), "Development", false, "Development");
    private static readonly ConfigEnvironment ProdEnv = new("prod", new Uri(Prod), "Development", true, "Development");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "azcfg-planfile-" + Guid.NewGuid().ToString("N"));

    public PlanFileCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string PathOf(string name) => Path.Combine(_dir, name);

    private static async Task<(ScenarioHost Host, FakePlanFileService Fake)> BoundAsync()
    {
        var fake = new FakePlanFileService();
        var host = new ScenarioHost { PlanFileOverride = fake };
        host.Discovery.AddStore("appcs-orders-dev", Dev);
        host.Discovery.AddStore("appcs-orders-stage", Stage);
        host.Discovery.AddStore("appcs-orders-prod", Prod);
        host.AppConfig.Set(Dev, "orders:Api:Url", "https://dev-api", "Development");
        Assert.Equal(0, (await host.RunAsync("init", "--yes", "--label", "Development")).Exit);
        Assert.Equal(0, (await host.RunAsync("pull", "--yes", "--json")).Exit);
        return (host, fake);
    }

    private static PlanFile FileOf(string target, params PlanFileRow[] rows) =>
        new(DateTimeOffset.Parse("2026-12-23T12:00:00Z"), "orders", new PlanFileSide("dev", new Uri(Dev), "Development"), new PlanFileSide(target, new Uri(target == "prod" ? Prod : Stage), "Development"), rows);

    private static PlanFileRow PlainRow(string key, string? value, PlanStatus status = PlanStatus.Ready, ConfigScope scope = ConfigScope.Service) =>
        new(key, scope, PlanOperation.Set, new PlanExpected(false)) { Value = value, Status = status };

    private static PlanFileRow SecretRow(string key) =>
        new(key, ConfigScope.Service, PlanOperation.Set, new PlanExpected(false)) { Sensitive = true, SecretName = SecretName(key), Vault = VaultHost, Status = PlanStatus.RequiresInput };

    private static string SecretName(string key) => "orders--" + key.Replace(":", "--", StringComparison.Ordinal);

    private static PlanCheckRow Ready(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, PlanOperation.Set, PlanStatus.Ready) { Value = value };

    private static PlanCheckRow NeedsValue(string key, bool canKeepPlain = false) =>
        new(key, ConfigScope.Service, PlanOperation.Set, PlanStatus.RequiresInput)
        {
            Sensitive = true,
            SecretName = SecretName(key),
            Vault = VaultHost,
            SecretAction = SecretAction.NewSecret,
            CanKeepPlain = canKeepPlain,
            Message = "A value is needed.",
        };

    private static PlanCheckRow StaleRow(string key) =>
        new(key, ConfigScope.Service, PlanOperation.Set, PlanStatus.Blocked) { Reason = PlanReason.Stale, Message = "Changed in Azure since the plan was made.", Value = "x" };

    private static PlanCheck CheckOf(ScenarioHost host, ConfigEnvironment env, params PlanCheckRow[] rows) =>
        new("orders", "dev", env.Name, rows, new SyncPlan(host.Binding!, env, [.. rows.Where(r => r.Status == PlanStatus.Ready).Select(Add)], [], false, rows.Any(r => r.Status == PlanStatus.Ready && r.Scope == ConfigScope.Global)));

    private static Change Add(PlanCheckRow row) =>
        new(ChangeKind.Add, null, new ConfigEntry(row.Key, row.Scope, new ConfigValue.Plain(row.Value!), Label: "Development"));

    private async Task<string> WriteAsync(string name, PlanFile file)
    {
        var path = PathOf(name);
        await File.WriteAllTextAsync(path, PlanFileSerializer.Write(file));
        return path;
    }

    // ---- make: promote / edit --plan ----

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Promote_plan_without_a_file_prints_only_the_plan_and_passes_the_transfer_options()
    {
        var (host, fake) = await BoundAsync();
        fake.Made = FileOf("stage", PlainRow("Api:Url", "https://dev-api"), SecretRow("Db:Password"));

        var (exit, output) = await host.RunAsync("promote", "dev", "stage", "--changed", "--with-global", "--key", "Api:*", "--plan");

        Assert.Equal(0, exit);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(2, json.RootElement.GetProperty("changes").GetArrayLength());
        var transfer = Assert.Single(fake.Transfers);
        Assert.Equal(("dev", "stage", new PromoteOptions(true, true)), (transfer.From, transfer.To, transfer.Options));
        Assert.Equal(["Api:*"], transfer.Keys);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Promote_plan_to_a_file_writes_it_and_prints_a_summary_and_the_next_steps()
    {
        var (host, fake) = await BoundAsync();
        fake.Made = FileOf("stage", PlainRow("Api:Url", "https://dev-api"), SecretRow("Db:Password"), SecretRow("Bus:Key"));
        var path = PathOf("transfer.json");

        var (exit, output) = await host.RunAsync("promote", "dev", "stage", "--plan", path);

        Assert.Equal(0, exit);
        Assert.Equal(3, PlanFileSerializer.Read(await File.ReadAllTextAsync(path)).Changes.Count);
        Assert.Contains("3 change(s): 1 ready, 2 need a value", output);
        Assert.Contains($"azcfg ui --review {path}", output);
        Assert.Contains($"azcfg push --in {path}", output);
        Assert.Null(fake.Transfers.Single().Keys);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task An_existing_plan_file_is_overwritten_only_with_yes_or_after_a_yes_answer()
    {
        var (host, fake) = await BoundAsync();
        fake.Made = FileOf("stage", PlainRow("Api:Url", "new"));
        var path = PathOf("keep.json");
        await File.WriteAllTextAsync(path, "old");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("promote", "dev", "stage", "--plan", path));
        Assert.Contains("--yes", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("promote", "dev", "stage", "--plan", path, "--json"));
        Assert.Equal("old", await File.ReadAllTextAsync(path));

        host.Typed = "n\n";
        var (exit, output) = await host.RunAsync("promote", "dev", "stage", "--plan", path);
        Assert.Equal((1, "old"), (exit, await File.ReadAllTextAsync(path)));
        Assert.Contains("Cancelled", output);

        host.Typed = "y\n";
        Assert.Equal(0, (await host.RunAsync("promote", "dev", "stage", "--plan", path)).Exit);
        Assert.Equal("new", PlanFileSerializer.Read(await File.ReadAllTextAsync(path)).Changes.Single().Value);

        host.Typed = null;
        fake.Made = FileOf("stage", PlainRow("Api:Url", "newer"));
        Assert.Equal(0, (await host.RunAsync("promote", "dev", "stage", "--plan", path, "--yes")).Exit);
        Assert.Equal("newer", PlanFileSerializer.Read(await File.ReadAllTextAsync(path)).Changes.Single().Value);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Json_with_a_file_writes_it_and_also_prints_the_plan()
    {
        var (host, fake) = await BoundAsync();
        fake.Made = FileOf("stage", PlainRow("Api:Url", "v"));
        var path = PathOf("json.json");

        var (exit, output) = await host.RunAsync("promote", "dev", "stage", "--plan", path, "--json");

        Assert.Equal(0, exit);
        using var printed = JsonDocument.Parse(output);
        Assert.Equal("orders", printed.RootElement.GetProperty("service").GetString());
        Assert.Equal(PlanFileSerializer.Read(await File.ReadAllTextAsync(path)).Changes.Count, printed.RootElement.GetProperty("changes").GetArrayLength());
    }

    [Theory]
    [InlineData("--global")]
    [InlineData("--delete")]
    [InlineData("--in x.json")]
    public async Task Promote_plan_refuses_flags_that_a_plan_cannot_take(string flag)
    {
        var (host, fake) = await BoundAsync();

        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync(["promote", "dev", "stage", "--plan", .. flag.Split(' ')]));
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("promote", "dev@app", "stage", "--plan"));
        Assert.Empty(fake.Transfers);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Edit_plan_turns_the_patch_flags_into_edits_and_prints_only_the_plan()
    {
        var (host, fake) = await BoundAsync();
        fake.Made = FileOf("stage", PlainRow("Api:Url", "v"));

        var (exit, output) = await host.RunAsync("edit", "--env", "stage", "--plan", "--set", "Api:Url=https://x", "--set", "Feature:Name", "--unset", "Old:Key", "--secret", "Db:Password=orders--Db--Password");

        Assert.Equal(0, exit);
        using var json = JsonDocument.Parse(output);
        Assert.Equal("orders", json.RootElement.GetProperty("service").GetString());
        Assert.Equal(
            [
                new PlanEdit.Delete(new ScopedKey(ConfigScope.Service, "Old:Key")),
                new PlanEdit.Set(new ScopedKey(ConfigScope.Service, "Api:Url"), "https://x"),
                new PlanEdit.Set(new ScopedKey(ConfigScope.Service, "Feature:Name"), null),
                new PlanEdit.Reference(new ScopedKey(ConfigScope.Service, "Db:Password"), "orders--Db--Password"),
            ],
            Assert.Single(fake.Edits));
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Edit_plan_global_uses_the_global_scope()
    {
        var (host, fake) = await BoundAsync();
        fake.Made = FileOf("stage", PlainRow("Logging:Level", "Debug", scope: ConfigScope.Global));

        Assert.Equal(0, (await host.RunAsync("edit", "--env", "stage", "--plan", PathOf("g.json"), "--global", "--set", "Logging:Level=Debug")).Exit);

        Assert.Equal([new PlanEdit.Set(new ScopedKey(ConfigScope.Global, "Logging:Level"), "Debug")], Assert.Single(fake.Edits));
    }

    [Fact]
    public async Task Edit_plan_needs_a_patch_flag_and_a_value_less_set_only_works_with_plan()
    {
        var (host, fake) = await BoundAsync();

        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("edit", "--env", "stage", "--plan"));
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("edit", "--env", "stage", "--set", "Feature:Name", "--yes"));
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("edit", "--env", "stage", "--plan", "--set", "=x"));
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("edit", "--env", "stage@app", "--plan", "--set", "A=b"));
        Assert.Empty(fake.Edits);
    }

    // ---- check: plan --in ----

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Plan_in_groups_rows_by_status_with_the_reason_and_exits_1_when_one_cannot_be_applied()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("check.json", FileOf("stage", PlainRow("A:One", "1"), SecretRow("Db:Password"), PlainRow("B:Two", "2"), PlainRow("C:Three", "3")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"), NeedsValue("Db:Password"), StaleRow("B:Two"), new PlanCheckRow("C:Three", ConfigScope.Service, PlanOperation.Set, PlanStatus.NoChange) { Value = "3" });

        var (exit, output) = await host.RunAsync("plan", "--in", path);

        Assert.Equal(1, exit);
        ScenarioOutput.AssertLine(output, "Db:Password", "set secret", "A value is needed.", "new secret", VaultHost, "orders--Db--Password");
        ScenarioOutput.AssertLine(output, "B:Two", "Changed in Azure since the plan was made.");
        ScenarioOutput.AssertLine(output, "A:One", "1");
        Assert.True(output.IndexOf("need a value (1)", StringComparison.Ordinal) < output.IndexOf("blocked (1)", StringComparison.Ordinal));
        Assert.True(output.IndexOf("blocked (1)", StringComparison.Ordinal) < output.IndexOf("ready (1)", StringComparison.Ordinal));
        Assert.Contains("no change (1)", output);
        Assert.Empty(fake.Applies);
        Assert.Null(Assert.Single(fake.CheckInputs));
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Plan_in_exits_0_when_every_row_is_ready_or_unchanged_and_key_narrows_the_rows()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("check.json", FileOf("stage", PlainRow("A:One", "1"), PlainRow("B:Two", "2")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"), StaleRow("B:Two"));

        Assert.Equal(1, (await host.RunAsync("plan", "--in", path)).Exit);
        var (exit, output) = await host.RunAsync("plan", "--in", path, "--key", "A:*");

        Assert.Equal(0, exit);
        Assert.DoesNotContain("B:Two", output);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Plan_in_json_prints_the_check_without_secret_values()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("check.json", FileOf("stage", PlainRow("A:One", "1"), SecretRow("Db:Password")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"), NeedsValue("Db:Password"));

        var (exit, output) = await host.RunAsync("plan", "--in", path, "--json");

        Assert.Equal(1, exit);
        var rows = ScenarioJson.Parse(output).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ready", "requiresInput"], rows.Select(r => r.GetProperty("status").GetString()));
        Assert.Equal("orders--Db--Password", rows[1].GetProperty("secretName").GetString());
        Assert.False(rows[1].TryGetProperty("value", out _));
        Assert.False(ScenarioJson.Parse(output).GetProperty("canApply").GetBoolean());
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task The_environment_comes_from_the_file_and_another_explicit_one_is_an_error()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("check.json", FileOf("stage", PlainRow("A:One", "1")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"));

        Assert.Equal(0, (await host.RunAsync("plan", "--in", path, "--env", "stage")).Exit);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("plan", "--in", path, "--env", "prod"));
        Assert.Contains("stage", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("push", "--in", path, "--env", "prod", "--yes"));
        Assert.Empty(fake.Applies);
    }

    [Fact]
    public async Task A_missing_plan_file_is_a_clear_error_and_in_cannot_be_mixed_with_other_sources()
    {
        var (host, fake) = await BoundAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("plan", "--in", PathOf("nope.json")));
        Assert.Contains("does not exist", ex.Message);
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("plan", "--in", "x.json", "--delete"));
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("push", "--in", "x.json", "--delete"));
        await Assert.ThrowsAsync<CommandRuntimeException>(() => host.RunAsync("push", "--in", "x.json", "--remote", "app"));
        Assert.Empty(fake.Checked);
    }

    // ---- apply: push --in ----

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Push_in_applies_a_ready_file_after_the_confirmation_and_never_reads_the_local_files()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("apply.json", FileOf("stage", PlainRow("A:One", "1")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"));
        fake.Applied = new PlanApplyResult(fake.Check, new ApplyResult(1, []));
        var writes = host.AppConfig.Writes;

        var (exit, output) = await host.RunAsync("push", "--in", path, "--yes");

        Assert.Equal(0, exit);
        Assert.Contains("Applied 1 change(s).", output);
        var applied = Assert.Single(fake.Applies);
        Assert.Null(applied.Selected);
        Assert.Equal(new ApplyOptions(null, false, false), applied.Options);
        Assert.Equal(writes, host.AppConfig.Writes);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Missing_values_refuse_yes_and_json_naming_the_keys_and_key_applies_the_ready_rows()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("apply.json", FileOf("stage", PlainRow("A:One", "1"), SecretRow("Db:Password"), SecretRow("Bus:Key")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"), NeedsValue("Db:Password"), NeedsValue("Bus:Key"));
        fake.Applied = new PlanApplyResult(fake.Check, new ApplyResult(1, []));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("push", "--in", path, "--yes"));
        Assert.Contains("Db:Password", ex.Message);
        Assert.Contains("Bus:Key", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("push", "--in", path, "--json", "--yes"));
        Assert.Empty(fake.Applies);

        var (exit, _) = await host.RunAsync("push", "--in", path, "--key", "A:*", "--yes");
        Assert.Equal(0, exit);
        Assert.Equal([new ScopedKey(ConfigScope.Service, "A:One")], Assert.Single(fake.Applies).Selected!);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task An_interactive_push_asks_hidden_for_a_secret_and_says_where_it_goes()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("apply.json", FileOf("stage", PlainRow("A:One", "1"), SecretRow("Db:Password")));
        fake.CheckFor = inputs => inputs is { Count: > 0 }
            ? CheckOf(host, StageEnv, Ready("A:One", "1"), Ready("Db:Password", "ignored") with { Value = null, Sensitive = true })
            : CheckOf(host, StageEnv, Ready("A:One", "1"), NeedsValue("Db:Password"));
        fake.Applied = new PlanApplyResult(fake.CheckFor(null), new ApplyResult(2, []));
        host.Typed = Typed + "\ny\n";

        var (exit, output) = await host.RunAsync("push", "--in", path);

        Assert.Equal(0, exit);
        Assert.Contains("Key Vault secret", output);
        Assert.Contains("orders--Db--Password", output);
        Assert.Contains(VaultHost, output);
        Assert.DoesNotContain(Typed, output);
        var applied = Assert.Single(fake.Applies);
        var input = Assert.IsType<PlanInput.Value>(applied.Inputs![new ScopedKey(ConfigScope.Service, "Db:Password")]);
        Assert.Equal((Typed, false), (input.Text.Reveal(), input.KeepPlain));
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task Plain_asks_visibly_and_keeps_the_value_as_a_plain_setting()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("apply.json", FileOf("stage", SecretRow("Auth:TokenLifetime")));
        fake.CheckFor = inputs => inputs is { Count: > 0 }
            ? CheckOf(host, StageEnv, Ready("Auth:TokenLifetime", "30"))
            : CheckOf(host, StageEnv, NeedsValue("Auth:TokenLifetime", canKeepPlain: true));
        fake.Applied = new PlanApplyResult(fake.CheckFor(null), new ApplyResult(1, []));
        host.Typed = "30\ny\n";

        var (exit, output) = await host.RunAsync("push", "--in", path, "--plain", "Auth:TokenLifetime");

        Assert.Equal(0, exit);
        Assert.Contains("plain setting", output);
        var input = Assert.IsType<PlanInput.Value>(Assert.Single(Assert.Single(fake.Applies).Inputs!).Value);
        Assert.Equal(("30", true), (input.Text.Reveal(), input.KeepPlain));
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task A_blocked_row_refuses_the_push_names_the_reason_and_writes_nothing()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("apply.json", FileOf("stage", PlainRow("A:One", "1"), PlainRow("B:Two", "2")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"), StaleRow("B:Two"));

        var (exit, output) = await host.RunAsync("push", "--in", path, "--yes");

        Assert.Equal(1, exit);
        Assert.Contains("nothing was written", output);
        ScenarioOutput.AssertLine(output, "B:Two", "Changed in Azure since the plan was made.");
        Assert.Contains("changed in Azure since the plan was made", output);
        Assert.Empty(fake.Applies);

        (exit, output) = await host.RunAsync("push", "--in", path, "--yes", "--json");
        Assert.Equal(1, exit);
        Assert.Equal("blocked", ScenarioJson.Parse(output).GetProperty("rows")[1].GetProperty("status").GetString());
        Assert.Empty(fake.Applies);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task A_refused_apply_says_that_nothing_was_written()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("apply.json", FileOf("stage", PlainRow("A:One", "1")));
        fake.Check = CheckOf(host, StageEnv, Ready("A:One", "1"));
        fake.Applied = new PlanApplyResult(CheckOf(host, StageEnv, StaleRow("A:One")), null);

        var (exit, output) = await host.RunAsync("push", "--in", path, "--yes");

        Assert.Equal(1, exit);
        Assert.Contains("nothing was written", output);
        Assert.Contains("A:One", output);
    }

    [Fact(Skip = SkipUntil.Serializer)]
    public async Task A_protected_environment_and_global_rows_need_their_confirmations_as_push_does()
    {
        var (host, fake) = await BoundAsync();
        var path = await WriteAsync("prod.json", FileOf("prod", PlainRow("A:One", "1"), PlainRow("Logging:Level", "Debug", scope: ConfigScope.Global)));
        fake.Check = CheckOf(host, ProdEnv, Ready("A:One", "1"), Ready("Logging:Level", "Debug", ConfigScope.Global));
        fake.Applied = new PlanApplyResult(fake.Check, new ApplyResult(2, []));

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RunAsync("push", "--in", path, "--json", "--yes"));
        Assert.Empty(fake.Applies);

        Assert.Equal(0, (await host.RunAsync("push", "--in", path, "--yes", "--confirm", "prod")).Exit);
        Assert.Equal(new ApplyOptions("prod", true, false), Assert.Single(fake.Applies).Options);

        host.Typed = "prod\ny\n";
        Assert.Equal(0, (await host.RunAsync("push", "--in", path)).Exit);
        Assert.Equal(new ApplyOptions("prod", true, false), fake.Applies[1].Options);
    }

    // ---- other ----

    [Fact]
    public void A_plan_file_error_is_one_clean_line()
    {
        var error = CliErrors.Format(new PlanFileException("Unknown version 7."), json: false);

        Assert.Equal("Error: Unknown version 7.", error);
        Assert.Equal("{\"error\":\"Unknown version 7.\"}", CliErrors.Format(new PlanFileException("Unknown version 7."), json: true));
    }

    [Fact]
    public async Task Promote_in_with_changed_or_with_global_warns_that_the_base_is_read_now()
    {
        var (host, _) = await BoundAsync();
        host.CaptureError = true;
        host.AppConfig.Set(Stage, "orders:Api:Url", "https://stage-api", "Development");
        var edited = PathOf("edited.json");
        await File.WriteAllTextAsync(edited, """{"Api":{"Url":"https://dev-api"}}""");

        var (_, human) = await host.RunAsync("promote", "dev", "stage", "--changed", "--in", edited, "--yes");
        Assert.Contains("Warning:", human);
        Assert.Contains("--plan", human);

        await host.RunAsync("promote", "dev", "stage", "--with-global", "--in", edited, "--yes", "--json");
        Assert.Contains("--plan", host.LastError);

        var (_, quiet) = await host.RunAsync("promote", "dev", "stage", "--in", edited, "--yes");
        Assert.DoesNotContain("Warning:", quiet);
    }
}
