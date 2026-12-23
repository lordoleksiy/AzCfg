using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.Tests.Plans;

/// <summary>Making a plan file (ADR 0024 D5).</summary>
public sealed class PlanFileCreateTests
{
    private const string Stage = PlanWorld.StageStore;
    private const string Dev = PlanWorld.DevStore;

    [Fact]
    public async Task Transfer_takes_the_missing_service_keys_sorted_with_source_etag_and_status()
    {
        var w = new PlanWorld();
        var src = w.Config.Set(Dev, "orders:Zeta", "z");
        w.Config.Set(Dev, "orders:Alpha", "a");
        w.Config.Set(Dev, "orders:Kept", "same");
        w.Config.Set(Stage, "orders:Kept", "same");
        w.AddSecretKey(Dev, "orders:Auth:Jwt:SigningKey", PlanWorld.DevKv, "orders--Auth--Jwt--SigningKey");
        w.Config.Set(Dev, "global:Region", "weu");

        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);

        Assert.Equal(["Alpha", "Auth:Jwt:SigningKey", "Zeta"], file.Changes.Select(r => r.Key));
        Assert.Equal("orders", file.Service);
        Assert.Equal(new("dev", new(Dev)), file.Source);
        Assert.Equal(new("stage", new(Stage)), file.Target);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero), file.CreatedAt);
        var zeta = file.Changes.Single(r => r.Key == "Zeta");
        Assert.Equal(("z", src.ETag, PlanStatus.Ready, false), (zeta.Value, zeta.SourceETag, zeta.Status, zeta.Sensitive));
        Assert.Equal(new PlanExpected(false), zeta.Expected);
        var secret = file.Changes.Single(r => r.Key == "Auth:Jwt:SigningKey");
        Assert.True(secret.Sensitive);
        Assert.Null(secret.Value);
        Assert.Equal("orders--Auth--Jwt--SigningKey", secret.SecretName);
        Assert.Equal("kv-stage.vault.azure.net", secret.Vault);
        Assert.Equal(PlanStatus.RequiresInput, secret.Status);
        Assert.Equal(new PlanExpected(false, null, new("orders--Auth--Jwt--SigningKey", false)), secret.Expected);
        Assert.DoesNotContain(PlanWorld.Canary, PlanFileSerializer.Write(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Transfer_with_changed_and_global_takes_what_promote_takes()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:Diff", "dev");
        var target = w.Config.Set(Stage, "orders:Diff", "stage");
        w.Config.Set(Dev, "global:Region", "weu");
        w.Config.Set(Dev, "global:Overridden", "g");
        w.Config.Set(Dev, "orders:Overridden", "s");

        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage, new(IncludeChanged: true, IncludeGlobal: true));

        Assert.Equal([("Region", ConfigScope.Global), ("Diff", ConfigScope.Service), ("Overridden", ConfigScope.Service)], file.Changes.Select(r => (r.Key, r.Scope)));
        var diff = file.Changes.Single(r => r.Key == "Diff");
        Assert.Equal(new PlanExpected(true, target.ETag), diff.Expected);
        Assert.Equal("dev", diff.Value);
    }

    [Fact]
    public async Task Transfer_keys_narrow_the_selection()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:A:One", "1");
        w.Config.Set(Dev, "orders:B:Two", "2");

        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage, keys: ["A:*"]);

        Assert.Equal(["A:One"], file.Changes.Select(r => r.Key));
    }

    [Fact]
    public async Task Transfer_of_a_plain_value_under_a_secret_like_key_leaves_the_value_to_the_person()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:Auth:TokenLifetime", "3600");

        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);

        var row = Assert.Single(file.Changes);
        Assert.False(row.Sensitive);
        Assert.Null(row.Value);
        Assert.Equal(PlanStatus.RequiresInput, row.Status);
        Assert.DoesNotContain("3600", PlanFileSerializer.Write(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Transfer_of_a_plain_value_onto_a_key_that_is_a_reference_in_the_target_is_a_secret_row()
    {
        var w = new PlanWorld();
        w.Config.Set(Dev, "orders:Feature", "x");
        w.AddSecretKey(Stage, "orders:Feature", PlanWorld.StageKv, "orders--Feature");

        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage, new(IncludeChanged: true));

        var row = Assert.Single(file.Changes);
        Assert.True(row.Sensitive);
        Assert.Null(row.Value);
        Assert.Equal("orders--Feature", row.SecretName);
    }

    [Fact]
    public async Task Transfer_refuses_a_remote_environment()
    {
        var w = new PlanWorld();
        var remote = PlanWorld.Stage with { Remote = new BoundRemote("app", new(RemoteKind.AppServiceSettings, "/subscriptions/s/app")) };

        await Assert.ThrowsAsync<InvalidOperationException>(() => w.TransferAsync(PlanWorld.Dev, remote));
        await Assert.ThrowsAsync<InvalidOperationException>(() => w.TransferAsync(remote, PlanWorld.Stage));
    }

    [Fact]
    public async Task Edit_makes_set_delete_and_reference_rows_without_a_source()
    {
        var w = new PlanWorld();
        var old = w.Config.Set(Stage, "orders:Old", "x");
        w.Config.Set(Stage, "orders:Same", "v");

        var file = await w.EditAsync(PlanWorld.Stage,
            new PlanEdit.Set(PlanWorld.Key("Feature:On"), "true"),
            new PlanEdit.Delete(PlanWorld.Key("Old")),
            new PlanEdit.Reference(PlanWorld.Key("Db:Password"), "shared-db"),
            new PlanEdit.Set(PlanWorld.Key("Auth:TokenLifetime"), "3600"),
            new PlanEdit.Set(PlanWorld.Key("Later"), null));

        Assert.Null(file.Source);
        Assert.Equal(new("stage", new(Stage)), file.Target);
        var rows = file.Changes.ToDictionary(r => r.Key);
        Assert.Equal(("true", PlanStatus.Ready), (rows["Feature:On"].Value, rows["Feature:On"].Status));
        Assert.Equal((PlanOperation.Delete, old.ETag, PlanStatus.Ready), (rows["Old"].Operation, rows["Old"].Expected.ETag, rows["Old"].Status));
        Assert.Equal((PlanOperation.Reference, "shared-db"), (rows["Db:Password"].Operation, rows["Db:Password"].SecretName));
        Assert.Equal((null, PlanStatus.RequiresInput), (rows["Auth:TokenLifetime"].Value, rows["Auth:TokenLifetime"].Status));
        Assert.Equal((null, PlanStatus.RequiresInput), (rows["Later"].Value, rows["Later"].Status));
        Assert.DoesNotContain("3600", PlanFileSerializer.Write(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_drops_a_value_given_for_a_key_that_is_a_secret_in_the_target()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Stage, "orders:Feature", PlanWorld.StageKv, "orders--Feature");

        var file = await w.EditAsync(PlanWorld.Stage, new PlanEdit.Set(PlanWorld.Key("Feature"), PlanWorld.Canary));

        var row = Assert.Single(file.Changes);
        Assert.True(row.Sensitive);
        Assert.Null(row.Value);
        Assert.Equal(PlanStatus.RequiresInput, row.Status);
        Assert.DoesNotContain(PlanWorld.Canary, PlanFileSerializer.Write(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_refuses_a_row_twice_and_a_secret_name_that_is_a_uri()
    {
        var w = new PlanWorld();

        await Assert.ThrowsAsync<ArgumentException>(() => w.EditAsync(PlanWorld.Stage, new PlanEdit.Delete(PlanWorld.Key("A")), new PlanEdit.Set(PlanWorld.Key("A"), "1")));
        var e = await Assert.ThrowsAsync<ArgumentException>(() => w.EditAsync(PlanWorld.Stage, new PlanEdit.Reference(PlanWorld.Key("A"), "https://kv.vault.azure.net/secrets/x")));
        Assert.Contains("'A'", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_created_file_survives_the_serializer_and_lists_each_vault_once()
    {
        var w = new PlanWorld();
        w.AddSecretKey(Dev, "orders:S1", PlanWorld.DevKv, "orders--S1");
        w.AddSecretKey(Dev, "orders:S2", PlanWorld.DevKv, "orders--S2");

        var file = await w.TransferAsync(PlanWorld.Dev, PlanWorld.Stage);

        Assert.Equal(2, PlanWorld.Reread(file).Changes.Count);
        Assert.Single(w.Secrets.Lists);
        Assert.Equal(0, w.Secrets.ValueReads);
    }
}
