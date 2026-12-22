using System.Text.Json;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0018 amendment 2: secret actions (B1), shared secrets (B2), auto-link (B3), disabled secrets (B4).</summary>
public sealed class SyncServiceSecretActionTests
{
    private const string Canary = "s3cr3t-CANARY";
    private const string Host = "vault.vault.azure.net";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly HmacSecretFingerprinter Fingerprinter = new(new byte[32]);
    private static readonly Uri Vault = new("https://vault.vault.azure.net/");
    private static readonly Uri OldUri = new("https://vault.vault.azure.net/secrets/orders--Old--Key");
    private static readonly Uri SharedUri = new("https://vault.vault.azure.net/secrets/shared--Key");
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);

    private static ConfigEntry Plain(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.Plain(value), "etag");

    private static ConfigEntry Ref(string key, Uri uri, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.KeyVaultRef(uri), "etag");

    private static StateItem SecretItem(string key, Uri uri, string value, ConfigScope scope = ConfigScope.Service) =>
        new(key, scope, new StateValue.Secret(uri, Fingerprinter.Fingerprint(new SecretString(value))));

    private static StateItem PlainItem(string key, string value) => new(key, ConfigScope.Service, new StateValue.Plain(value));

    private static ConfigState State(params StateItem[] items) => new(items.ToDictionary(i => i.Key, StringComparer.Ordinal));

    private static ProjectBinding Binding(bool vault = true) =>
        new("/repo", "orders", Values, Secrets, vault ? new Dictionary<string, Uri> { ["dev"] = Vault } : new Dictionary<string, Uri>(), "dev");

    private sealed record Setup(SyncService Service, FakeSecretStore SecretStore);

    private static Setup Create(ConfigEntry[] entries, LocalValue[]? secrets = null, ConfigState? snapshot = null, bool exists = false, ISecretFingerprinter? fingerprinter = null)
    {
        var state = new FakeUserStateStore();
        if (snapshot is not null)
        {
            state.Snapshots["dev"] = snapshot;
        }

        var secretStore = new FakeSecretStore(entries.Select(e => e.Value).OfType<ConfigValue.KeyVaultRef>().DistinctBy(r => r.SecretUri).ToDictionary(r => r.SecretUri, _ => Canary))
        {
            ExistsByDefault = exists,
        };
        foreach (var uri in entries.Select(e => e.Value).OfType<ConfigValue.KeyVaultRef>().Select(r => r.SecretUri))
        {
            secretStore.Existing.Add(uri);
        }

        var service = new SyncService(
            new FakeConfigStore([], new() { ["dev"] = entries }),
            secretStore,
            state,
            fingerprinter ?? Fingerprinter,
            [new FakeLocalTarget(LocalTargetKind.AppSettingsLocal) { Contents = [.. entries.Where(e => e.Value is ConfigValue.Plain).Select(e => new LocalValue(e.Key, ((ConfigValue.Plain)e.Value).Value))] }, new FakeLocalTarget(LocalTargetKind.UserSecrets) { Contents = secrets ?? [] }]);
        return new(service, secretStore);
    }

    private static Task<SyncPlan> PlanAsync(Setup s, PushSource? source = null, bool vault = true) =>
        s.Service.PlanPushAsync(Binding(vault), Env, source ?? new PushSource.LocalFiles(), Ct);

    // Known bug: a change is matched to its key, not to its secret name

    [Fact]
    public async Task TwoKeysReferencingOneSecret_OnlyTheSecondChanges_PlansOnlyTheSecond()
    {
        var s = Create([Ref("K1", SharedUri), Ref("K2", SharedUri)], secrets: [new("K1", Canary), new("K2", "changed")],
            snapshot: State(SecretItem("K1", SharedUri, Canary), SecretItem("K2", SharedUri, Canary)));

        var plan = await PlanAsync(s);

        var change = Assert.Single(plan.Changes);
        Assert.Equal("K2", change.After!.Key);
        Assert.Equal("changed", change.SecretValue!.Reveal());
        Assert.Equal(SecretAction.NewVersion, change.SecretAction);
        Assert.Null(change.PendingKey);
        var shared = Assert.Single(plan.Warnings, w => w.Kind == SyncWarningKind.SecretShared);
        Assert.Equal("K2", shared.Key);
        Assert.Contains("K1", shared.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("changed", shared.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(plan.Warnings, w => w.Kind == SyncWarningKind.SecretExists);
    }

    // B1

    [Fact]
    public async Task NewSecret_NameIsMissing_ActionIsNewSecretWithVaultAndName()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", Canary)], snapshot: State(PlainItem("A", "1")));

        var plan = await PlanAsync(s);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((SecretAction.NewSecret, Host, "orders--Api--Key"), (change.SecretAction, change.Vault, change.SecretName));
        Assert.Null(change.PendingKey);
        Assert.Null(change.PendingScope);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public async Task NewSecret_NameExists_ActionIsNewVersionWithExistsWarning()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", Canary)], snapshot: State(PlainItem("A", "1")));
        s.SecretStore.Existing.Add(new("https://vault.vault.azure.net/secrets/orders--Api--Key"));

        var plan = await PlanAsync(s);

        Assert.Equal(SecretAction.NewVersion, Assert.Single(plan.Changes).SecretAction);
        Assert.Equal(SyncWarningKind.SecretExists, Assert.Single(plan.Warnings).Kind);
    }

    [Fact]
    public async Task NewSecret_NameIsDisabled_IsNewVersionAndTheWarningSaysDisabled()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", Canary)], snapshot: State(PlainItem("A", "1")));
        s.SecretStore.Disabled.Add(new("https://vault.vault.azure.net/secrets/orders--Api--Key"));

        var plan = await PlanAsync(s);

        Assert.Equal(SecretAction.NewVersion, Assert.Single(plan.Changes).SecretAction);
        var warning = Assert.Single(plan.Warnings);
        Assert.Equal(SyncWarningKind.SecretExists, warning.Kind);
        Assert.Contains("disabled", warning.Message, StringComparison.Ordinal);
        Assert.Equal([ApplyBlocker.ExistingSecretNotConfirmed], ApplyGuard.Check(plan, new ApplyOptions(null, false)));
    }

    [Fact]
    public async Task NewSecret_CheckFails_IsNewVersionWithUnknownWarning()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", Canary)], snapshot: State(PlainItem("A", "1")));
        s.SecretStore.ExistsThrows.Add(new("https://vault.vault.azure.net/secrets/orders--Api--Key"));

        var plan = await PlanAsync(s);

        Assert.Equal(SecretAction.NewVersion, Assert.Single(plan.Changes).SecretAction);
        Assert.Contains("Could not check", Assert.Single(plan.Warnings).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewSecret_NoVaultKnown_ActionAndVaultAreNullAndTheKeyIsPending()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", Canary)], snapshot: State(PlainItem("A", "1")));

        var plan = await PlanAsync(s, vault: false);

        var change = Assert.Single(plan.Changes);
        Assert.Null(change.After);
        Assert.Null(change.SecretAction);
        Assert.Null(change.Vault);
        Assert.Equal(("Api:Key", ConfigScope.Service), (change.PendingKey, change.PendingScope));
        Assert.True(plan.RequiresVaultChoice);
    }

    [Fact]
    public async Task PlanSelection_PendingChange_IsSelectedByItsKey()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", Canary), new("Other:Key", Canary)], snapshot: State(PlainItem("A", "1")));
        var plan = await PlanAsync(s, vault: false);

        var selectedOther = PlanSelection.Select(plan, new HashSet<string> { "Other:Key" });
        var selectedNone = PlanSelection.Select(plan, new HashSet<string> { "A" });

        Assert.Equal("Other:Key", Assert.Single(selectedOther.Changes).PendingKey);
        Assert.True(selectedOther.RequiresVaultChoice);
        Assert.Empty(selectedNone.Changes);
        Assert.False(selectedNone.RequiresVaultChoice);
    }

    [Fact]
    public void PlanSelection_KeylessCreateSecretWithoutPendingKey_IsKeptAsBefore()
    {
        var plan = new SyncPlan(Binding(), Env, [new Change(ChangeKind.CreateSecret, null, null, "orders--X")], [], true, false);

        var selected = PlanSelection.Select(plan, new HashSet<string> { "Unrelated" });

        Assert.Single(selected.Changes);
    }

    [Fact]
    public void PlanSelection_PendingGlobalChange_TouchesGlobal()
    {
        var plan = new SyncPlan(Binding(), Env, [new Change(ChangeKind.CreateSecret, null, null, "global--X") { PendingKey = "X", PendingScope = ConfigScope.Global }], [], true, true);

        var selected = PlanSelection.Select(plan, new HashSet<string> { "X" });

        Assert.True(selected.TouchesGlobal);
    }

    [Fact]
    public async Task EditedJson_ReferenceWithoutValue_IsLinkExisting()
    {
        var s = Create([Plain("A", "1")], exists: false);
        s.SecretStore.Existing.Add(new("https://vault.vault.azure.net/secrets/shared--ApiKey"));

        var plan = await PlanAsync(s, new PushSource.EditedJson("""{"A":"1","Api":{"Key":{"@kv":"shared--ApiKey"}}}"""));

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.Add, change.Kind);
        Assert.Equal((SecretAction.LinkExisting, Host, "shared--ApiKey"), (change.SecretAction, change.Vault, change.SecretName));
        Assert.Null(change.SecretValue);
        Assert.Null(change.PendingKey);
    }

    [Fact]
    public async Task EditedJson_ReferenceToDisabledSecret_ThrowsSayingDisabled()
    {
        var s = Create([Plain("A", "1")]);
        s.SecretStore.Disabled.Add(new("https://vault.vault.azure.net/secrets/off"));

        var e = await Assert.ThrowsAsync<ArgumentException>(() => PlanAsync(s, new PushSource.EditedJson("""{"A":"1","Api":{"Key":{"@kv":"off"}}}""")));

        Assert.Contains("Api:Key", e.Message, StringComparison.Ordinal);
        Assert.Contains("disabled", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditedJson_ValueMatchingAKnownSecret_IsNeverLinkedByItself()
    {
        var s = Create([Ref("Old:Key", OldUri)]);

        var plan = await PlanAsync(s, new PushSource.EditedJson("{\"Old\":{\"Key\":{\"@kv\":\"orders--Old--Key\"}},\"New\":{\"Key\":{\"@kv\":\"orders--New--Key\",\"value\":\"" + Canary + "\"}}}"));

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.CreateSecret, change.Kind);
        Assert.Equal(Canary, change.SecretValue!.Reveal());
        Assert.Null(change.RenamedFrom);
    }

    // B2

    [Fact]
    public async Task NewVersion_OfASecretOtherKeysReference_WarnsWithTheirKeys()
    {
        var s = Create([Ref("Mine", SharedUri), Ref("Other:One", SharedUri), Ref("Third", SharedUri, ConfigScope.Global), Ref("Unrelated", OldUri)],
            secrets: [new("Mine", "changed")], snapshot: State(SecretItem("Mine", SharedUri, Canary), SecretItem("Other:One", SharedUri, Canary), SecretItem("Third", SharedUri, Canary, ConfigScope.Global), SecretItem("Unrelated", OldUri, Canary)));

        var plan = await PlanAsync(s);

        var warning = Assert.Single(plan.Warnings, w => w.Kind == SyncWarningKind.SecretShared);
        Assert.Equal("Mine", warning.Key);
        Assert.Contains("Other:One", warning.Message, StringComparison.Ordinal);
        Assert.Contains("global:Third", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Unrelated", warning.Message, StringComparison.Ordinal);
        Assert.Empty(ApplyGuard.Check(plan, new ApplyOptions(null, false)));
    }

    // B3

    private static ConfigEntry[] OldKeyRemote() => [Ref("Old:Key", OldUri)];

    [Fact]
    public async Task AutoLink_NewKeyWithTheSameValue_LinksToTheKnownSecretAndNamesTheRename()
    {
        var s = Create(OldKeyRemote(), secrets: [new("New:Key", Canary)], snapshot: State(SecretItem("Old:Key", OldUri, Canary)));

        var plan = await PlanAsync(s);

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.Add, change.Kind);
        Assert.Equal(new ConfigValue.KeyVaultRef(OldUri), change.After!.Value);
        Assert.Equal("New:Key", change.After.Key);
        Assert.Equal((SecretAction.LinkExisting, Host, "orders--Old--Key", "Old:Key"), (change.SecretAction, change.Vault, change.SecretName, change.RenamedFrom));
        Assert.Null(change.SecretValue);
        Assert.Empty(s.SecretStore.Sets);
        Assert.Contains(plan.Warnings, w => w.Kind == SyncWarningKind.DeleteSkipped && w.Key == "Old:Key");
    }

    [Fact]
    public async Task AutoLink_WithDelete_AlsoPlansTheDeleteOfTheOldKey()
    {
        var s = Create(OldKeyRemote(), secrets: [new("New:Key", Canary)], snapshot: State(SecretItem("Old:Key", OldUri, Canary)));

        var plan = await PlanAsync(s, new PushSource.LocalFiles(Delete: true));

        Assert.Equal([ChangeKind.Add, ChangeKind.Delete], plan.Changes.OrderBy(c => c.Kind).Select(c => c.Kind));
        Assert.Equal("Old:Key", plan.Changes.Single(c => c.Kind == ChangeKind.Add).RenamedFrom);
    }

    [Fact]
    public async Task AutoLink_KnownSecretIsNotDeletedLocally_LinksWithoutRenamedFrom()
    {
        var s = Create(OldKeyRemote(), secrets: [new("Old:Key", Canary), new("New:Key", Canary)], snapshot: State(SecretItem("Old:Key", OldUri, Canary)));

        var plan = await PlanAsync(s);

        var change = Assert.Single(plan.Changes);
        Assert.Equal(SecretAction.LinkExisting, change.SecretAction);
        Assert.Null(change.RenamedFrom);
    }

    [Fact]
    public async Task AutoLink_DifferentValue_CreatesTheSecret()
    {
        var s = Create(OldKeyRemote(), secrets: [new("New:Key", "another")], snapshot: State(SecretItem("Old:Key", OldUri, Canary)));

        var plan = await PlanAsync(s);

        var change = Assert.Single(plan.Changes, c => c.Kind == ChangeKind.CreateSecret);
        Assert.Equal(SecretAction.NewSecret, change.SecretAction);
        Assert.Null(change.RenamedFrom);
    }

    [Fact]
    public async Task AutoLink_EmptyFingerprintsNeverMatch()
    {
        var s = Create(OldKeyRemote(), secrets: [new("New:Key", "anything")], fingerprinter: new ConstantFingerprinter(""));

        var plan = await PlanAsync(s);

        Assert.Contains(plan.Changes, c => c is { Kind: ChangeKind.CreateSecret, SecretAction: SecretAction.NewSecret });
    }

    private static readonly Uri AUri = new("https://vault.vault.azure.net/secrets/a");
    private static readonly Uri BUri = new("https://vault.vault.azure.net/secrets/b");
    private static readonly Uri GUri = new("https://vault.vault.azure.net/secrets/g");

    private static Setup SeveralCandidates(params string[] localKeys) => Create(
        [Ref("A", AUri), Ref("B", BUri), Ref("G", GUri, ConfigScope.Global)],
        secrets: [.. localKeys.Select(k => new LocalValue(k, Canary)), new("New:Key", Canary)],
        snapshot: State(SecretItem("A", AUri, Canary), SecretItem("B", BUri, Canary), SecretItem("G", GUri, Canary, ConfigScope.Global)));

    private static Change Link(SyncPlan plan) => Assert.Single(plan.Changes, c => c.After?.Key == "New:Key");

    [Fact]
    public async Task AutoLink_SeveralMatchesNoneDeleted_ServiceBeforeGlobalThenKeyOrder()
    {
        var plan = await PlanAsync(SeveralCandidates("A", "B", "G"));

        Assert.Equal(AUri, ((ConfigValue.KeyVaultRef)Link(plan).After!.Value).SecretUri);
        Assert.Null(Link(plan).RenamedFrom);
    }

    [Fact]
    public async Task AutoLink_SeveralMatches_ADeletedKeyBeatsServiceBeforeGlobal()
    {
        var plan = await PlanAsync(SeveralCandidates("A", "B"));

        Assert.Equal(GUri, ((ConfigValue.KeyVaultRef)Link(plan).After!.Value).SecretUri);
        Assert.Equal("G", Link(plan).RenamedFrom);
    }

    [Fact]
    public async Task AutoLink_SeveralDeletedKeys_KeyOrderAndEachRenameIsClaimedOnce()
    {
        var plan = await PlanAsync(SeveralCandidates("G"), new PushSource.LocalFiles(SecretChoices: []));
        Assert.Equal("A", Link(plan).RenamedFrom);
    }

    [Fact]
    public async Task SecretChoices_LinkToNull_WritesTheLocalValueInsteadOfLinking()
    {
        var s = Create(OldKeyRemote(), secrets: [new("New:Key", Canary)], snapshot: State(SecretItem("Old:Key", OldUri, Canary)));

        var plan = await PlanAsync(s, new PushSource.LocalFiles(SecretChoices: [new("New:Key", ConfigScope.Service)]));

        var change = Assert.Single(plan.Changes, c => c.Kind == ChangeKind.CreateSecret);
        Assert.Equal(Canary, change.SecretValue!.Reveal());
        Assert.Equal(SecretAction.NewSecret, change.SecretAction);
        Assert.Null(change.RenamedFrom);
    }

    [Fact]
    public async Task SecretChoices_LinkToName_LinksAnyNewSecretAndChecksTheSecret()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", "other-value")], snapshot: State(PlainItem("A", "1")));
        s.SecretStore.Existing.Add(new("https://vault.vault.azure.net/secrets/shared--ApiKey"));

        var plan = await PlanAsync(s, new PushSource.LocalFiles(SecretChoices: [new("Api:Key", ConfigScope.Service, "shared--ApiKey")]));

        var change = Assert.Single(plan.Changes);
        Assert.Equal(ChangeKind.Add, change.Kind);
        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://vault.vault.azure.net/secrets/shared--ApiKey")), change.After!.Value);
        Assert.Equal((SecretAction.LinkExisting, Host, "shared--ApiKey"), (change.SecretAction, change.Vault, change.SecretName));
        Assert.Empty(s.SecretStore.Sets);
    }

    [Fact]
    public async Task SecretChoices_LinkToUri_UsesTheUri()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", "v")], snapshot: State(PlainItem("A", "1")));
        Uri target = new("https://other.vault.azure.net/secrets/theirs");
        s.SecretStore.Existing.Add(target);

        var plan = await PlanAsync(s, new PushSource.LocalFiles(SecretChoices: [new("Api:Key", ConfigScope.Service, target.AbsoluteUri)]));

        var change = Assert.Single(plan.Changes);
        Assert.Equal(new ConfigValue.KeyVaultRef(target), change.After!.Value);
        Assert.Equal(("other.vault.azure.net", "theirs"), (change.Vault, change.SecretName));
    }

    [Fact]
    public async Task SecretChoices_LinkToMissingOrDisabledSecret_Throws()
    {
        var s = Create([Plain("A", "1")], secrets: [new("Api:Key", "v")], snapshot: State(PlainItem("A", "1")));
        s.SecretStore.Disabled.Add(new("https://vault.vault.azure.net/secrets/off"));

        var missing = await Assert.ThrowsAsync<ArgumentException>(() => PlanAsync(s, new PushSource.LocalFiles(SecretChoices: [new("Api:Key", ConfigScope.Service, "nope")])));
        var disabled = await Assert.ThrowsAsync<ArgumentException>(() => PlanAsync(s, new PushSource.LocalFiles(SecretChoices: [new("Api:Key", ConfigScope.Service, "off")])));

        Assert.Contains("Api:Key", missing.Message, StringComparison.Ordinal);
        Assert.Contains("disabled", disabled.Message, StringComparison.Ordinal);
    }

    // JSON and canary

    [Fact]
    public async Task PlanJson_NewFieldsAreOmittedWhenNull_ExistingFieldsAreUnchanged()
    {
        var change = new Change(ChangeKind.Add, null, new ConfigEntry("A", ConfigScope.Service, new ConfigValue.Plain("1")));
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var text = JsonSerializer.Serialize(change, options);

        using var doc = JsonDocument.Parse(text);
        Assert.Equal(["kind", "before", "after", "secretName", "secretValue"], doc.RootElement.EnumerateObject().Select(p => p.Name));
        var full = JsonSerializer.Serialize(change with { SecretAction = SecretAction.LinkExisting, Vault = Host, RenamedFrom = "B", PendingKey = "A", PendingScope = ConfigScope.Service }, options);
        using var fullDoc = JsonDocument.Parse(full);
        Assert.Equal(["kind", "before", "after", "secretName", "secretValue", "secretAction", "vault", "renamedFrom", "pendingKey", "pendingScope"], fullDoc.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Canary_NeverAppearsInThePlanItsWarningsOrToString()
    {
        var s = Create([Ref("Mine", SharedUri), Ref("Other", SharedUri), Ref("Old:Key", OldUri)],
            secrets: [new("Mine", Canary + "-changed"), new("New:Key", Canary), new("Fresh:Key", Canary + "-fresh")],
            snapshot: State(SecretItem("Mine", SharedUri, Canary), SecretItem("Other", SharedUri, Canary), SecretItem("Old:Key", OldUri, Canary)));
        s.SecretStore.Disabled.Add(new("https://vault.vault.azure.net/secrets/orders--Fresh--Key"));

        var plan = await PlanAsync(s);

        Assert.NotEmpty(plan.Warnings);
        var rendered = string.Join('\n', JsonSerializer.Serialize(plan), plan.ToString(), string.Join('\n', plan.Warnings.Select(w => w.ToString())), string.Join('\n', plan.Changes.Select(c => c.ToString())));
        Assert.DoesNotContain(Canary, rendered, StringComparison.Ordinal);
    }

    private sealed class ConstantFingerprinter(string value) : ISecretFingerprinter
    {
        public string Fingerprint(SecretString secret) => value;
    }
}
