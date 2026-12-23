using System.Text.Json;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0018: new secrets from the secrets target, references to existing secrets, global deletes, duplicate local keys.</summary>
public sealed class SyncServiceSecretsOnPushTests
{
    private const string SecretText = "s3cr3t-CANARY";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly HmacSecretFingerprinter Fingerprinter = new(new byte[32]);
    private static readonly Uri Vault = new("https://vault.vault.azure.net/");
    private static readonly Uri OtherUri = new("https://vault.vault.azure.net/secrets/orders--Other/v1");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static ConfigEntry Plain(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.Plain(value), "etag");

    private static ConfigEntry Ref(string key, Uri uri) => new(key, ConfigScope.Service, new ConfigValue.KeyVaultRef(uri), "etag");

    private static StateItem PlainItem(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new StateValue.Plain(value));

    private static ConfigState State(params StateItem[] items) => new(items.ToDictionary(i => i.Key, StringComparer.Ordinal));

    private static ProjectBinding Binding(LocalTargetBinding? secrets = null, bool vault = true) =>
        new("/repo", "orders", Values, secrets ?? Secrets, vault ? new Dictionary<string, Uri> { ["dev"] = Vault } : new Dictionary<string, Uri>(), "dev");

    private sealed record Setup(SyncService Service, FakeSecretStore SecretStore);

