using System.Text.Json;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0018 amendment 1: new secret-like keys of a shared target (A1) and existing vault secrets (A2).</summary>
public sealed class SyncServiceSafePushTests
{
    private const string Canary = "CANARY-pa55";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly HmacSecretFingerprinter Fingerprinter = new(new byte[32]);
    private static readonly Uri Vault = new("https://vault.vault.azure.net/");
    private static readonly Uri PasswordUri = new("https://vault.vault.azure.net/secrets/orders--Api--Password");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Shared = new(LocalTargetKind.LocalSettings, "/repo/Orders", LocalFileFormat.FlatDictionary);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static ProjectBinding Binding(bool vault = true, LocalTargetBinding? secrets = null) =>
        new("/repo", "orders", Shared, secrets ?? Shared, vault ? new Dictionary<string, Uri> { ["dev"] = Vault } : new Dictionary<string, Uri>(), "dev");

    private sealed record Setup(SyncService Service, FakeSecretStore SecretStore, FakeConfigStore Store);

    private static Setup Create(ConfigEntry[] entries, LocalValue[] values, bool exists = false, ConfigState? snapshot = null, LocalValue[]? secrets = null)
    {
        var state = new FakeUserStateStore();
        if (snapshot is not null)
        {
            state.Snapshots["dev"] = snapshot;
        }

        var secretStore = new FakeSecretStore(entries.Select(e => e.Value).OfType<ConfigValue.KeyVaultRef>().DistinctBy(r => r.SecretUri).ToDictionary(r => r.SecretUri, _ => "old"))
        {
            ExistsByDefault = exists,
        };
        var store = new FakeConfigStore([], new() { ["dev"] = entries });
        var service = new SyncService(store, secretStore, state, Fingerprinter,
            [new FakeLocalTarget(LocalTargetKind.LocalSettings) { Contents = values }, new FakeLocalTarget(LocalTargetKind.UserSecrets) { Contents = secrets ?? [] }]);
        return new(service, secretStore, store);
    }

    private static ConfigEntry Plain(string key, string value) => new(key, ConfigScope.Service, new ConfigValue.Plain(value), "etag");

    // A1

