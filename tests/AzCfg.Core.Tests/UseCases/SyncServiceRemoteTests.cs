using System.Text.Json.Nodes;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

public sealed class SyncServiceRemoteTests
{
    private const string Id = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri Vault = new("https://vault.vault.azure.net/");
    private static readonly RemoteLocation Location = new(RemoteKind.AppServiceSettings, Id);
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static readonly ConfigEnvironment Plainenv = new("dev", new Uri("https://dev.azconfig.io"), "Development", false, "Development");
    private static readonly ConfigEnvironment Env = Plainenv with { Remote = new BoundRemote("api", Location) };

    private static ProjectBinding Binding(string? active = "dev") =>
        new("/repo", "orders", Target, Target, new Dictionary<string, Uri> { ["dev"] = Vault }, active);

    private sealed record Setup(SyncService Service, FakeAppSettingsStore Settings, FakeUserStateStore State, FakeSecretStore Secrets, FakeLocalTarget Local, FakeConfigStore Store);

    private static Setup Create(Dictionary<string, string> settings, ConfigEntry[]? appConfig = null, LocalValue[]? local = null)
    {
        var settingsStore = new FakeAppSettingsStore();
        settingsStore.Set(Id, null, settings);
        var store = new FakeConfigStore([], new() { ["dev"] = appConfig ?? [] });
        var secrets = new FakeSecretStore(new() { [new($"{Vault}secrets/Db--Pwd/v2")] = "s3cret" });
        var state = new FakeUserStateStore();
        var target = new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) { Contents = local ?? [] };
        var service = new SyncService(store, secrets, state, new HmacSecretFingerprinter(new byte[32]), [target], [new AppServiceSettingsProvider(settingsStore)]);
        return new(service, settingsStore, state, secrets, target, store);
    }

    [Fact]
    public async Task PlanAndApply_EditedJson_WritesAppSettings_WarnsRestart_AndSnapshotsByDisplayName()
    {
        var s = Create(new() { ["A__B"] = "1", ["WEBSITE_X"] = "w" });

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"A":{"B":"2"},"New":"n"}"""), Ct);

        Assert.Equal(["A:B", "New"], plan.Changes.Select(c => c.After!.Key).Order().ToArray());
        Assert.All(plan.Changes, c => Assert.Null(c.After!.Label));
        Assert.Contains(plan.Warnings, w => w.Kind == SyncWarningKind.RestartsApp);
        Assert.Equal("dev@api", plan.Environment.DisplayName);

        var result = await s.Service.ApplyAsync(plan, new(), Ct);

        Assert.Equal(2, result.Applied);
        Assert.Equal("2", s.Settings.Get(Id)["A__B"]);
        Assert.Equal("n", s.Settings.Get(Id)["New"]);
        Assert.Equal("w", s.Settings.Get(Id)["WEBSITE_X"]);
        Assert.Equal("dev@api", s.State.SavedSnapshot!.Value.Environment);
        Assert.Null(s.Store.Applied);
    }

    [Fact]
    public async Task Plan_NoChanges_HasNoRestartWarning()
    {
        var s = Create(new() { ["A"] = "1" });

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"A":"1"}"""), Ct);

        Assert.Empty(plan.Changes);
        Assert.DoesNotContain(plan.Warnings, w => w.Kind == SyncWarningKind.RestartsApp);
    }

    [Fact]
    public async Task Apply_RemoteChangedSincePlan_FailsKeyWithoutWriting()
    {
        var s = Create(new() { ["A"] = "1" });
        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"A":"2"}"""), Ct);
        s.Settings.Set(Id, null, new Dictionary<string, string> { ["A"] = "changed" });

        var result = await s.Service.ApplyAsync(plan, new(), Ct);

        Assert.Equal(["A"], result.Failed);
        Assert.Equal("changed", s.Settings.Get(Id)["A"]);
        Assert.Null(s.State.SavedSnapshot);
    }

    [Fact]
    public async Task Plan_GlobalLocalKey_IsBlockedByGuard()
    {
        var s = Create([], local: [new LocalValue("G", "1", ConfigScope.Global)]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.True(plan.TouchesGlobal);
        Assert.Equal([ApplyBlocker.GlobalNotSupportedByRemote], ApplyGuard.Check(plan, new(ConfirmGlobal: true)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Service.ApplyAsync(plan, new(ConfirmGlobal: true), Ct));
        Assert.DoesNotContain(s.Settings.Calls, c => c.StartsWith("replace", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_NewSecret_IsCreatedInKeyVaultAndWrittenAsReference()
    {
        var s = Create([]);
        s.Secrets.ExistsByDefault = false;
        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"Db":{"Pwd":{"@kv":"Db--Pwd","value":"s3cret"}}}"""), Ct);

        await s.Service.ApplyAsync(plan, new(), Ct);

        Assert.Single(s.Secrets.Sets);
        var written = s.Settings.Get(Id)["Db__Pwd"];
        Assert.StartsWith("@Microsoft.KeyVault(SecretUri=https://vault.vault.azure.net/secrets/Db--Pwd", written, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pull_FromRemote_WritesValuesAndSnapshotsByDisplayName()
    {
        var s = Create(new() { ["A__B"] = "1" });

        var result = await s.Service.PullAsync(Binding(null), Env, null, false, Ct);

        Assert.False(result.Blocked);
        Assert.Equal("1", Assert.Single(s.Local.Writes.Single().Values).Value);
        Assert.Equal("dev@api", s.State.SavedSnapshot!.Value.Environment);
        Assert.Equal("dev", s.State.Binding!.ActiveEnvironment);
    }

    [Fact]
    public async Task Status_RemoteEnvironment_ComparesPlainNameWithActive()
    {
        var s = Create(new() { ["A"] = "1" });

        var summary = await s.Service.StatusAsync(Binding("dev"), Env, Ct);

        Assert.True(summary.IsActive);
    }

    [Fact]
    public async Task ExportPromoteJson_FromRemoteToAppConfiguration_ListsMissingKeys()
    {
        var s = Create(new() { ["A__B"] = "1", ["Have"] = "x", ["WEBSITE_X"] = "w" }, [new("Have", ConfigScope.Service, new ConfigValue.Plain("y"))]);

        var json = await s.Service.ExportPromoteJsonAsync(Binding(), Env, Plainenv, Ct);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"A":{"B":"1"}}"""), JsonNode.Parse(json)));
    }

    [Fact]
    public async Task Remote_WithoutRegisteredProvider_Throws()
    {
        var service = new SyncService(new FakeConfigStore([], []), new FakeSecretStore([]), new FakeUserStateStore(), new HmacSecretFingerprinter(new byte[32]), []);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportJsonAsync(Binding(), Env, Ct));
    }
}
