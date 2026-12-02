using AzCfg.Core.Abstractions;
using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;
using AzCfg.Core.Tests.Fakes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Tests.Layers;

/// <summary>ADR 0017 D6: runtime layers in .NET order, the winner, secrets as fingerprints only, Azure as a reference row.</summary>
public class ConfigLayersServiceTests
{
    private const string Csproj = "/repo/Orders/Orders.csproj";
    private const string Canary = "CANARY-secret-value";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Uri DbSecret = new("https://kv-dev.vault.azure.net/secrets/Db--Password");
    private static readonly HmacSecretFingerprinter Fingerprinter = new(new byte[32]);

    private static readonly ProjectBinding Binding = new(
        "/repo",
        "orders",
        new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson),
        new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson),
        new Dictionary<string, Uri>(),
        ActiveEnvironment: "dev");

    /// <summary>One fake per kind; files keyed by <see cref="LocalTargetBinding.ResolvedFileName"/>; a missing name = the file does not exist.</summary>
    private sealed class FileTarget(LocalTargetKind kind) : ILocalTarget
    {
        public Dictionary<string, LocalValue[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public LocalTargetKind Kind => kind;

        public bool CanHandle(ProjectInfo project) => true;

        public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) =>
            Task.FromResult(new LocalTargetOption(target, Files.ContainsKey(target.ResolvedFileName), true));

        public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LocalValue>>(Files.TryGetValue(target.ResolvedFileName, out var values) ? values : []);

        public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) => throw new NotSupportedException();

        public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Rig
    {
        public FileTarget AppSettings { get; } = new(LocalTargetKind.AppSettings);
        public FileTarget AppSettingsLocal { get; } = new(LocalTargetKind.AppSettingsLocal);
        public FileTarget UserSecrets { get; } = new(LocalTargetKind.UserSecrets);
        public FileTarget LocalSettings { get; } = new(LocalTargetKind.LocalSettings);
        public FakeUserStateStore State { get; } = new();

        public ConfigLayersService Service => new([AppSettings, AppSettingsLocal, UserSecrets, LocalSettings], State, Fingerprinter);

        public Task<ConfigLayers> GetAsync(string runtime = "Development", ProjectBinding? binding = null) => Service.GetAsync(binding ?? Binding, runtime, Ct);

        public void Snapshot(params StateItem[] items) =>
            State.Snapshots["dev"] = new(items.ToDictionary(i => i.Key, StringComparer.Ordinal));
    }

    private static LocalValue V(string key, string value) => new(key, value);

    private static StateItem Item(string key, string value) => new(key, ConfigScope.Service, new StateValue.Plain(value));

    private static StateValue.Secret Fp(string value, Uri? uri = null) => new(uri, Fingerprinter.Fingerprint(new SecretString(value)));

    [Fact]
    public async Task GetAsync_EchoesRuntimeEnvironment()
    {
        var layers = await new Rig().GetAsync("Staging");

        Assert.Equal("Staging", layers.RuntimeEnvironment);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task GetAsync_BlankRuntimeEnvironment_Throws(string runtime)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new Rig().GetAsync(runtime));
    }

    [Fact]
    public void HealthSeverity_InfoSortsBelowWarning()
    {
        Assert.True(HealthSeverity.Info < HealthSeverity.Warning);
        Assert.True(HealthSeverity.Warning < HealthSeverity.Error);
    }

    [Fact]
    public async Task Layers_follow_dotnet_order_and_include_only_existing_files()
    {
        var rig = new Rig();
        rig.AppSettings.Files["appsettings.json"] = [V("A", "1")];
        rig.AppSettings.Files["appsettings.Development.json"] = [V("A", "2")];
        rig.AppSettings.Files["appsettings.Staging.json"] = [V("A", "3")];
        rig.UserSecrets.Files["secrets.json"] = [];
        rig.AppSettingsLocal.Files["appsettings.local.json"] = [];

        var layers = await rig.GetAsync();

        Assert.Equal(
            [
                new ConfigLayer(ConfigLayerKind.AppSettings, "appsettings.json", false),
                new ConfigLayer(ConfigLayerKind.AppSettingsEnvironment, "appsettings.Development.json", false),
                new ConfigLayer(ConfigLayerKind.UserSecrets, "secrets.json", true),
                new ConfigLayer(ConfigLayerKind.LocalTarget, "appsettings.local.json", true),
            ],
            layers.Layers);
    }

    [Fact]
    public async Task Missing_files_are_not_layers()
    {
        var rig = new Rig();
        rig.AppSettings.Files["appsettings.json"] = [V("A", "1")];

        var layers = await rig.GetAsync();

        Assert.Equal([new ConfigLayer(ConfigLayerKind.AppSettings, "appsettings.json", false)], layers.Layers);
    }

    [Fact]
    public async Task User_secrets_are_a_layer_only_in_Development()
    {
        var rig = new Rig();
        rig.UserSecrets.Files["secrets.json"] = [V("Db:Password", Canary)];
        rig.AppSettings.Files["appsettings.Production.json"] = [];

        var production = await rig.GetAsync("Production");
        var development = await rig.GetAsync("development");

        Assert.DoesNotContain(production.Layers, l => l.Kind == ConfigLayerKind.UserSecrets);
        Assert.Empty(production.Keys);
        Assert.Contains(development.Layers, l => l.Kind == ConfigLayerKind.UserSecrets);
    }

    [Fact]
    public async Task Winner_is_the_last_layer_that_has_the_key()
    {
        var rig = new Rig();
        rig.AppSettings.Files["appsettings.json"] = [V("Api:Url", "base"), V("Only:Base", "b")];
        rig.AppSettings.Files["appsettings.Development.json"] = [V("Api:Url", "dev")];
        rig.AppSettingsLocal.Files["appsettings.local.json"] = [V("Api:Url", "mine")];

        var layers = await rig.GetAsync();

        var api = Assert.Single(layers.Keys, k => k.Key == "Api:Url");
        Assert.Equal([0, 1, 2], api.Values.Select(v => v.LayerIndex));
        Assert.Equal(2, api.WinnerLayerIndex);
        Assert.Equal(new StateValue.Plain("mine"), api.Values[^1].Value);
        Assert.Equal(0, Assert.Single(layers.Keys, k => k.Key == "Only:Base").WinnerLayerIndex);
    }

    [Fact]
    public async Task Keys_are_ordered_ordinal_and_merge_case_insensitively_like_dotnet_configuration()
    {
        var rig = new Rig();
        rig.AppSettings.Files["appsettings.json"] = [V("b", "1"), V("Api:Url", "base")];
        rig.AppSettings.Files["appsettings.Development.json"] = [V("api:url", "dev")];

        var layers = await rig.GetAsync();

        Assert.Equal(["Api:Url", "b"], layers.Keys.Select(k => k.Key));
        Assert.Equal(1, layers.Keys[0].WinnerLayerIndex);
    }

    [Fact]
    public async Task User_secrets_values_are_fingerprints_only()
    {
        var rig = new Rig();
        rig.UserSecrets.Files["secrets.json"] = [V("Db:Password", Canary)];

        var layers = await rig.GetAsync();

        var value = Assert.Single(Assert.Single(layers.Keys).Values).Value;
        Assert.Equal(Fp(Canary), value);
        Assert.DoesNotContain(Canary, layers.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Secrets_target_file_values_are_fingerprints_only()
    {
        var rig = new Rig();
        var binding = Binding with { SecretsTarget = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson, "secrets.local.json") };
        rig.AppSettingsLocal.Files["secrets.local.json"] = [V("Api:Key", Canary)];
        rig.AppSettingsLocal.Files["appsettings.local.json"] = [V("Api:Url", "u")];

        var layers = await rig.GetAsync(binding: binding);

        Assert.Equal(["appsettings.local.json", "secrets.local.json"], layers.Layers.Select(l => l.FileName));
        Assert.Equal(Fp(Canary), Assert.Single(layers.Keys, k => k.Key == "Api:Key").Values[0].Value);
        Assert.Equal(new StateValue.Plain("u"), Assert.Single(layers.Keys, k => k.Key == "Api:Url").Values[0].Value);
    }

    [Fact]
    public async Task Keys_known_as_Key_Vault_references_are_fingerprints_in_every_layer()
    {
        var rig = new Rig();
        rig.Snapshot(new StateItem("Db:Password", ConfigScope.Service, Fp(Canary, DbSecret)));
        rig.AppSettings.Files["appsettings.json"] = [V("Db:Password", Canary)];

        var layers = await rig.GetAsync();

        var key = Assert.Single(layers.Keys);
        Assert.Equal(Fp(Canary, DbSecret), key.Values[0].Value);
        Assert.Equal(AzureRelation.Same, key.Relation);
        Assert.DoesNotContain(Canary, layers.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shared_values_and_secrets_target_masks_secret_like_keys_but_shows_plain_values()
    {
        var rig = new Rig();
        var target = new LocalTargetBinding(LocalTargetKind.LocalSettings, Csproj, LocalFileFormat.FlatDictionary);
        rig.LocalSettings.Files["local.settings.json"] = [V("Api:Url", "u"), V("Db:Password", Canary)];

        var layers = await rig.GetAsync(binding: Binding with { ValuesTarget = target, SecretsTarget = target });

        Assert.Equal([new ConfigLayer(ConfigLayerKind.LocalTarget, "local.settings.json", true)], layers.Layers);
        Assert.Equal(new StateValue.Plain("u"), layers.Keys.Single(k => k.Key == "Api:Url").Values[0].Value);
        Assert.Equal(Fp(Canary), layers.Keys.Single(k => k.Key == "Db:Password").Values[0].Value);
    }

    [Fact]
    public async Task Bound_appsettings_file_is_marked_bound_and_not_listed_twice()
    {
        var rig = new Rig();
        var binding = Binding with { ValuesTarget = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Development.json") };
        rig.AppSettings.Files["appsettings.json"] = [];
        rig.AppSettings.Files["appsettings.Development.json"] = [];

        var layers = await rig.GetAsync(binding: binding);

        Assert.Equal(
            [
                new ConfigLayer(ConfigLayerKind.AppSettings, "appsettings.json", false),
                new ConfigLayer(ConfigLayerKind.AppSettingsEnvironment, "appsettings.Development.json", true),
            ],
            layers.Layers);
    }

    [Fact]
    public async Task Secrets_target_named_like_the_runtime_appsettings_file_is_one_masked_framework_layer()
    {
        var rig = new Rig();
        var binding = Binding with { SecretsTarget = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson, "appsettings.Development.json") };
        rig.AppSettings.Files["appsettings.Development.json"] = [V("Api:Key", Canary)];
        rig.AppSettingsLocal.Files["appsettings.Development.json"] = [V("Api:Key", Canary)];

        var layers = await rig.GetAsync(binding: binding);

        Assert.Equal([new ConfigLayer(ConfigLayerKind.AppSettingsEnvironment, "appsettings.Development.json", true)], layers.Layers);
        Assert.Equal(Fp(Canary), Assert.Single(Assert.Single(layers.Keys).Values).Value);
        Assert.DoesNotContain(Canary, layers.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Values_target_named_like_the_runtime_appsettings_file_is_one_plain_bound_framework_layer()
    {
        var rig = new Rig();
        var binding = Binding with { ValuesTarget = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson, "appsettings.development.json") };
        rig.AppSettingsLocal.Files["appsettings.development.json"] = [V("Api:Url", "u")];

        var layers = await rig.GetAsync(binding: binding);

        Assert.Equal([new ConfigLayer(ConfigLayerKind.AppSettingsEnvironment, "appsettings.development.json", true)], layers.Layers);
        Assert.Equal(new StateValue.Plain("u"), Assert.Single(Assert.Single(layers.Keys).Values).Value);
    }

    [Fact]
    public async Task Bound_appsettings_file_of_another_runtime_environment_is_not_a_layer()
    {
        var rig = new Rig();
        var binding = Binding with { ValuesTarget = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Staging.json") };
        rig.AppSettings.Files["appsettings.Staging.json"] = [V("A", "1")];

        var layers = await rig.GetAsync(binding: binding);

        Assert.Empty(layers.Layers);
    }

    [Fact]
    public async Task Runtime_environment_that_is_not_a_valid_file_name_part_has_no_environment_layer()
    {
        var rig = new Rig();
        rig.AppSettings.Files["appsettings.json"] = [];

        var layers = await rig.GetAsync("My.Env");

        Assert.Equal([ConfigLayerKind.AppSettings], layers.Layers.Select(l => l.Kind));
    }

    [Fact]
    public async Task Azure_reference_relation_to_the_winner()
    {
        var rig = new Rig();
        rig.Snapshot(Item("Same", "x"), Item("Differs", "azure"), Item("OnlyAzure", "z"));
        rig.AppSettings.Files["appsettings.json"] = [V("Same", "x"), V("Differs", "local"), V("OnlyLocal", "l")];

        var layers = await rig.GetAsync();

        var keys = layers.Keys.ToDictionary(k => k.Key);
        Assert.Equal(AzureRelation.Same, keys["Same"].Relation);
        Assert.Equal(AzureRelation.Differs, keys["Differs"].Relation);
        Assert.Equal(new StateValue.Plain("azure"), keys["Differs"].Azure);
        Assert.Equal(AzureRelation.MissingInAzure, keys["OnlyLocal"].Relation);
        Assert.Null(keys["OnlyLocal"].Azure);
        Assert.Equal(AzureRelation.MissingLocally, keys["OnlyAzure"].Relation);
        Assert.Null(keys["OnlyAzure"].WinnerLayerIndex);
        Assert.Empty(keys["OnlyAzure"].Values);
    }

    [Fact]
    public async Task Azure_is_a_reference_row_and_never_the_winner()
    {
        var rig = new Rig();
        rig.Snapshot(Item("A", "azure"));
        rig.AppSettings.Files["appsettings.json"] = [V("A", "local")];

        var key = Assert.Single((await rig.GetAsync()).Keys);

        Assert.Equal(0, key.WinnerLayerIndex);
        Assert.Equal(AzureRelation.Differs, key.Relation);
    }

    [Fact]
    public async Task Masked_local_secret_compares_with_a_plain_Azure_value_by_fingerprint()
    {
        var rig = new Rig();
        rig.Snapshot(Item("Db:Password", Canary));
        rig.UserSecrets.Files["secrets.json"] = [V("Db:Password", Canary)];

        var key = Assert.Single((await rig.GetAsync()).Keys);

        Assert.Equal(AzureRelation.Same, key.Relation);
    }

    [Fact]
    public async Task Without_a_snapshot_or_active_environment_the_relation_is_unknown()
    {
        var rig = new Rig();
        rig.AppSettings.Files["appsettings.json"] = [V("A", "1")];

        var noSnapshot = Assert.Single((await rig.GetAsync()).Keys);
        rig.Snapshot(Item("A", "1"));
        var noActive = Assert.Single((await rig.GetAsync(binding: Binding with { ActiveEnvironment = null })).Keys);

        Assert.Equal((AzureRelation.Unknown, (StateValue?)null), (noSnapshot.Relation, noSnapshot.Azure));
        Assert.Equal(AzureRelation.Unknown, noActive.Relation);
    }

    [Fact]
    public async Task A_kind_without_a_registered_target_is_skipped()
    {
        var service = new ConfigLayersService([new FileTarget(LocalTargetKind.UserSecrets)], new FakeUserStateStore(), Fingerprinter);

        var layers = await service.GetAsync(Binding, "Development", Ct);

        Assert.Empty(layers.Layers);
    }
}
