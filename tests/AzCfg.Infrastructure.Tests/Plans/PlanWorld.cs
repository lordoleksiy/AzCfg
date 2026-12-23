using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Infrastructure.Tests.Plans;

/// <summary>Dev and stage in the in-memory Azure world, a plan service over them, and a Key Vault that refuses every value read (ADR 0024 D4).</summary>
internal sealed class PlanWorld
{
    public const string DevStore = "https://appcs-dev.azconfig.io";
    public const string StageStore = "https://appcs-stage.azconfig.io";
    public const string ProdStore = "https://appcs-prod.azconfig.io";
    public const string SharedStore = "https://appcs-shared.azconfig.io";
    public const string DevKv = "https://kv-dev.vault.azure.net";
    public const string StageKv = "https://kv-stage.vault.azure.net";
    public const string Canary = "CANARY-value-7731";

    public static readonly ConfigEnvironment Dev = new("dev", new(DevStore), null, false);
    public static readonly ConfigEnvironment Stage = new("stage", new(StageStore), null, false);
    public static readonly ConfigEnvironment Prod = new("prod", new(ProdStore), null, true);

    /// <summary>Label mode: the environment shares a store and owns the label <c>stage</c>.</summary>
    public static readonly ConfigEnvironment LabelStage = new("stage", new(SharedStore), "stage", false, "stage");

    public InMemoryAppConfig Config { get; } = new();

    public InMemorySecretStore Vault { get; } = new();

    public GuardedSecrets Secrets { get; }

    public IReadOnlyList<ConfigEnvironment> Environments { get; set; } = [Dev, Stage, Prod];

    public ProjectBinding Binding { get; set; }

    public FakeTime Time { get; } = new();

    public PlanFileService Service { get; }

    public PlanWorld(bool boundVault = true)
    {
        Secrets = new(Vault);
        var target = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, "repo/Orders.csproj", LocalFileFormat.NestedJson);
        Binding = new("repo", "orders", target, target, boundVault ? new Dictionary<string, Uri> { ["stage"] = new(StageKv) } : new Dictionary<string, Uri>());
        Service = new(Config, Secrets, Time);
    }

    public PlanFileService ServiceOver(IConfigStore store) => new(store, Secrets, Time);

    /// <summary>A secret and the setting that references it (versionless, as the portal does).</summary>
    public Uri AddSecretKey(string store, string key, string kv, string name, string value = Canary)
    {
        var uri = Vault.Add(kv, name, value);
        Config.SetSecretReference(store, key, uri);
        return uri;
    }

    public Task<PlanFile> TransferAsync(ConfigEnvironment from, ConfigEnvironment to, PromoteOptions? options = null, IReadOnlyList<string>? keys = null) =>
        Service.CreateTransferAsync(Binding, from, to, options ?? new(), keys, default);

    public Task<PlanFile> EditAsync(ConfigEnvironment env, params PlanEdit[] edits) => Service.CreateEditAsync(Binding, env, edits, default);

    public Task<PlanCheck> CheckAsync(PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs = null) =>
        Service.CheckAsync(Binding, Environments, file, inputs, default);

    public Task<PlanApplyResult> ApplyAsync(PlanFile file, IReadOnlySet<ScopedKey>? selected = null, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs = null, ApplyOptions? options = null) =>
        Service.ApplyAsync(Binding, Environments, file, selected, inputs, options ?? new(), default);

    public static ScopedKey Key(string key, ConfigScope scope = ConfigScope.Service) => new(scope, key);

    public static IReadOnlyDictionary<ScopedKey, PlanInput> Inputs(params (string Key, PlanInput Input)[] inputs) =>
        inputs.ToDictionary(i => Key(i.Key), i => i.Input);

    /// <summary>Round trip through the file, as a client does.</summary>
    public static PlanFile Reread(PlanFile file) => PlanFileSerializer.Read(PlanFileSerializer.Write(file));

    public string? Text(string store, string key, string? label = null) => Config.Get(store, key, label)?.Text;

    public sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The in-memory Key Vault that counts what is asked, never gives a value and can fail listing.</summary>
    public sealed class GuardedSecrets(InMemorySecretStore inner) : ISecretStore
    {
        public int ValueReads { get; private set; }

        public List<Uri> Lists { get; } = [];

        public List<string> Writes { get; } = [];

        public bool ListThrows { get; set; }

        public Task<string> GetAsync(Uri secretUri, CancellationToken ct)
        {
            ValueReads++;
            throw new InvalidOperationException("A plan file never reads a secret value.");
        }

        public async Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct)
        {
            Writes.Add(name);
            return await inner.SetAsync(vaultUri, name, value, ct);
        }

        public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => inner.ExistsAsync(secretUri, ct);

        public Task<SecretPresence> GetPresenceAsync(Uri secretUri, CancellationToken ct) => inner.GetPresenceAsync(secretUri, ct);

        public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct)
        {
            Lists.Add(vaultUri);
            return ListThrows ? throw new UnauthorizedAccessException("no access, value=CANARY") : inner.ListNamesAsync(vaultUri, ct);
        }
    }
}
