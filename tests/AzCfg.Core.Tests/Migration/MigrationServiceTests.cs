using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Migration;

public sealed class MigrationServiceTests
{
    private const string ApiId = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/api";
    private const string WorkerId = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/worker";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.AppSettingsLocal, "/repo/Api/Api.csproj", LocalFileFormat.NestedJson);
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);

    private static RemoteBinding Remote(string name, string id, params string[] keep) =>
        new(name, RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["dev"] = new(RemoteKind.AppServiceSettings, id) }, keep.Length == 0 ? null : keep);

    private static ProjectBinding Binding(string service, params RemoteBinding[] remotes) =>
        new("/repo", service, Target, Target, new Dictionary<string, Uri>(), Remotes: remotes);

    private static ConfigEntry Plain(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.Plain(value));

    private static (MigrationService Service, FakeAppSettingsStore Settings) Create(ConfigEntry[] appConfig)
    {
        var settings = new FakeAppSettingsStore();
        settings.Set(ApiId, null, new Dictionary<string, string> { ["Same"] = "1", ["Diff"] = "new", ["Fresh"] = "f", ["WEBSITE_X"] = "w", ["Trigger__C"] = "t" });
        settings.Set(WorkerId, null, new Dictionary<string, string> { ["Fresh"] = "f" });
        return (new MigrationService(new FakeConfigStore([], new() { ["dev"] = appConfig }), [new AppServiceSettingsProvider(settings)]), settings);
    }

    [Fact]
    public async Task ProposeAsync_ClassifiesEveryBoundApp()
    {
        var (service, _) = Create([Plain("Same", "1"), Plain("Diff", "old")]);

        var proposal = await service.ProposeAsync([Binding("api", Remote("api", ApiId, "Trigger:*")), Binding("worker", Remote("worker", WorkerId))], Env, Ct);

        var byKey = proposal.Items.ToDictionary(i => $"{i.Remote}/{i.Key}", i => i.Classification);
        Assert.Equal(MigrationClassification.AlreadyThere, byKey["api/Same"]);
        Assert.Equal(MigrationClassification.Drift, byKey["api/Diff"]);
        Assert.Equal(MigrationClassification.GlobalCandidate, byKey["api/Fresh"]);
        Assert.Equal(MigrationClassification.GlobalCandidate, byKey["worker/Fresh"]);
        Assert.Equal(MigrationClassification.Keep, byKey["api/Trigger:C"]);
        Assert.DoesNotContain("api/WEBSITE_X", byKey.Keys);
        Assert.Contains(MigrationPlanner.KeepHint, proposal.Hints);
    }

    [Fact]
    public async Task ProposeAsync_SkipsRemotesWithoutLocationForTheEnvironment()
    {
        var (service, _) = Create([]);
        var other = new RemoteBinding("api", RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { ["prod"] = new(RemoteKind.AppServiceSettings, ApiId) });

        var proposal = await service.ProposeAsync([Binding("api", other)], Env, Ct);

        Assert.Empty(proposal.Items);
    }

    [Fact]
    public async Task PlanRemoveMigratedAsync_DeletesOnlyAlreadyThereKeys_WithRestartWarning()
    {
        var (service, _) = Create([Plain("Same", "1"), Plain("Diff", "old")]);
        var binding = Binding("api", Remote("api", ApiId));
        var appEnv = Env with { Remote = new BoundRemote("api", new(RemoteKind.AppServiceSettings, ApiId)) };

        var plan = await service.PlanRemoveMigratedAsync(binding, appEnv, Env, null, Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.Delete, change.Kind);
        Assert.Equal("Same", change.Before!.Key);
        Assert.Null(change.After);
        Assert.Contains(plan.Warnings, w => w.Kind == SyncWarningKind.RestartsApp);
        Assert.Equal("dev@api", plan.Environment.DisplayName);
    }

    [Fact]
    public async Task PlanRemoveMigratedAsync_LimitedByKeyPatterns_AndEmptyHasNoWarning()
    {
        var (service, _) = Create([Plain("Same", "1"), Plain("Other", "x")]);
        var binding = Binding("api", Remote("api", ApiId));
        var appEnv = Env with { Remote = new BoundRemote("api", new(RemoteKind.AppServiceSettings, ApiId)) };

        var plan = await service.PlanRemoveMigratedAsync(binding, appEnv, Env, ["Nope*"], Ct);

        Assert.Empty(plan.Changes);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public async Task PlanRemoveMigratedAsync_PlanAppliesThroughSyncService()
    {
        var (service, settings) = Create([Plain("Same", "1")]);
        var binding = Binding("api", Remote("api", ApiId));
        var appEnv = Env with { Remote = new BoundRemote("api", new(RemoteKind.AppServiceSettings, ApiId)) };
        var plan = await service.PlanRemoveMigratedAsync(binding, appEnv, Env, null, Ct);
        var sync = new SyncService(new FakeConfigStore([], new() { ["dev"] = [Plain("Same", "1")] }), new FakeSecretStore([]), new FakeUserStateStore(),
            new AzCfg.Core.Security.HmacSecretFingerprinter(new byte[32]), [], [new AppServiceSettingsProvider(settings)]);

        var result = await sync.ApplyAsync(plan, new(), Ct);

        Assert.Equal(1, result.Applied);
        Assert.False(settings.Get(ApiId).ContainsKey("Same"));
        Assert.True(settings.Get(ApiId).ContainsKey("Diff"));
    }

    [Fact]
    public async Task PlanRemoveMigratedAsync_EnvironmentWithoutRemote_Throws()
    {
        var (service, _) = Create([]);

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanRemoveMigratedAsync(Binding("api"), Env, Env, null, Ct));
    }

    [Fact]
    public async Task PlanCopyAsync_AddsSelectedKeysNotYetInAppConfiguration_PlainAndKeyVaultRef()
    {
        var settings = new FakeAppSettingsStore();
        settings.Set(ApiId, null, new Dictionary<string, string>
        {
            ["Same"] = "1",
            ["Fresh__Url"] = "f",
            ["Bus"] = "@Microsoft.KeyVault(SecretUri=https://kv.vault.azure.net/secrets/bus)",
            ["Skip"] = "s",
            ["Trigger__C"] = "t",
        });
        var service = new MigrationService(new FakeConfigStore([], new() { ["dev"] = [Plain("Same", "1")] }), [new AppServiceSettingsProvider(settings)]);
        var binding = Binding("api", Remote("api", ApiId, "Trigger:*"));
        var appEnv = Env with { Remote = new BoundRemote("api", new(RemoteKind.AppServiceSettings, ApiId), ["Trigger:*"]) };

        var plan = await service.PlanCopyAsync(binding, appEnv, Env, ["Same", "Fresh:*", "Bus", "Trigger:*"], global: false, Ct);

        Assert.Equal(Env, plan.Environment);
        Assert.False(plan.TouchesGlobal);
        Assert.Empty(plan.Conflicts);
        Assert.Equal(
            [
                new Change(ChangeKind.Add, null, new ConfigEntry("Bus", ConfigScope.Service, new ConfigValue.KeyVaultRef(new Uri("https://kv.vault.azure.net/secrets/bus"))), "bus")
                {
                    SecretAction = SecretAction.LinkExisting,
                    Vault = "kv.vault.azure.net",
                },
                new Change(ChangeKind.Add, null, Plain("Fresh:Url", "f")),
            ],
            plan.Changes);
    }

    [Fact]
    public async Task PlanCopyAsync_Global_AddsGlobalEntriesWithWriteLabel_AndTouchesGlobal()
    {
        var (service, _) = Create([Plain("Fresh", "old", ConfigScope.Global)]);
        var binding = Binding("api", Remote("api", ApiId));
        var appEnv = Env with { Remote = new BoundRemote("api", new(RemoteKind.AppServiceSettings, ApiId)) };
        var target = Env with { WriteLabel = "dev" };

        var plan = await service.PlanCopyAsync(binding, appEnv, target, ["Fresh", "Diff"], global: true, Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal(new Change(ChangeKind.Add, null, new ConfigEntry("Diff", ConfigScope.Global, new ConfigValue.Plain("new"), Label: "dev")), change);
        Assert.True(plan.TouchesGlobal);
    }

    [Fact]
    public async Task PlanCopyAsync_WrongDirection_Throws()
    {
        var (service, _) = Create([]);
        var binding = Binding("api", Remote("api", ApiId));
        var appEnv = Env with { Remote = new BoundRemote("api", new(RemoteKind.AppServiceSettings, ApiId)) };

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanCopyAsync(binding, Env, Env, ["A"], false, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanCopyAsync(binding, appEnv, appEnv, ["A"], false, Ct));
    }
}
