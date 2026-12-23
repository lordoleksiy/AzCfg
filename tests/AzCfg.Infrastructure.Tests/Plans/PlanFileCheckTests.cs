using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.Tests.Plans;

/// <summary>Checking a plan file against Azure now: every status and reason (ADR 0024 D3).</summary>
public sealed class PlanFileCheckTests
{
    private const string Stage = PlanWorld.StageStore;
    private const string Kv = PlanWorld.StageKv;

    private static PlanFile FileOf(ConfigEnvironment target, params PlanFileRow[] rows) =>
        new(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero), "orders", null, new(target.Name, target.StoreEndpoint, target.WriteLabel), rows);

    private static PlanFileRow Plain(string key, string? value, PlanExpected? expected = null, ConfigScope scope = ConfigScope.Service) =>
        new(key, scope, PlanOperation.Set, expected ?? new(false)) { Value = value };

    private static PlanFileRow Secret(string key, PlanExpected? expected = null, string? name = null, string? vault = null) =>
        new(key, ConfigScope.Service, PlanOperation.Set, expected ?? new(false)) { Sensitive = true, SecretName = name, Vault = vault };

    private static PlanFileRow Reference(string key, string name, PlanExpected? expected = null, string? vault = null) =>
        new(key, ConfigScope.Service, PlanOperation.Reference, expected ?? new(false)) { SecretName = name, Vault = vault };

    private static PlanFileRow Delete(string key, PlanExpected expected) => new(key, ConfigScope.Service, PlanOperation.Delete, expected);

    private static PlanInput.Value Typed(string text, bool keepPlain = false) => new(new(text), keepPlain);

    private static PlanExpected At(AzCfg.Infrastructure.InMemory.RemoteSetting setting, PlanExpectedSecret? secret = null) => new(true, setting.ETag, secret);

    [Fact]
    public async Task A_new_plain_key_is_ready_and_planned_as_an_add()
    {
        var w = new PlanWorld();

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Plain("Feature", "on")));

        var row = Assert.Single(check.Rows);
        Assert.Equal((PlanStatus.Ready, null, "on", null), (row.Status, row.Reason, row.Value, row.Current));
        var change = Assert.Single(check.Plan.Changes);
        Assert.Equal(ChangeKind.Add, change.Kind);
        Assert.True(check.CanApply);
        Assert.Equal(0, w.Config.Writes);
    }

    [Fact]
    public async Task Check_writes_nothing_and_never_reads_a_secret_value()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Feature", Kv, "orders--Feature");
        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Feature"), null), new PlanEdit.Set(PlanWorld.Key("Plain"), "x"));

        w.Secrets.Lists.Clear();

        await w.CheckAsync(file, PlanWorld.Inputs(("Feature", Typed(PlanWorld.Canary))));

        Assert.Equal((0, 0, 0), (w.Config.Writes, w.Secrets.ValueReads, w.Secrets.Writes.Count));
        Assert.Single(w.Secrets.Lists);
    }

    [Fact]
    public async Task Equal_plain_value_is_no_change_even_when_the_etag_moved()
    {
        var w = new PlanWorld();
        w.Config.Set(Stage, "orders:Feature", "on");

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Plain("Feature", "on", new(false))));

        Assert.Equal(PlanStatus.NoChange, Assert.Single(check.Rows).Status);
        Assert.Empty(check.Plan.Changes);
        Assert.True(check.CanApply);
    }

    [Fact]
    public async Task A_delete_of_a_key_that_is_gone_is_no_change()
    {
        var w = new PlanWorld();

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Delete("Old", new(true, "etag-1"))));

        Assert.Equal(PlanStatus.NoChange, Assert.Single(check.Rows).Status);
    }

    [Fact]
    public async Task A_reference_to_the_secret_the_key_already_uses_is_no_change()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Db", Kv, "shared-db");

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Reference("Db", "shared-db")));

        Assert.Equal(PlanStatus.NoChange, Assert.Single(check.Rows).Status);
    }

    [Fact]
    public async Task A_value_for_a_key_that_is_a_reference_in_the_target_is_blocked_and_never_shown()
    {
        var w = new PlanWorld();
        var setting = w.Config.Get(Stage, "orders:Feature") ?? w.Config.SetSecretReference(Stage, "orders:Feature", w.Vault.Add(Kv, "orders--Feature", "x"));

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Plain("Feature", PlanWorld.Canary, At(setting))));

        var row = Assert.Single(check.Rows);
        Assert.Equal((PlanStatus.Blocked, PlanReason.SecretValueInFile, true, null), (row.Status, row.Reason, row.Sensitive, row.Value));
        Assert.DoesNotContain(PlanWorld.Canary, System.Text.Json.JsonSerializer.Serialize(check), StringComparison.Ordinal);
        Assert.Empty(check.Plan.Changes);
    }

    [Fact]
    public async Task A_secret_written_since_the_plan_is_secretUpdated_not_a_second_version()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Feature", Kv, "orders--Feature");
        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Feature"), null));
        await w.Vault.SetAsync(new(Kv), "orders--Feature", "someone else", default);

        var check = await w.CheckAsync(file, PlanWorld.Inputs(("Feature", Typed("new"))));

        var row = Assert.Single(check.Rows);
        Assert.Equal((PlanStatus.Blocked, PlanReason.SecretUpdated), (row.Status, row.Reason));
        Assert.Contains("orders--Feature", row.Message, StringComparison.Ordinal);
        Assert.Empty(check.Plan.Changes);
    }

    [Fact]
    public async Task A_plain_key_changed_since_the_plan_is_stale_and_shows_the_current_value()
    {
        var w = new PlanWorld();
        var before = w.Config.Set(Stage, "orders:Feature", "old");
        var file = FileOf(PlanWorld.Stage, Plain("Feature", "new", At(before)));
        w.Config.Set(Stage, "orders:Feature", "by someone");

        var check = await w.CheckAsync(file);

        var row = Assert.Single(check.Rows);
        Assert.Equal((PlanStatus.Blocked, PlanReason.Stale), (row.Status, row.Reason));
        Assert.Equal(new ComparisonValue(false, "by someone"), row.Current);
        Assert.Equal(new PlanExpected(true, w.Config.Get(Stage, "orders:Feature")!.ETag), row.Now);
        Assert.False(check.CanApply);
    }

    [Fact]
    public async Task A_key_that_appeared_since_the_plan_is_stale()
    {
        var w = new PlanWorld();
        var file = FileOf(PlanWorld.Stage, Plain("Feature", "new", new(false)));
        w.Config.Set(Stage, "orders:Feature", "appeared");

        var check = await w.CheckAsync(file);

        Assert.Equal(PlanReason.Stale, Assert.Single(check.Rows).Reason);
    }

    [Fact]
    public async Task A_key_that_vanished_since_the_plan_is_stale()
    {
        var w = new PlanWorld();
        var setting = w.Config.Set(Stage, "orders:Feature", "x");
        var file = FileOf(PlanWorld.Stage, Plain("Feature", "y", At(setting)));
        await w.ApplyAsync(FileOf(PlanWorld.Stage, Delete("Feature", At(setting))));

        var check = await w.CheckAsync(file);

        Assert.Equal(PlanReason.Stale, Assert.Single(check.Rows).Reason);
    }

    [Fact]
    public async Task A_secret_that_appeared_since_the_plan_is_stale()
    {
        var w = new PlanWorld();
        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Reference(PlanWorld.Key("Db"), "shared-db"));
        w.Vault.Add(Kv, "shared-db", "x");
        file = file with { Changes = [Secret("Db", name: "shared-db", expected: new(false, null, new("shared-db", false)))] };

        var check = await w.CheckAsync(file, PlanWorld.Inputs(("Db", Typed("v"))));

        Assert.Equal((PlanStatus.Blocked, PlanReason.Stale), (check.Rows[0].Status, check.Rows[0].Reason));
    }

    [Fact]
    public async Task In_label_mode_a_key_that_lives_only_unlabeled_is_not_deleted()
    {
        var w = new PlanWorld { Environments = [PlanWorld.LabelStage] };
        w.Config.Set(PlanWorld.SharedStore, "orders:Old", "x");
        var file = FileOf(PlanWorld.LabelStage, Delete("Old", new(false)));

        var check = await w.CheckAsync(file);

        Assert.Equal((PlanStatus.Blocked, PlanReason.OtherLabel), (check.Rows[0].Status, check.Rows[0].Reason));
    }

    [Fact]
    public async Task In_label_mode_a_new_key_gets_the_write_label_and_an_override_warning()
    {
        var w = new PlanWorld { Environments = [PlanWorld.LabelStage] };
        w.Config.Set(PlanWorld.SharedStore, "orders:Feature", "base");
        var file = FileOf(PlanWorld.LabelStage, Plain("Feature", "stage", new(false)));

        var check = await w.CheckAsync(file);

        Assert.Equal(PlanStatus.Ready, check.Rows[0].Status);
        var change = Assert.Single(check.Plan.Changes);
        Assert.Equal((ChangeKind.Add, "stage"), (change.Kind, change.After!.Label));
        Assert.Contains(check.Warnings, x => x.Kind == SyncWarningKind.LabelOverride && x.Key == "Feature");
    }

    [Fact]
    public async Task In_label_mode_the_expected_copy_is_the_one_with_the_label()
    {
        var w = new PlanWorld { Environments = [PlanWorld.LabelStage] };
        w.Config.Set(PlanWorld.SharedStore, "orders:Feature", "base");
        var own = w.Config.Set(PlanWorld.SharedStore, "orders:Feature", "stage", "stage");
        var file = FileOf(PlanWorld.LabelStage, Plain("Feature", "new", At(own)));

        var check = await w.CheckAsync(file);

        Assert.Equal(PlanStatus.Ready, check.Rows[0].Status);
        Assert.Equal("stage", Assert.Single(check.Plan.Changes).Before!.Label);
    }

    [Fact]
    public async Task Without_any_known_vault_a_secret_row_is_blocked_vaultUnknown()
    {
        var w = new PlanWorld(boundVault: false);

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", name: "db")), PlanWorld.Inputs(("Db", Typed("v"))));

        Assert.Equal((PlanStatus.Blocked, PlanReason.VaultUnknown), (check.Rows[0].Status, check.Rows[0].Reason));
    }

    [Fact]
    public async Task A_vault_the_file_names_but_azcfg_would_not_choose_is_a_mismatch()
    {
        var w = new PlanWorld();

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", name: "db", vault: "evil.vault.azure.net")), PlanWorld.Inputs(("Db", Typed("v"))));

        Assert.Equal((PlanStatus.Blocked, PlanReason.VaultMismatch), (check.Rows[0].Status, check.Rows[0].Reason));
    }

    [Fact]
    public async Task A_reference_may_name_a_vault_the_environment_already_uses_but_no_other()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Other", "https://kv-other.vault.azure.net", "x");
        w.Vault.Add("https://kv-other.vault.azure.net", "shared", "v");

        var known = await w.CheckAsync(FileOf(PlanWorld.Stage, Reference("Db", "shared", vault: "kv-other.vault.azure.net")));
        var unknown = await w.CheckAsync(FileOf(PlanWorld.Stage, Reference("Db", "shared", vault: "kv-unknown.vault.azure.net")));

        Assert.Equal(PlanStatus.Ready, known.Rows[0].Status);
        Assert.Equal(PlanReason.VaultMismatch, unknown.Rows[0].Reason);
        Assert.DoesNotContain(w.Secrets.Lists, v => v.Host == "kv-unknown.vault.azure.net");
    }

    [Fact]
    public async Task A_reference_to_a_missing_or_disabled_secret_is_blocked()
    {
        var w = new PlanWorld();
        var disabled = w.Vault.Add(Kv, "off", "v");
        w.Vault.Disable(disabled);

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Reference("A", "gone"), Reference("B", "off"), Reference("C", "off-not")));

        Assert.Equal([PlanReason.SecretNotFound, PlanReason.SecretDisabled, PlanReason.SecretNotFound], check.Rows.Select(r => r.Reason));
        Assert.Equal([false, true, false], check.Rows.Select(r => r.SecretExists));
    }

    [Fact]
    public async Task A_reference_in_a_vault_that_cannot_be_listed_is_not_checked()
    {
        var w = new PlanWorld();
        w.Secrets.ListThrows = true;

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Reference("A", "x")));

        Assert.Equal((PlanStatus.Blocked, PlanReason.SecretNotChecked, null), (check.Rows[0].Status, check.Rows[0].Reason, check.Rows[0].SecretExists));
        Assert.DoesNotContain("CANARY", check.Rows[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_row_that_writes_the_same_secret_is_blocked_duplicateSecret()
    {
        var w = new PlanWorld();
        var file = FileOf(PlanWorld.Stage, Secret("A", name: "same"), Secret("B", name: "same"));

        var check = await w.CheckAsync(file, PlanWorld.Inputs(("A", Typed("1")), ("B", Typed("2"))));

        Assert.Equal([PlanStatus.Ready, PlanStatus.Blocked], check.Rows.Select(r => r.Status));
        Assert.Equal(PlanReason.DuplicateSecret, check.Rows[1].Reason);
    }

    [Fact]
    public async Task A_row_without_a_value_requires_input_until_one_is_typed_or_a_secret_linked()
    {
        var w = new PlanWorld();
        w.Vault.Add(Kv, "existing", "v");
        var file = FileOf(PlanWorld.Stage, Plain("Feature", null), Secret("Db", name: "db"), Secret("Key", name: "key"));

        var open = await w.CheckAsync(file);
        var done = await w.CheckAsync(file, PlanWorld.Inputs(("Feature", Typed("on")), ("Db", Typed(PlanWorld.Canary)), ("Key", new PlanInput.Link("existing"))));

        Assert.Equal([PlanStatus.RequiresInput, PlanStatus.RequiresInput, PlanStatus.RequiresInput], open.Rows.Select(r => r.Status));
        Assert.Equal([PlanStatus.Ready, PlanStatus.Ready, PlanStatus.Ready], done.Rows.Select(r => r.Status));
        Assert.Equal(SecretAction.NewSecret, done.Rows[1].SecretAction);
        Assert.Equal((SecretAction.LinkExisting, "existing"), (done.Rows[2].SecretAction, done.Rows[2].SecretName));
        Assert.DoesNotContain(PlanWorld.Canary, System.Text.Json.JsonSerializer.Serialize(done), StringComparison.Ordinal);
        Assert.False(open.CanApply);
    }

    [Fact]
    public async Task A_secret_like_key_may_be_kept_plain_only_when_it_is_so_by_name()
    {
        var w = new PlanWorld();
        var file = FileOf(PlanWorld.Stage, Plain("Auth:TokenLifetime", null), Secret("Db", name: "db"));

        var plain = await w.CheckAsync(file.With(0), PlanWorld.Inputs(("Auth:TokenLifetime", Typed("3600", keepPlain: true))));
        var refused = await Assert.ThrowsAsync<ArgumentException>(() => w.CheckAsync(file.With(1), PlanWorld.Inputs(("Db", Typed("x", keepPlain: true)))));

        Assert.True(plain.Rows[0].CanKeepPlain);
        Assert.Equal((PlanStatus.Ready, "3600"), (plain.Rows[0].Status, plain.Rows[0].Value));
        Assert.IsType<ConfigValue.Plain>(plain.Plan.Changes[0].After!.Value);
        Assert.Contains("'Db'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_input_is_an_argument_error_naming_the_key()
    {
        var w = new PlanWorld();
        w.Config.Set(Stage, "orders:Old", "x");
        var file = FileOf(PlanWorld.Stage, Plain("Feature", "on"), Delete("Old", new(true, w.Config.Get(Stage, "orders:Old")!.ETag)));

        var unknown = await Assert.ThrowsAsync<ArgumentException>(() => w.CheckAsync(file, PlanWorld.Inputs(("Nope", Typed("x")))));
        var delete = await Assert.ThrowsAsync<ArgumentException>(() => w.CheckAsync(file, PlanWorld.Inputs(("Old", Typed("x")))));
        var link = await Assert.ThrowsAsync<ArgumentException>(() => w.CheckAsync(file, PlanWorld.Inputs(("Feature", new PlanInput.Link("db")))));
        var value = await Assert.ThrowsAsync<ArgumentException>(() => w.CheckAsync(file, PlanWorld.Inputs(("Feature", Typed("other")))));
        var uri = await Assert.ThrowsAsync<ArgumentException>(() => w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db")), PlanWorld.Inputs(("Db", new PlanInput.Link("https://kv/secrets/x")))));

        Assert.All(new[] { (unknown, "Nope"), (delete, "Old"), (link, "Feature"), (value, "Feature"), (uri, "Db") }, x => Assert.Contains($"'{x.Item2}'", x.Item1.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_existing_secret_warns_whatever_the_file_says_about_it()
    {
        var w = new PlanWorld();
        w.Vault.Add(Kv, "db", "v");
        var seen = (await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", name: "db")), null)).Rows[0].Now;
        var typed = PlanWorld.Inputs(("Db", Typed("n")));

        var unseen = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", name: "db")), typed);
        var known = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", seen, "db")), typed);

        Assert.Contains(unseen.Warnings, x => x.Kind == SyncWarningKind.SecretExists && x.Key == "Db");
        Assert.Equal(SecretAction.NewVersion, unseen.Rows[0].SecretAction);
        Assert.Contains(known.Warnings, x => x.Kind == SyncWarningKind.SecretExists && x.Key == "Db");
        Assert.Equal(PlanStatus.Ready, known.Rows[0].Status);
    }

    [Fact]
    public async Task A_vault_that_cannot_be_listed_gives_the_existing_secret_warning_and_unknown_state()
    {
        var w = new PlanWorld();
        w.Secrets.ListThrows = true;

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", name: "db")), PlanWorld.Inputs(("Db", Typed("n"))));

        Assert.Equal((PlanStatus.Ready, null), (check.Rows[0].Status, check.Rows[0].SecretExists));
        Assert.Contains(check.Warnings, x => x.Kind == SyncWarningKind.SecretExists);
        Assert.Equal(new PlanExpectedSecret("db", null), check.Rows[0].Now.Secret);
    }

    [Fact]
    public async Task A_secret_without_a_time_is_unknown_and_not_compared()
    {
        var w = new PlanWorld();
        w.Vault.Add(Kv, "db", "v");
        var expected = new PlanExpected(false, null, new("db", true, null));

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", expected, "db")), PlanWorld.Inputs(("Db", Typed("n"))));

        Assert.Equal(PlanStatus.Ready, check.Rows[0].Status);
        Assert.Contains(check.Warnings, x => x.Kind == SyncWarningKind.SecretExists);
    }

    [Fact]
    public async Task Other_keys_that_use_the_secret_are_warned_about()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Other", Kv, "db");

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Secret("Db", name: "db")), PlanWorld.Inputs(("Db", Typed("n"))));

        Assert.Contains(check.Warnings, x => x.Kind == SyncWarningKind.SecretShared);
    }

    [Fact]
    public async Task Replacing_a_plain_value_with_a_reference_warns()
    {
        var w = new PlanWorld();
        var plain = w.Config.Set(Stage, "orders:Db", "plain");
        w.Vault.Add(Kv, "shared-db", "v");

        var check = await w.CheckAsync(FileOf(PlanWorld.Stage, Reference("Db", "shared-db", At(plain))));

        Assert.Equal(PlanStatus.Ready, check.Rows[0].Status);
        Assert.Contains(check.Warnings, x => x.Kind == SyncWarningKind.PlainValueReplaced && x.Key == "Db");
        Assert.Equal(check.Warnings, check.Plan.Warnings);
    }

    [Fact]
    public async Task A_changed_source_is_a_warning_not_a_blocker()
    {
        var w = new PlanWorld();
        w.Config.Set(PlanWorld.DevStore, "orders:Feature", "dev");
        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);
        w.Config.Set(PlanWorld.DevStore, "orders:Feature", "changed in dev");

        var check = await w.CheckAsync(file);

        Assert.Equal(PlanStatus.Ready, check.Rows[0].Status);
        Assert.Contains(check.Warnings, x => x.Kind == SyncWarningKind.SourceChanged && x.Key == "Feature");
    }

    [Fact]
    public async Task A_source_that_is_missing_or_unreadable_is_a_warning_too()
    {
        var w = new PlanWorld();
        w.Config.Set(PlanWorld.DevStore, "orders:Feature", "dev");
        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);

        w.Environments = [PlanWorld.Stage];
        var missing = await w.CheckAsync(file);
        w.Environments = [PlanWorld.Dev, PlanWorld.Stage];
        var broken = await w.Service.CheckAsync(w.Binding, w.Environments, file, null, default);
        var unreadable = await w.ServiceOver(new FailingRead(w.Config, PlanWorld.DevStore)).CheckAsync(w.Binding, w.Environments, file, null, default);

        Assert.Contains(missing.Warnings, x => x.Kind == SyncWarningKind.SourceChanged && x.Key == "");
        Assert.DoesNotContain(broken.Warnings, x => x.Kind == SyncWarningKind.SourceChanged);
        Assert.Contains(unreadable.Warnings, x => x.Kind == SyncWarningKind.SourceChanged && x.Message.Contains("could not be read", StringComparison.Ordinal));
        Assert.DoesNotContain("CANARY", unreadable.Warnings.Single(x => x.Kind == SyncWarningKind.SourceChanged).Message, StringComparison.Ordinal);
        Assert.Equal(PlanStatus.Ready, unreadable.Rows[0].Status);
    }

    [Fact]
    public async Task Every_row_message_is_a_plain_sentence_without_a_value()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Feature", Kv, "orders--Feature", PlanWorld.Canary);
        var file = FileOf(PlanWorld.Stage, Plain("Feature", PlanWorld.Canary), Plain("Auth:TokenLifetime", null), Reference("X", "gone"), Delete("Old", new(true, "e")));

        var check = await w.CheckAsync(file);

        Assert.All(check.Rows.Where(r => r.Message is not null), r =>
        {
            Assert.DoesNotContain(PlanWorld.Canary, r.Message, StringComparison.Ordinal);
            Assert.EndsWith(".", r.Message, StringComparison.Ordinal);
        });
    }
}

internal static class PlanFileTestExtensions
{
    /// <summary>The file with only its row <paramref name="index"/>.</summary>
    public static PlanFile With(this PlanFile file, int index) => file with { Changes = [file.Changes[index]] };
}
