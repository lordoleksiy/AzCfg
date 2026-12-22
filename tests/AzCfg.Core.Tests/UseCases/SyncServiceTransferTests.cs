using System.Text.Json;
using System.Text.Json.Nodes;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.UseCases;

/// <summary>ADR 0018 amendment 2, B5: transfer between environments (export options and planning over the target's own export).</summary>
public sealed class SyncServiceTransferTests
{
    private const string Canary = "typed-CANARY";

    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri DevVault = new("https://dev.vault.azure.net/");
    private static readonly Uri StageVault = new("https://stage.vault.azure.net/");
    private static readonly ConfigEnvironment From = new("dev", new Uri("https://dev.azconfig.io"), null, false);
    private static readonly ConfigEnvironment To = new("stage", new Uri("https://stage.azconfig.io"), null, false);
    private static readonly LocalTargetBinding Target = new(LocalTargetKind.UserSecrets, "/repo/Orders/Orders.csproj", LocalFileFormat.NestedJson);
    private static readonly ProjectBinding Binding = new("/repo", "orders", Target, Target, new Dictionary<string, Uri> { ["stage"] = StageVault });

    private static ConfigEntry Plain(string key, string value, ConfigScope scope = ConfigScope.Service) => new(key, scope, new ConfigValue.Plain(value), "etag");

    private static ConfigEntry Ref(string vault, string name, string key, ConfigScope scope = ConfigScope.Service) =>
        new(key, scope, new ConfigValue.KeyVaultRef(new($"https://{vault}.vault.azure.net/secrets/{name}")), "etag");

    private sealed record Setup(SyncService Service, FakeSecretStore Secrets);

    private static Setup Create(ConfigEntry[] from, ConfigEntry[] to)
    {
        var values = from.Concat(to).Select(e => e.Value).OfType<ConfigValue.KeyVaultRef>().DistinctBy(r => r.SecretUri).ToDictionary(r => r.SecretUri, _ => "remote-secret-value");
        var secrets = new FakeSecretStore(values) { ExistsByDefault = false };
        foreach (var uri in values.Keys)
        {
            secrets.Existing.Add(uri);
        }

        return new(new SyncService(
            new FakeConfigStore([], new() { ["dev"] = from, ["stage"] = to }), secrets, new FakeUserStateStore(), new HmacSecretFingerprinter(new byte[32]), []), secrets);
    }