    [Fact]
    public async Task SharedTarget_NewSecretLikeKey_PlansNewKeyVaultSecret()
    {
        var s = Create([], [new("Api:Password", Canary)]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.CreateSecret, "orders--Api--Password"), (change.Kind, change.SecretName));
        Assert.Equal(Canary, change.SecretValue!.Reveal());
        Assert.Equal(new ConfigValue.KeyVaultRef(PasswordUri), change.After!.Value);
        Assert.Empty(plan.Warnings);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(plan), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SharedTarget_NewKeyThatIsNotSecretLike_StaysPlain()
    {
        var s = Create([], [new("Api:Host", "h")]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Equal(ChangeKind.Add, Assert.Single(plan.Changes).Kind);
    }

    [Fact]
    public async Task SharedTarget_KeepPlain_PushesPlainWithoutWarning()
    {
        var s = Create([], [new("Api:Password", "x"), new("Api:Token", "y")]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(KeepPlain: ["Api:Password"]), Ct);

        var plainChange = plan.Changes.Single(c => c.After?.Key == "Api:Password");
        Assert.Equal((ChangeKind.Add, (ConfigValue)new ConfigValue.Plain("x")), (plainChange.Kind, plainChange.After!.Value));
        Assert.Equal(ChangeKind.CreateSecret, plan.Changes.Single(c => c.SecretName?.EndsWith("Token", StringComparison.Ordinal) == true).Kind);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public async Task SharedTarget_SecretLikeKeyAlreadyPlainRemotely_KeepsTypeWithWarning()
    {
        var s = Create([Plain("Api:Password", "old")], [new("Api:Password", "new")], snapshot: new(new Dictionary<string, StateItem> { ["Api:Password"] = new("Api:Password", ConfigScope.Service, new StateValue.Plain("old")) }));

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Equal(ChangeKind.Update, Assert.Single(plan.Changes).Kind);
        Assert.Equal(SyncWarningKind.SecretKeyStoredPlain, Assert.Single(plan.Warnings).Kind);
    }

    [Fact]
    public async Task SeparateSecretsTarget_IsUnchanged_SecretLikeKeyInValuesTargetStaysPlain()
    {
        var s = Create([], [new("Api:Password", "x")], secrets: []);

        var plan = await s.Service.PlanPushAsync(Binding(secrets: Secrets), Env, new PushSource.LocalFiles(), Ct);

        Assert.Equal(ChangeKind.Add, Assert.Single(plan.Changes).Kind);
    }

    // A2

    [Fact]
    public async Task NewSecretWhoseNameExists_WarnsNamingVaultAndSecretNotValue()
    {
        var s = Create([], [new("Api:Password", Canary)], exists: true);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        var warning = Assert.Single(plan.Warnings);
        Assert.Equal((SyncWarningKind.SecretExists, "Api:Password"), (warning.Kind, warning.Key));
        Assert.Contains("orders--Api--Password", warning.Message, StringComparison.Ordinal);
        Assert.Contains("vault.vault.azure.net", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, warning.Message, StringComparison.Ordinal);
        Assert.Equal([PasswordUri], s.SecretStore.ExistsCalls);
    }

    [Fact]
    public async Task NewSecretThatDoesNotExist_HasNoWarning()
    {
        var s = Create([], [new("Api:Password", Canary)], exists: false);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Empty(plan.Warnings);
        Assert.Empty(ApplyGuard.Check(plan, new()));
    }

    [Fact]
    public async Task ExistingSecret_BlocksApplyUntilConfirmed_AndLeavesTheSecretUntouched()
    {
        var s = Create([], [new("Api:Password", Canary)], exists: true);
        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Equal([ApplyBlocker.ExistingSecretNotConfirmed], ApplyGuard.Check(plan, new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Service.ApplyAsync(plan, new(), Ct));
        Assert.Empty(s.SecretStore.Sets);
        Assert.Null(s.Store.Applied);

        Assert.Empty(ApplyGuard.Check(plan, new(ConfirmExistingSecrets: true)));
        await s.Service.ApplyAsync(plan, new(ConfirmExistingSecrets: true), Ct);
        Assert.Single(s.SecretStore.Sets);
    }

    [Fact]
    public async Task ExistingSecret_DoesNotBlockAPlanRestrictedToOtherKeys()
    {
        var s = Create([], [new("Api:Password", Canary), new("Api:Host", "h")], exists: true);
        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Empty(ApplyGuard.Check(PlanSelection.Select(plan, new HashSet<string> { "Api:Host" }), new()));
    }

    [Fact]
    public async Task UpdatingTheSecretTheKeyAlreadyReferences_IsNotWarned()
    {
        var uri = new Uri(PasswordUri + "/v1");
        var s = Create([new("Api:Password", ConfigScope.Service, new ConfigValue.KeyVaultRef(uri), "etag")], [new("Api:Password", Canary)], exists: true,
            snapshot: new(new Dictionary<string, StateItem> { ["Api:Password"] = new("Api:Password", ConfigScope.Service, new StateValue.Secret(uri, Fingerprinter.Fingerprint(new SecretString("old")))) }));

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Single(plan.Changes, c => c.Kind == ChangeKind.CreateSecret);
        Assert.Empty(plan.Warnings);
        Assert.Empty(s.SecretStore.ExistsCalls);
    }

    [Fact]
    public async Task FailingExistenceCheck_StillPlansWithAWarning()
    {
        var s = Create([], [new("Api:Password", Canary)]);
        s.SecretStore.ExistsThrows.Add(PasswordUri);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Equal(ChangeKind.CreateSecret, Assert.Single(plan.Changes).Kind);
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal(SyncWarningKind.SecretExists, warning.Kind);
        Assert.Contains("Could not check", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("CANARY", warning.Message, StringComparison.Ordinal);
        Assert.Equal([ApplyBlocker.ExistingSecretNotConfirmed], ApplyGuard.Check(plan, new()));
    }

    [Fact]
    public async Task NoVaultKnown_SkipsTheCheck_CannotBeAppliedAndIsCheckedOnceTheVaultIsBound()
    {
        var s = Create([], [new("Api:Password", Canary)], exists: true);

        var first = await s.Service.PlanPushAsync(Binding(vault: false), Env, new PushSource.LocalFiles(), Ct);

        Assert.True(first.RequiresVaultChoice);
        Assert.Empty(s.SecretStore.ExistsCalls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Service.ApplyAsync(first, new(ConfirmExistingSecrets: true), Ct));
        Assert.Empty(s.SecretStore.Sets);

        var second = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Contains(second.Warnings, w => w.Kind == SyncWarningKind.SecretExists);
        Assert.Equal([ApplyBlocker.ExistingSecretNotConfirmed], ApplyGuard.Check(second, new()));
    }

    [Fact]
    public async Task EditedJsonNewSecret_OfAnExistingName_Warns()
    {
        var s = Create([], [], exists: true);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"Api":{"Password":{"@kv":"orders--Api--Password","value":"CANARY-x"}}}"""), Ct);

        Assert.Equal([ApplyBlocker.ExistingSecretNotConfirmed], ApplyGuard.Check(plan, new()));
    }

    [Fact]
    public async Task Diff_NewSecretLikeKeyOfSharedTarget_IsReportedAsSecretLikeThePlan()
    {
        var s = Create([], [new("Api:Password", Canary)]);

        var diff = await s.Service.DiffAsync(Binding(), Env, Ct);

        var item = Assert.Single(diff.Items);
        Assert.IsType<StateValue.Secret>(item.Local!.Value);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(diff), StringComparison.Ordinal);
    }
}