    private static Setup Create(ConfigEntry[] entries, LocalValue[]? values = null, LocalValue[]? secrets = null, ConfigState? snapshot = null)
    {
        var state = new FakeUserStateStore();
        if (snapshot is not null)
        {
            state.Snapshots["dev"] = snapshot;
        }

        var secretValues = entries.Select(e => e.Value).OfType<ConfigValue.KeyVaultRef>().DistinctBy(r => r.SecretUri).ToDictionary(r => r.SecretUri, _ => SecretText);
        var secretStore = new FakeSecretStore(secretValues);
        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = entries }),
            secretStore,
            state,
            Fingerprinter,
            [new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) { Contents = values ?? [] }, new FakeLocalTarget(LocalTargetKind.UserSecrets) { Contents = secrets ?? [] }]);
        return new(service, secretStore);
    }

    // D1 — a new key in the separate secrets target

    [Fact]
    public async Task LocalFiles_NewKeyOnlyInSecretsTarget_PlansNewKeyVaultSecret()
    {
        var s = Create([Plain("A", "1")], secrets: [new("GoogleDrive:Json", SecretText)], snapshot: State(PlainItem("A", "1")));

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.CreateSecret, change.Kind);
        Assert.Equal("orders--GoogleDrive--Json", change.SecretName);
        Assert.Equal(SecretText, change.SecretValue!.Reveal());
        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://vault.vault.azure.net/secrets/orders--GoogleDrive--Json")), change.After!.Value);
        Assert.Equal("GoogleDrive:Json", change.After.Key);
        Assert.False(plan.RequiresVaultChoice);
        Assert.DoesNotContain(SecretText, JsonSerializer.Serialize(plan), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalFiles_NewSecretWithoutKnownVault_RequiresVaultChoice()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", SecretText)], snapshot: State(PlainItem("A", "1")));

        var plan = await s.Service.PlanPushAsync(Binding(vault: false), Env, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.CreateSecret, (ConfigEntry?)null), (change.Kind, change.After));
        Assert.True(plan.RequiresVaultChoice);
    }

    [Fact]
    public async Task LocalFiles_NewSecretWithoutBoundVault_UsesMostFrequentVault()
    {
        var s = Create([Ref("Other", OtherUri)], secrets: [new("Api:Key", "a-value-no-secret-has")]);

        var plan = await s.Service.PlanPushAsync(Binding(vault: false), Env, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes, c => c.Kind == ChangeKind.CreateSecret);
        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://vault.vault.azure.net/secrets/orders--Api--Key")), change.After!.Value);
    }

    [Fact]
    public async Task LocalFiles_SecretsTargetKeyKnownAsPlain_StaysPlainWithWarning()
    {
        var s = Create([Plain("Api:Key", "old")], secrets: [new("Api:Key", "new")], snapshot: State(PlainItem("Api:Key", "old")));

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Update, (ConfigValue)new ConfigValue.Plain("new")), (change.Kind, change.After!.Value));
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal((SyncWarningKind.SecretKeyStoredPlain, "Api:Key"), (warning.Kind, warning.Key));
    }

    [Fact]
    public async Task LocalFiles_SharedTarget_NewKeyStaysPlain()
    {
        var s = Create([], values: [new("Api:Key", "v")]);

        var plan = await s.Service.PlanPushAsync(Binding(Values), Env, new PushSource.LocalFiles(), Ct);

        Assert.Equal(ChangeKind.Add, Assert.Single(plan.Changes).Kind);
    }

    // D2 — {"@kv": "name"} references an existing secret

    [Fact]
    public async Task EditedJson_ReferenceToExistingSecret_PlansAddWithReference()
    {
        var s = Create([Plain("A", "1")]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"A":"1","Api":{"Key":{"@kv":"shared--ApiKey"}}}"""), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.Add, change.Kind);
        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://vault.vault.azure.net/secrets/shared--ApiKey")), change.After!.Value);
        Assert.Null(change.SecretValue);
        Assert.Equal([new Uri("https://vault.vault.azure.net/secrets/shared--ApiKey")], s.SecretStore.ExistsCalls);
        Assert.Empty(s.SecretStore.Sets);
    }

    [Fact]
    public async Task EditedJson_ReferenceBySecretUri_UsesTheUri()
    {
        var s = Create([Plain("A", "1")]);
        var uri = "https://other.vault.azure.net/secrets/ApiKey";

        var plan = await s.Service.PlanPushAsync(Binding(vault: false), Env, new PushSource.EditedJson("{\"A\":\"1\",\"Api\":{\"Key\":{\"@kv\":\"" + uri + "\"}}}"), Ct);

        Assert.Equal(new ConfigValue.KeyVaultRef(new(uri)), Assert.Single(plan.Changes).After!.Value);
    }

    [Fact]
    public async Task EditedJson_ReferenceToNameKnownFromAnotherKey_ReusesItsUri()
    {
        var s = Create([Ref("Other", OtherUri)]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"Other":{"@kv":"orders--Other"},"Copy":{"@kv":"orders--Other"}}"""), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Add, "Copy", (ConfigValue)new ConfigValue.KeyVaultRef(OtherUri)), (change.Kind, change.After!.Key, change.After.Value));
        Assert.Empty(s.SecretStore.ExistsCalls);
    }

    [Fact]
    public async Task EditedJson_ReferenceReplacingPlainValue_PlansUpdate()
    {
        var s = Create([Plain("Api:Key", "plain")]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"Api":{"Key":{"@kv":"shared--ApiKey"}}}"""), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Update, "etag"), (change.Kind, change.Before!.ETag));
        Assert.IsType<ConfigValue.KeyVaultRef>(change.After!.Value);
    }

    [Fact]
    public async Task EditedJson_ReferenceToMissingSecret_ThrowsNamingKey()
    {
        var s = Create([]);
        s.SecretStore.Missing.Add(new("https://vault.vault.azure.net/secrets/nope"));

        var e = await Assert.ThrowsAsync<ArgumentException>(() => s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"Api":{"Key":{"@kv":"nope"}}}"""), Ct));

        Assert.Contains("Api:Key", e.Message, StringComparison.Ordinal);
        Assert.Contains("nope", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditedJson_ReferenceWithoutVault_ThrowsNamingKey()
    {
        var s = Create([]);

        var e = await Assert.ThrowsAsync<ArgumentException>(() => s.Service.PlanPushAsync(Binding(vault: false), Env, new PushSource.EditedJson("""{"Api":{"Key":{"@kv":"nope"}}}"""), Ct));

        Assert.Contains("Api:Key", e.Message, StringComparison.Ordinal);
    }

    // D3 — explicit deletes of global keys

    [Fact]
    public async Task EditedJson_KeyRemovedFromGlobal_PlansGlobalDelete()
    {
        var s = Create([Plain("A", "1"), Plain("G", "g", ConfigScope.Global)]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"A":"1"}"""), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Delete, "G", ConfigScope.Global), (change.Kind, change.Before!.Key, change.Before.Scope));
        Assert.True(plan.TouchesGlobal);
    }

    [Fact]
    public async Task LocalFiles_DeletedGlobalKeySelectedWithGlobalPattern_PlansGlobalDelete()
    {
        var s = Create([Plain("G", "g", ConfigScope.Global)], values: [], snapshot: State(PlainItem("G", "g", ConfigScope.Global)));

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(Delete: true, DeleteGlobal: ["global:G"]), Ct);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Delete, ConfigScope.Global), (change.Kind, change.Before!.Scope));
        Assert.True(plan.TouchesGlobal);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "G")]
    [InlineData(false, "global:G")]
    public async Task LocalFiles_DeletedGlobalKeyNotExplicit_IsSkippedWithWarning(bool delete, string? pattern)
    {
        var s = Create([Plain("G", "g", ConfigScope.Global)], values: [], snapshot: State(PlainItem("G", "g", ConfigScope.Global)));

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(Delete: delete, DeleteGlobal: pattern is null ? null : [pattern]), Ct);

        Assert.Empty(plan.Changes);
        Assert.False(plan.TouchesGlobal);
        Assert.Equal((SyncWarningKind.DeleteSkipped, "G"), (Assert.Single(plan.Warnings).Kind, plan.Warnings[0].Key));
        if (delete)
        {
            // The UI (Sync › Push) recognises a skipped global delete by this wording.
            Assert.Contains("is a global key", plan.Warnings[0].Message, StringComparison.Ordinal);
        }
    }

    // D4 — a key in both the values and the secrets target

    [Fact]
    public async Task DiffAsync_KeyInBothTargets_DoesNotThrowAndHasOneItem()
    {
        var s = Create([Plain("A", "1")], values: [new("A", "1"), new("Dup", "v")], secrets: [new("Dup", SecretText)], snapshot: State(PlainItem("A", "1")));

        var diff = await s.Service.DiffAsync(Binding(), Env, Ct);

        var item = Assert.Single(diff.Items, i => i.Key == "Dup");
        Assert.IsType<StateValue.Secret>(item.Local!.Value);
    }

    [Fact]
    public async Task StatusAsync_KeyInBothTargets_WarnsDuplicateLocalKey()
    {
        var s = Create([Plain("A", "1")], values: [new("A", "1"), new("Dup", "v")], secrets: [new("Dup", SecretText)], snapshot: State(PlainItem("A", "1")));

        var status = await s.Service.StatusAsync(Binding(), Env, Ct);

        var warning = Assert.Single(status.Warnings);
        Assert.Equal((SyncWarningKind.DuplicateLocalKey, "Dup"), (warning.Kind, warning.Key));
        Assert.Contains("appsettings.local.json", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretText, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlanPushAsync_KeyInBothTargets_WarnsAndApplyGuardBlocksIt()
    {
        var s = Create([Plain("A", "1")], values: [new("A", "2"), new("Dup", "v")], secrets: [new("Dup", SecretText)], snapshot: State(PlainItem("A", "1")));
        s.SecretStore.ExistsByDefault = false;

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.LocalFiles(), Ct);

        Assert.Contains(plan.Warnings, w => w is { Kind: SyncWarningKind.DuplicateLocalKey, Key: "Dup" });
        Assert.Contains(plan.Changes, c => c is { Kind: ChangeKind.CreateSecret, After.Key: "Dup" });
        Assert.Equal([ApplyBlocker.DuplicateLocalKey], ApplyGuard.Check(plan, new()));
        Assert.Empty(ApplyGuard.Check(PlanSelection.Select(plan, new HashSet<string> { "A" }), new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Service.ApplyAsync(plan, new(), Ct));
    }

    [Fact]
    public async Task PullAsync_KeyInBothTargets_DoesNotThrow()
    {
        var s = Create([Plain("A", "1")], values: [new("A", "1"), new("Dup", "v")], secrets: [new("Dup", SecretText)], snapshot: State(PlainItem("A", "1")));

        var result = await s.Service.PullAsync(Binding(), Env, null, false, Ct);

        Assert.True(result.Blocked);
        Assert.Equal(["Dup"], result.LocalChanges);
    }

    // ADR 0024 D9 — a plain value replaced with a reference

    [Theory]
    [InlineData("""{"Db":{"@kv":"shared--Db"}}""")]
    [InlineData("""{"Db":{"@kv":"orders--Db","value":"typed-CANARY"}}""")]
    public async Task EditedJson_ReplacingAPlainValueWithAReference_WarnsPlainValueReplaced(string json)
    {
        var s = Create([Plain("Db", "plain")]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson(json), Ct);

        Assert.Single(plan.Changes);
        var warning = Assert.Single(plan.Warnings, w => w.Kind == SyncWarningKind.PlainValueReplaced);
        Assert.Equal("Db", warning.Key);
        Assert.DoesNotContain("plain", warning.Message.Replace("The plain value", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditedJson_ANewReferenceOrAnUnchangedSecret_DoesNotWarnPlainValueReplaced()
    {
        var s = Create([Ref("Other", OtherUri)]);

        var plan = await s.Service.PlanPushAsync(Binding(), Env, new PushSource.EditedJson("""{"Other":{"@kv":"orders--Other","value":"n"},"New":{"@kv":"shared--New"}}"""), Ct);

        Assert.DoesNotContain(plan.Warnings, w => w.Kind == SyncWarningKind.PlainValueReplaced);
    }
}