    private static bool JsonEquals(string expected, string actual) => JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual));

    private static async Task<string> ExportAsync(ConfigEntry[] from, ConfigEntry[] to, PromoteOptions options) =>
        await Create(from, to).Service.ExportPromoteJsonAsync(Binding, From, To, options, Ct);

    // Export

    [Fact]
    public async Task Export_DefaultOptions_BehaveLikeBefore()
    {
        var entries = new[] { Plain("A", "1"), Plain("G", "g", ConfigScope.Global) };

        var viaOptions = await ExportAsync(entries, [Plain("A", "2")], new PromoteOptions());
        var legacy = await Create(entries, [Plain("A", "2")]).Service.ExportPromoteJsonAsync(Binding, From, To, Ct);

        Assert.Equal(legacy, viaOptions);
        Assert.True(JsonEquals("{}", viaOptions));
    }

    [Fact]
    public async Task Export_IncludeChanged_AddsDifferingPlainValues()
    {
        var json = await ExportAsync([Plain("A", "dev"), Plain("B", "same"), Plain("C", "new")], [Plain("A", "stage"), Plain("B", "same")], new(IncludeChanged: true));

        Assert.True(JsonEquals("""{"A":"dev","C":"new"}""", json));
    }

    [Fact]
    public async Task Export_IncludeChanged_SecretsAreComparedByNameNeverByValue()
    {
        var json = await ExportAsync(
            [Ref("dev", "orders--Same", "Same"), Ref("dev", "orders--Differs", "Differs"), Ref("dev", "orders--Mixed", "Mixed")],
            [Ref("stage", "orders--Same", "Same"), Ref("stage", "orders--Other", "Differs"), Plain("Mixed", "plain")],
            new(IncludeChanged: true));

        Assert.True(JsonEquals("""{"Differs":{"@kv":"orders--Differs","value":null},"Mixed":{"@kv":"orders--Mixed","value":null}}""", json));
        Assert.DoesNotContain("remote-secret-value", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_IncludeChangedOnly_DoesNotExportGlobal()
    {
        var json = await ExportAsync([Plain("G", "1", ConfigScope.Global), Plain("S", "2")], [], new(IncludeChanged: true));

        Assert.True(JsonEquals("""{"S":"2"}""", json));
    }

    [Fact]
    public async Task Export_IncludeGlobal_AddsMissingGlobalKeysUnderGlobal()
    {
        var json = await ExportAsync(
            [Plain("G:New", "1", ConfigScope.Global), Plain("G:Old", "dev", ConfigScope.Global), Plain("S", "2")],
            [Plain("G:Old", "stage", ConfigScope.Global)],
            new(IncludeGlobal: true));

        Assert.True(JsonEquals("""{"S":"2","@global":{"G":{"New":"1"}}}""", json));
    }

    [Fact]
    public async Task Export_IncludeGlobalAndChanged_AddsChangedGlobalKeys()
    {
        var json = await ExportAsync(
            [Plain("G:Old", "dev", ConfigScope.Global), Plain("G:Same", "x", ConfigScope.Global), Ref("dev", "orders--Gs", "Gs", ConfigScope.Global)],
            [Plain("G:Old", "stage", ConfigScope.Global), Plain("G:Same", "x", ConfigScope.Global), Ref("stage", "orders--Gs", "Gs", ConfigScope.Global)],
            new(IncludeChanged: true, IncludeGlobal: true));

        Assert.True(JsonEquals("""{"@global":{"G":{"Old":"dev"}}}""", json));
    }

    // Planning over the target's own export

    private static async Task<SyncPlan> PlanAsync(Setup s, string json, string? baseJson = null, ProjectBinding? binding = null) =>
        await s.Service.PlanPushAsync(binding ?? Binding, To, new PushSource.Promote(json, "dev") { BaseJson = baseJson ?? await s.Service.ExportJsonAsync(Binding, To, Ct) }, Ct);

    [Fact]
    public async Task Plan_ChangedKey_IsAnUpdateAndAKeyRemovedInTheEditorIsNeverDeleted()
    {
        var s = Create([], [Plain("A", "stage"), Plain("Keep", "k"), Plain("Removed", "r")]);

        var plan = await PlanAsync(s, """{"A":"dev"}""");

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Update, "A"), (change.Kind, change.After!.Key));
        Assert.Equal(new ConfigValue.Plain("dev"), change.After.Value);
        Assert.Equal(new ConfigValue.Plain("stage"), change.Before!.Value);
        Assert.Empty(plan.Conflicts);
        Assert.False(plan.TouchesGlobal);
    }

    [Fact]
    public async Task Plan_KeyChangedInAzureMeanwhile_IsAConflict()
    {
        var s = Create([], [Plain("A", "changed-meanwhile")]);

        var plan = await PlanAsync(s, """{"A":"dev"}""", baseJson: """{"A":"stage"}""");

        Assert.Empty(plan.Changes);
        Assert.Equal("A", Assert.Single(plan.Conflicts).Key);
    }

    [Fact]
    public async Task Plan_MissingKey_IsAnAdd()
    {
        var s = Create([], [Plain("A", "stage")]);

        var plan = await PlanAsync(s, """{"A":"stage","New":"n"}""");

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Add, "New"), (change.Kind, change.After!.Key));
    }

    [Fact]
    public async Task Plan_GlobalKeys_AreAddedAtGlobalScopeAndTouchGlobal()
    {
        var s = Create([], [Plain("G:Old", "stage", ConfigScope.Global)]);

        var plan = await PlanAsync(s, """{"@global":{"G":{"Old":"dev","New":"n"}}}""");

        Assert.Equal([(ChangeKind.Update, "G:Old", ConfigScope.Global), (ChangeKind.Add, "G:New", ConfigScope.Global)],
            plan.Changes.Select(c => (c.Kind, c.After!.Key, c.After.Scope)).OrderBy(c => c.Kind == ChangeKind.Update ? 0 : 1));
        Assert.True(plan.TouchesGlobal);
    }

    [Fact]
    public async Task Plan_ChangedSecretWithTypedValue_IsANewVersionOfTheTargetsSecret()
    {
        var s = Create([], [Ref("stage", "orders--S", "S")]);

        var plan = await PlanAsync(s, "{\"S\":{\"@kv\":\"orders--S\",\"value\":\"" + Canary + "\"}}");

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.CreateSecret, SecretAction.NewVersion, "stage.vault.azure.net", "orders--S"), (change.Kind, change.SecretAction, change.Vault, change.SecretName));
        Assert.Equal(Canary, change.SecretValue!.Reveal());
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(plan), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_NewSecretWithTypedValue_IsANewSecretInTheTargetVault()
    {
        var s = Create([], []);
        s.Secrets.Missing.Add(new("https://stage.vault.azure.net/secrets/orders--S"));

        var plan = await PlanAsync(s, "{\"S\":{\"@kv\":\"orders--S\",\"value\":\"" + Canary + "\"}}");

        var change = Assert.Single(plan.Changes);
        Assert.Equal((SecretAction.NewSecret, "stage.vault.azure.net"), (change.SecretAction, change.Vault));
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public async Task Plan_SecretWithoutValue_LinksToTheSecretOfThatNameInTheTargetVault()
    {
        var s = Create([], [Plain("S", "plain")]);
        s.Secrets.Existing.Add(new("https://stage.vault.azure.net/secrets/orders--S"));

        var plan = await PlanAsync(s, """{"S":{"@kv":"orders--S"}}""");

        var change = Assert.Single(plan.Changes);
        Assert.Equal((ChangeKind.Update, SecretAction.LinkExisting), (change.Kind, change.SecretAction));
        Assert.Equal(new ConfigValue.KeyVaultRef(new("https://stage.vault.azure.net/secrets/orders--S")), change.After!.Value);
        Assert.Empty(s.Secrets.Sets);
    }

    [Fact]
    public async Task Plan_SecretWithNullValue_StillFailsNamingTheKey()
    {
        var s = Create([], []);

        var e = await Assert.ThrowsAsync<ArgumentException>(() => PlanAsync(s, """{"Db":{"Password":{"@kv":"orders--Db--Password","value":null}}}"""));

        Assert.Contains("Db:Password", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_WithoutBaseJson_ExistingKeyIsStillAConflictAndGlobalIsIgnored()
    {
        var s = Create([], [Plain("A", "stage")]);

        var plan = await s.Service.PlanPushAsync(Binding, To, new PushSource.Promote("""{"A":"dev","@global":{"G":"1"}}""", "dev"), Ct);

        Assert.Empty(plan.Changes);
        Assert.Equal("A", Assert.Single(plan.Conflicts).Key);
        Assert.False(plan.TouchesGlobal);
    }

    [Fact]
    public void Promote_ToStringNeverPrintsEitherJson()
    {
        var text = new PushSource.Promote("secret-json-" + Canary, "dev") { BaseJson = "base-" + Canary }.ToString();

        Assert.DoesNotContain(Canary, text, StringComparison.Ordinal);
    }
}
