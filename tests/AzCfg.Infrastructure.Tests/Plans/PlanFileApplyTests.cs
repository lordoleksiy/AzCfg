using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.Tests.Plans;

/// <summary>Applying a plan file: stale plans, all or nothing, confirmations, twice (ADR 0024 D3, D4).</summary>
public sealed class PlanFileApplyTests
{
    private const string Dev = PlanWorld.DevStore;
    private const string Stage = PlanWorld.StageStore;
    private const string Kv = PlanWorld.StageKv;

    private static PlanInput.Value Typed(string text, bool keepPlain = false) => new(new(text), keepPlain);

    private static void AssertNothingWritten(PlanWorld w, int configWrites = 0)
    {
        Assert.Equal(configWrites, w.Config.Writes);
        Assert.Empty(w.Secrets.Writes);
    }

    [Fact]
    public async Task The_12_00_plan_applied_at_12_15_after_a_plain_key_changed_at_12_10_is_refused_and_writes_nothing()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:Feature", "dev");
        w.Config.Set(Stage, "orders:Feature", "stage at 12:00");
        w.Config.Set(Dev, "orders:Other", "new");
        var file = PlanWorld.Reread(await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage, new(IncludeChanged: true)));
        w.Config.Set(Stage, "orders:Feature", "changed at 12:10");
        var writes = w.Config.Writes;

        var result = await w.ApplyAsync(file);

        Assert.Null(result.Result);
        Assert.Equal(PlanReason.Stale, result.Check.Rows.Single(r => r.Key == "Feature").Reason);
        Assert.Equal(PlanStatus.Ready, result.Check.Rows.Single(r => r.Key == "Other").Status);
        AssertNothingWritten(w, writes);
        Assert.Equal("changed at 12:10", w.Text(Stage, "orders:Feature"));
        Assert.Null(w.Config.Get(Stage, "orders:Other"));
    }

    [Fact]
    public async Task A_new_key_that_appeared_meanwhile_refuses_the_whole_apply()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:A", "1");
        w.Config.Set(Dev, "orders:B", "2");
        var file = PlanWorld.Reread(await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage));
        w.Config.Set(Stage, "orders:B", "someone was first");
        var writes = w.Config.Writes;

        var result = await w.ApplyAsync(file);

        Assert.Null(result.Result);
        AssertNothingWritten(w, writes);
        Assert.Null(w.Config.Get(Stage, "orders:A"));
    }

    [Fact]
    public async Task A_new_secret_version_written_meanwhile_refuses_the_apply_and_writes_no_secret_and_no_setting()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Auth:Key", Kv, "orders--Auth--Key");
        var file = PlanWorld.Reread(await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Auth:Key"), null), new PlanEdit.Set(PlanWorld.Key("Plain"), "1")));
        await w.Vault.SetAsync(new(Kv), "orders--Auth--Key", "written at 12:10", default);
        var writes = w.Config.Writes;

        var result = await w.ApplyAsync(file, inputs: PlanWorld.Inputs(("Auth:Key", Typed("typed at 12:15"))));

        Assert.Null(result.Result);
        Assert.Equal(PlanReason.SecretUpdated, result.Check.Rows.Single(r => r.Key == "Auth:Key").Reason);
        AssertNothingWritten(w, writes);
        Assert.Null(w.Config.Get(Stage, "orders:Plain"));
        Assert.Equal("written at 12:10", w.Vault.Value(new(Kv + "/secrets/orders--Auth--Key")));
    }

    [Fact]
    public async Task A_ready_file_is_applied_secrets_first_with_the_etag_of_the_file()
    {
        var w = new PlanWorld();
        var old = w.Config.Set(Stage, "orders:Old", "x");
        w.AddSecretKey(Dev, "orders:Auth:Key", PlanWorld.DevKv, "orders--Auth--Key");
        w.Config.Set(Dev, "orders:Feature", "on");
        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);
        file = file with { Changes = [.. file.Changes, new("Old", ConfigScope.Service, PlanOperation.Delete, new(true, old.ETag))] };

        var result = await w.ApplyAsync(PlanWorld.Reread(file), inputs: PlanWorld.Inputs(("Auth:Key", Typed(PlanWorld.Canary))));

        Assert.Equal(3, result.Result!.Applied);
        Assert.Empty(result.Result.Failed);
        Assert.Equal("on", w.Text(Stage, "orders:Feature"));
        Assert.Null(w.Config.Get(Stage, "orders:Old"));
        var reference = Assert.IsType<ConfigValue.KeyVaultRef>(w.Config.Get(Stage, "orders:Auth:Key")!.Value);
        Assert.Contains("/secrets/orders--Auth--Key/", reference.SecretUri.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(PlanWorld.Canary, w.Vault.Value(reference.SecretUri));
        Assert.Equal(["orders--Auth--Key"], w.Secrets.Writes);
        Assert.Equal(0, w.Secrets.ValueReads);
    }

    [Fact]
    public async Task Applying_the_same_file_again_changes_nothing_and_writes_no_second_secret_version()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Dev, "orders:Auth:Key", PlanWorld.DevKv, "orders--Auth--Key");
        w.Config.Set(Dev, "orders:Feature", "on");
        var file = PlanWorld.Reread(await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage));
        var inputs = PlanWorld.Inputs(("Auth:Key", Typed("v1")));
        await w.ApplyAsync(file, inputs: inputs);
        var (writes, secretWrites) = (w.Config.Writes, w.Secrets.Writes.Count);

        var again = await w.ApplyAsync(file, inputs: inputs);

        Assert.Null(again.Result);
        Assert.Equal(PlanStatus.NoChange, again.Check.Rows.Single(r => r.Key == "Feature").Status);
        var secret = again.Check.Rows.Single(r => r.Key == "Auth:Key");
        Assert.Equal((PlanStatus.Blocked, PlanReason.SecretUpdated), (secret.Status, secret.Reason));
        Assert.Equal((writes, secretWrites), (w.Config.Writes, w.Secrets.Writes.Count));
    }

    [Fact]
    public async Task Applying_only_the_plain_rows_again_is_a_no_change_apply()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:Feature", "on");
        var file = PlanWorld.Reread(await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage));
        await w.ApplyAsync(file);
        var writes = w.Config.Writes;

        var again = await w.ApplyAsync(file);

        Assert.Equal(new ApplyResult(0, []), again.Result);
        Assert.Equal(writes, w.Config.Writes);
    }

    [Fact]
    public async Task A_selected_subset_is_applied_and_blocked_rows_outside_it_do_not_matter()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:A", "1");
        w.Config.Set(Dev, "orders:B", "2");
        w.AddSecretKey(Dev, "orders:Auth:Key", PlanWorld.DevKv, "orders--Auth--Key");
        var file = PlanWorld.Reread(await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage));

        var whole = await w.ApplyAsync(file);
        var subset = await w.ApplyAsync(file, new HashSet<ScopedKey> { PlanWorld.Key("A") });

        Assert.Null(whole.Result);
        Assert.Equal(1, subset.Result!.Applied);
        Assert.Equal("1", w.Text(Stage, "orders:A"));
        Assert.Null(w.Config.Get(Stage, "orders:B"));
        Assert.Empty(w.Secrets.Writes);
        Assert.Equal(PlanStatus.RequiresInput, subset.Check.Rows.Single(r => r.Key == "Auth:Key").Status);
        Assert.Single(subset.Check.Plan.Changes);
    }

    [Fact]
    public async Task A_selected_row_that_is_not_ready_refuses_the_apply_and_an_unknown_one_is_an_argument_error()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:A", "1");
        w.AddSecretKey(Dev, "orders:Auth:Key", PlanWorld.DevKv, "orders--Auth--Key");
        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);

        var refused = await w.ApplyAsync(file, new HashSet<ScopedKey> { PlanWorld.Key("A"), PlanWorld.Key("Auth:Key") });
        var unknown = await Assert.ThrowsAsync<ArgumentException>(() => w.ApplyAsync(file, new HashSet<ScopedKey> { PlanWorld.Key("Nope") }));

        Assert.Null(refused.Result);
        Assert.Contains("'Nope'", unknown.Message, StringComparison.Ordinal);
        AssertNothingWritten(w);
    }

    [Fact]
    public async Task Link_writes_only_a_reference_and_never_a_secret()
    {
        var w = new PlanWorld();
        var plain = w.Config.Set(Stage, "orders:Db", "plain");
        w.Vault.Add(Kv, "shared-db", PlanWorld.Canary);
        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Db:Password"), null), new PlanEdit.Reference(PlanWorld.Key("Db"), "shared-db"));

        var result = await w.ApplyAsync(file, inputs: PlanWorld.Inputs(("Db:Password", new PlanInput.Link("shared-db"))));

        Assert.Equal(2, result.Result!.Applied);
        Assert.Empty(w.Secrets.Writes);
        Assert.Equal($"{Kv}/secrets/shared-db", ((ConfigValue.KeyVaultRef)w.Config.Get(Stage, "orders:Db:Password")!.Value).SecretUri.AbsoluteUri);
        Assert.IsType<ConfigValue.KeyVaultRef>(w.Config.Get(Stage, "orders:Db")!.Value);
        Assert.NotEqual(plain.ETag, w.Config.Get(Stage, "orders:Db")!.ETag);
        Assert.Contains(result.Check.Warnings, x => x.Kind == SyncWarningKind.PlainValueReplaced && x.Key == "Db");
    }

    [Fact]
    public async Task KeepPlain_stores_a_secret_like_key_as_a_plain_setting_in_App_Configuration_only()
    {
        var w = new PlanWorld();
        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Auth:TokenLifetime"), null));

        var result = await w.ApplyAsync(file, inputs: PlanWorld.Inputs(("Auth:TokenLifetime", Typed("3600", keepPlain: true))));

        Assert.Equal(1, result.Result!.Applied);
        Assert.Equal("3600", w.Text(Stage, "orders:Auth:TokenLifetime"));
        Assert.Empty(w.Secrets.Writes);
    }

    [Fact]
    public async Task Plan_again_makes_a_stale_row_ready_with_the_state_the_person_saw_and_a_later_change_makes_it_stale_again()
    {
        var w = new PlanWorld();
        var before = w.Config.Set(Stage, "orders:Feature", "old");
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)), [new("Feature", ConfigScope.Service, PlanOperation.Set, new(true, before.ETag)) { Value = "new" }]);
        w.Config.Set(Stage, "orders:Feature", "changed meanwhile");
        var stale = await w.CheckAsync(file);

        var again = PlanFileRows.PlanAgain(file, stale, new HashSet<ScopedKey> { PlanWorld.Key("Feature") });
        var ready = await w.CheckAsync(again);
        w.Config.Set(Stage, "orders:Feature", "and again");
        var staleAgain = await w.CheckAsync(again);

        Assert.Equal(PlanReason.Stale, stale.Rows[0].Reason);
        Assert.Equal(PlanStatus.Ready, ready.Rows[0].Status);
        Assert.Equal(PlanReason.Stale, staleAgain.Rows[0].Reason);
    }

    [Fact]
    public async Task A_protected_environment_is_confirmed_before_any_write()
    {
        var w = new PlanWorld();
        w.AddSecretKey(PlanWorld.ProdStore, "orders:Auth:Key", "https://kv-prod.vault.azure.net", "orders--Auth--Key");
        w.Binding = w.Binding with { VaultByEnvironment = new Dictionary<string, Uri> { ["prod"] = new("https://kv-prod.vault.azure.net") } };
        var file = await w.EditAsync(PlanWorld.Prod, new PlanEdit.Set(PlanWorld.Key("Auth:Key"), null), new PlanEdit.Set(PlanWorld.Key("Plain"), "1"));
        var inputs = PlanWorld.Inputs(("Auth:Key", Typed("n")));
        var writes = w.Config.Writes;

        await Assert.ThrowsAsync<InvalidOperationException>(() => w.ApplyAsync(file, inputs: inputs));
        AssertNothingWritten(w, writes);

        await Assert.ThrowsAsync<InvalidOperationException>(() => w.ApplyAsync(file, inputs: inputs, options: new("stage")));
        AssertNothingWritten(w, writes);

        var applied = await w.ApplyAsync(file, inputs: inputs, options: new("PROD"));
        Assert.Equal(2, applied.Result!.Applied);
    }

    [Fact]
    public async Task Global_changes_need_their_confirmation_before_any_write()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "global:Region", "weu");
        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage, new(IncludeGlobal: true));

        await Assert.ThrowsAsync<InvalidOperationException>(() => w.ApplyAsync(file));
        AssertNothingWritten(w);

        var applied = await w.ApplyAsync(file, options: new(ConfirmGlobal: true));
        Assert.Equal(1, applied.Result!.Applied);
        Assert.Equal("weu", w.Text(Stage, "global:Region"));
    }

    [Fact]
    public async Task A_secret_that_already_exists_needs_the_existing_secret_confirmation_whatever_the_file_says()
    {
        var w = new PlanWorld();
        w.Vault.Add(Kv, "orders--Auth--Key", "old");
        w.Config.Set(Dev, "orders:X", "1");
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)),
            [new("Auth:Key", ConfigScope.Service, PlanOperation.Set, new(false)) { Sensitive = true, SecretName = "orders--Auth--Key" }]);
        var inputs = PlanWorld.Inputs(("Auth:Key", Typed("n")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => w.ApplyAsync(file, inputs: inputs));
        AssertNothingWritten(w);

        var seen = (await w.CheckAsync(file)).Rows[0].Now;
        var known = file with { Changes = [file.Changes[0] with { Expected = seen }] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => w.ApplyAsync(known, inputs: inputs));
        AssertNothingWritten(w);

        var applied = await w.ApplyAsync(known, inputs: inputs, options: new(ConfirmExistingSecrets: true));
        Assert.Equal(1, applied.Result!.Applied);
        Assert.Equal(["orders--Auth--Key"], w.Secrets.Writes);
    }

    [Fact]
    public async Task A_key_changed_between_the_check_and_the_write_fails_alone_and_is_reported()
    {
        var w = new PlanWorld();
        var a = w.Config.Set(Stage, "orders:A", "1");
        var b = w.Config.Set(Stage, "orders:B", "1");
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)),
            [new("A", ConfigScope.Service, PlanOperation.Set, new(true, a.ETag)) { Value = "2" }, new("B", ConfigScope.Service, PlanOperation.Set, new(true, b.ETag)) { Value = "2" }]);
        var racing = new FailingRead(w.Config, "https://unused.azconfig.io") { BeforeApply = () => w.Config.Set(Stage, "orders:B", "raced") };

        var result = await w.ServiceOver(racing).ApplyAsync(w.Binding, w.Environments, file, null, null, new(), default);

        Assert.Equal(1, result.Result!.Applied);
        Assert.Equal(["orders:B"], result.Result.Failed);
        Assert.Equal("2", w.Text(Stage, "orders:A"));
        Assert.Equal("raced", w.Text(Stage, "orders:B"));
    }

    [Fact]
    public async Task Nothing_is_ever_read_from_a_secret_across_make_check_and_apply()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Dev, "orders:Auth:Key", PlanWorld.DevKv, "orders--Auth--Key");
        w.AddSecretKey(Stage, "orders:Auth:Other", Kv, "orders--Auth--Other");
        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);

        await w.CheckAsync(file, PlanWorld.Inputs(("Auth:Key", Typed("x"))));
        await w.ApplyAsync(file, inputs: PlanWorld.Inputs(("Auth:Key", Typed("x"))));

        Assert.Equal(0, w.Secrets.ValueReads);
    }

    [Fact]
    public async Task In_label_mode_a_new_key_is_written_with_the_environment_label()
    {
        var w = new PlanWorld { Environments = [PlanWorld.LabelStage] };
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(PlanWorld.SharedStore), "stage"), [new("Feature", ConfigScope.Service, PlanOperation.Set, new(false)) { Value = "on" }]);

        var result = await w.ApplyAsync(file);

        Assert.Equal(1, result.Result!.Applied);
        Assert.Equal("on", w.Text(PlanWorld.SharedStore, "orders:Feature", "stage"));
    }
}
