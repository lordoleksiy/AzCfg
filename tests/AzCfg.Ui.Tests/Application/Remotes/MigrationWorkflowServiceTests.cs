using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Remotes;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Application.Remotes;

public sealed class MigrationWorkflowServiceTests
{
    private static RemoteWorld Seeded(bool isProtected = false)
    {
        var w = new RemoteWorld(isProtected);
        var bus = w.World.Secrets.Add(RemoteWorld.Vault, "orders--Bus", "AZCFG-TEST-SECRET-7f3a");
        w.SeedAppConfig("orders:Db:Host", "db1");
        w.SeedAppConfig("orders:Retry", "3");
        w.SeedApp(w.OrdersApp, new Dictionary<string, string>
        {
            ["WEBSITE_RUN_FROM_PACKAGE"] = "1",
            ["Db__Host"] = "db1",
            ["Retry"] = "5",
            ["Orders__Max"] = "10",
            ["Shared__Region"] = "weu",
            ["Bus"] = $"@Microsoft.KeyVault(SecretUri={bus})",
        });
        w.SeedApp(w.BillingApp, new Dictionary<string, string> { ["Shared__Region"] = "weu" });
        return w;
    }

    [Fact]
    public async Task LoadAsync_ClassifiesWorkspaceApps_RowsPlainValuesAndSecretNames()
    {
        var w = Seeded();

        var view = await w.Migration.LoadAsync([w.Orders, w.Billing], w.Env, w.Ct);

        Assert.Equal("dev", view.Environment.Name);
        Assert.Contains(MigrationPlanner.KeepHint, view.Hints);
        Assert.Equal(["Db:Host"], view.Group(MigrationClassification.AlreadyThere).Select(r => r.Key));
        var drift = Assert.Single(view.Group(MigrationClassification.Drift));
        Assert.Equal(("Retry", "5", "3"), (drift.Key, drift.Value, drift.AppConfigurationValue));
        Assert.Equal(["Shared:Region", "Shared:Region"], view.Group(MigrationClassification.GlobalCandidate).Select(r => r.Key));
        var move = view.Group(MigrationClassification.MoveToService);
        Assert.Equal(["Bus", "Orders:Max"], move.Select(r => r.Key));
        var secret = move[0];
        Assert.Equal((null, "orders--Bus", true), (secret.Value, secret.SecretName, secret.IsSecret));
        Assert.DoesNotContain(view.Rows, r => r.Key.StartsWith("WEBSITE_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PreviewCopyAsync_SelectedKeysOnly_IntoServiceScope()
    {
        var w = Seeded();

        var preview = await w.Migration.PreviewCopyAsync(w.Orders, w.AppEnv(w.Orders), w.Env, ["Orders:Max"], global: false, w.Ct);

        Assert.Equal(PushOrigin.Migration, preview.Origin);
        Assert.Null(preview.Environment.Remote);
        var row = Assert.Single(preview.Changes);
        Assert.Equal(("Orders:Max", ChangeKind.Add, ConfigScope.Service, "10"), (row.Key, row.Kind, row.Scope, row.After));
    }

    [Fact]
    public async Task PreviewCopyAsync_Global_TouchesGlobalAndNeedsConfirmation()
    {
        var w = Seeded();

        var preview = await w.Migration.PreviewCopyAsync(w.Orders, w.AppEnv(w.Orders), w.Env, ["Shared:Region"], global: true, w.Ct);

        var row = Assert.Single(preview.Changes);
        Assert.Equal(("Shared:Region", ConfigScope.Global), (row.Key, row.Scope));
        Assert.True(preview.Plan.TouchesGlobal);
        Assert.Contains(ApplyBlock.GlobalNotConfirmed, w.Workflow.Check(preview, new ApplyConfirmation(null, false)));
    }

    [Fact]
    public async Task PreviewCopyAsync_ApplyWritesAppConfigurationOnly()
    {
        var w = Seeded();
        var preview = await w.Migration.PreviewCopyAsync(w.Orders, w.AppEnv(w.Orders), w.Env, ["Orders:Max"], global: false, w.Ct);

        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct);

        Assert.Equal("10", w.World.AppConfig.Get(RemoteWorld.Store, "orders:Orders:Max")?.Text);
        Assert.True(w.AppSettings(w.OrdersApp).ContainsKey("Orders__Max"));
    }

    [Fact]
    public async Task PreviewCopyAsync_KeyVaultReference_CopiedAsSameReferenceWithoutValue()
    {
        var w = Seeded();
        var preview = await w.Migration.PreviewCopyAsync(w.Orders, w.AppEnv(w.Orders), w.Env, ["Bus"], global: false, w.Ct);

        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct);

        var row = Assert.Single(preview.Changes);
        Assert.Equal(("Bus", ChangeKind.Add, true, null), (row.Key, row.Kind, row.IsSecret, row.After));
        var reference = w.AppSettings(w.OrdersApp)["Bus"].Replace("@Microsoft.KeyVault(SecretUri=", "", StringComparison.Ordinal).TrimEnd(')');
        Assert.Equal(new ConfigValue.KeyVaultRef(new Uri(reference)), w.World.AppConfig.Get(RemoteWorld.Store, "orders:Bus")?.Value);
    }

    [Fact]
    public async Task PreviewCopyAsync_EnvironmentsTheWrongWayRound_Throws()
    {
        var w = Seeded();

        await Assert.ThrowsAsync<ArgumentException>(() => w.Migration.PreviewCopyAsync(w.Orders, w.Env, w.Env, ["Orders:Max"], false, w.Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => w.Migration.PreviewCopyAsync(w.Orders, w.AppEnv(w.Orders), w.AppEnv(w.Orders), ["Orders:Max"], false, w.Ct));
    }

    [Fact]
    public async Task PreviewRemoveAsync_OnlyAlreadyThere_RestartWarning_ApplyDeletesFromApp()
    {
        var w = Seeded();

        var preview = await w.Migration.PreviewRemoveAsync(w.Orders, w.AppEnv(w.Orders), w.Env, null, w.Ct);
        await w.Workflow.ApplyAsync(preview, new ApplyConfirmation(null, false), w.Ct);

        Assert.Equal(PushOrigin.Migration, preview.Origin);
        Assert.Equal("dev@func", preview.Environment.DisplayName);
        var row = Assert.Single(preview.Changes);
        Assert.Equal(("Db:Host", ChangeKind.Delete), (row.Key, row.Kind));
        Assert.Contains(preview.Warnings, x => x.Kind == SyncWarningKind.RestartsApp);
        var settings = w.AppSettings(w.OrdersApp);
        Assert.False(settings.ContainsKey("Db__Host"));
        Assert.True(settings.ContainsKey("WEBSITE_RUN_FROM_PACKAGE"));
    }

    [Fact]
    public async Task PreviewRemoveAsync_Protected_NeedsTypedName()
    {
        var w = Seeded(isProtected: true);

        var preview = await w.Migration.PreviewRemoveAsync(w.Orders, w.AppEnv(w.Orders), w.Env, ["Db:*"], w.Ct);

        Assert.Contains(ApplyBlock.EnvironmentNotConfirmed, w.Workflow.Check(preview, new ApplyConfirmation(null, false)));
        Assert.DoesNotContain(ApplyBlock.EnvironmentNotConfirmed, w.Workflow.Check(preview, new ApplyConfirmation("dev", false)));
    }
}
