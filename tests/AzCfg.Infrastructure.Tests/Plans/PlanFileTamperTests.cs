using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.Tests.Plans;

/// <summary>The file is input, not authority (ADR 0024 D2): what a hand-edited file cannot do.</summary>
public sealed class PlanFileTamperTests
{
    private const string Stage = PlanWorld.StageStore;
    private const string Kv = PlanWorld.StageKv;

    private static string Text(PlanFile file) => PlanFileSerializer.Write(file);

    private static PlanFile Edited(string json, string from, string to)
    {
        var edited = json.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(json, edited);
        return PlanFileSerializer.Read(edited);
    }

    [Fact]
    public async Task A_status_of_ready_in_the_file_is_ignored()
    {
        var w = new PlanWorld();
        var setting = w.Config.Set(Stage, "orders:Feature", "old");
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)),
            [new("Feature", ConfigScope.Service, PlanOperation.Set, new(true, setting.ETag)) { Value = "new", Status = PlanStatus.Ready }]);
        var json = Text(file);
        w.Config.Set(Stage, "orders:Feature", "changed");

        var result = await w.ApplyAsync(PlanFileSerializer.Read(json));

        Assert.Null(result.Result);
        Assert.Equal(PlanReason.Stale, result.Check.Rows[0].Reason);
        Assert.Equal("changed", w.Text(Stage, "orders:Feature"));
    }

    [Fact]
    public async Task Sensitive_false_cannot_turn_a_secret_like_key_into_a_plain_value()
    {
        var w = new PlanWorld();
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)),
            [new("Db:Password", ConfigScope.Service, PlanOperation.Set, new(false)) { Sensitive = false }]);

        var check = await w.CheckAsync(PlanWorld.Reread(file), PlanWorld.Inputs(("Db:Password", new PlanInput.Value(new("typed")))));

        Assert.True(check.Rows[0].Sensitive);
        Assert.Equal(ChangeKind.CreateSecret, Assert.Single(check.Plan.Changes).Kind);
    }

    [Fact]
    public async Task Sensitive_false_cannot_turn_a_reference_into_a_plain_value()
    {
        var w = new PlanWorld();
        var reference = w.Config.SetSecretReference(Stage, "orders:Feature", w.Vault.Add(Kv, "orders--Feature", "x"));
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)),
            [new("Feature", ConfigScope.Service, PlanOperation.Set, new(true, reference.ETag)) { Sensitive = false }]);

        var check = await w.CheckAsync(PlanWorld.Reread(file), PlanWorld.Inputs(("Feature", new PlanInput.Value(new("typed")))));

        Assert.True(check.Rows[0].Sensitive);
        Assert.Equal(ChangeKind.CreateSecret, Assert.Single(check.Plan.Changes).Kind);
    }

    [Fact]
    public void A_secret_value_in_the_file_is_refused_by_the_reader_without_echoing_it()
    {
        var json = Text(new PlanFile(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero), "orders", null, new("stage", new(Stage)),
            [new("Auth:Key", ConfigScope.Service, PlanOperation.Set, new(false)) { Sensitive = true }]))
            .Replace("\"value\": null", $"\"value\": \"{PlanWorld.Canary}\"", StringComparison.Ordinal);

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.DoesNotContain(PlanWorld.Canary, e.Message, StringComparison.Ordinal);
        Assert.Contains("Auth:Key", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_store_is_refused_before_anything_is_read_or_written()
    {
        var w = new PlanWorld();
        var json = Text(await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Feature"), "on")));
        var file = Edited(json, Stage, PlanWorld.ProdStore);

        var writes = w.Config.Writes;

        var e = await Assert.ThrowsAsync<PlanFileException>(() => w.ApplyAsync(file));

        Assert.Contains("appcs-prod", e.Message, StringComparison.Ordinal);
        Assert.Equal(writes, w.Config.Writes);
    }

    [Fact]
    public async Task Another_label_is_refused()
    {
        var w = new PlanWorld { Environments = [PlanWorld.LabelStage] };
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(PlanWorld.SharedStore), "prod"), []);

        await Assert.ThrowsAsync<PlanFileException>(() => w.CheckAsync(file));
        await Assert.ThrowsAsync<PlanFileException>(() => w.CheckAsync(file with { Target = file.Target with { Label = null } }));
    }

    [Fact]
    public async Task Another_service_or_an_unknown_environment_is_refused()
    {
        var w = new PlanWorld();
        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Feature"), "on"));

        await Assert.ThrowsAsync<PlanFileException>(() => w.CheckAsync(file with { Service = "billing" }));
        await Assert.ThrowsAsync<PlanFileException>(() => w.CheckAsync(file with { Target = file.Target with { Environment = "qa" } }));
    }

    [Fact]
    public void An_unknown_version_is_refused()
    {
        Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read("{\"version\": 2}"));
    }

    [Fact]
    public async Task A_vault_other_than_the_one_azcfg_resolves_blocks_the_row_and_writes_nothing()
    {
        var w = new PlanWorld();
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)),
            [new("Auth:Key", ConfigScope.Service, PlanOperation.Set, new(false)) { Sensitive = true, Vault = "attacker.vault.azure.net", SecretName = "k" }]);

        var result = await w.ApplyAsync(PlanWorld.Reread(file), inputs: PlanWorld.Inputs(("Auth:Key", new PlanInput.Value(new(PlanWorld.Canary)))));

        Assert.Null(result.Result);
        Assert.Equal(PlanReason.VaultMismatch, result.Check.Rows[0].Reason);
        Assert.Empty(w.Secrets.Writes);
        Assert.DoesNotContain(PlanWorld.Canary, System.Text.Json.JsonSerializer.Serialize(result.Check), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_remote_environment_is_not_supported()
    {
        var w = new PlanWorld();
        var remote = PlanWorld.Stage with { Remote = new BoundRemote("app", new(RemoteKind.AppServiceSettings, "/subscriptions/s/app")) };
        w.Environments = [remote];
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)), []);

        await Assert.ThrowsAsync<InvalidOperationException>(() => w.CheckAsync(file));
        await Assert.ThrowsAsync<InvalidOperationException>(() => w.ApplyAsync(file));
    }

    [Fact]
    public async Task An_edited_in_memory_file_is_validated_like_a_read_one()
    {
        var w = new PlanWorld();
        var row = new PlanFileRow("A", ConfigScope.Service, PlanOperation.Set, new(true, null)) { Value = "x" };
        var file = new PlanFile(w.Time.Now, "orders", null, new("stage", new(Stage)), [row, row]);

        await Assert.ThrowsAsync<PlanFileException>(() => w.CheckAsync(file with { Changes = [row] }));
        await Assert.ThrowsAsync<PlanFileException>(() => w.CheckAsync(file));
    }
}
