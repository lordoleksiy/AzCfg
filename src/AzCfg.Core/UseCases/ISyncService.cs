using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.UseCases;

public interface ISyncService
{
    /// <summary>Pulls <paramref name="env"/>; without <paramref name="force"/> it writes nothing and returns a blocked result when local files have unpushed changes.</summary>
    Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, IProgress<SyncProgress>? progress, bool force, CancellationToken ct);

    /// <summary>
    /// Pull with <see cref="PullOptions"/> (ADR 0017 D5): as <see cref="PullAsync(ProjectBinding, ConfigEnvironment, IProgress{SyncProgress}?, bool, CancellationToken)"/>,
    /// plus the typed confirmation a protected environment needs before it is pulled into a tracked <c>appsettings*.json</c>.
    /// The default implementation ignores <see cref="PullOptions.ConfirmedEnvironment"/> (for test doubles); <c>SyncService</c> enforces it.
    /// </summary>
    Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, PullOptions options, IProgress<SyncProgress>? progress, CancellationToken ct) =>
        PullAsync(binding, env, progress, (options ?? throw new ArgumentNullException(nameof(options))).Force, ct);
    /// <summary>Edit JSON of the remote service and global keys (global under <c>@global</c>); secrets only as <c>{"@kv": name}</c>, their values are never read.</summary>
    Task<string> ExportJsonAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
    /// <summary>Edit JSON of service-scope keys in <paramref name="from"/> missing in <paramref name="to"/>; secrets are <c>{"@kv":"name","value":null}</c>. Global keys are excluded.</summary>
    Task<string> ExportPromoteJsonAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, CancellationToken ct);

    /// <summary>
    /// <see cref="ExportPromoteJsonAsync(ProjectBinding, ConfigEnvironment, ConfigEnvironment, CancellationToken)"/> plus what
    /// <paramref name="options"/> adds (ADR 0018 amendment 2, B5): changed keys with the value of <paramref name="from"/>, and its global
    /// keys under <c>@global</c>. Secret values are never read or compared. The default implementation ignores the options (for test doubles).
    /// </summary>
    Task<string> ExportPromoteJsonAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, CancellationToken ct) =>
        ExportPromoteJsonAsync(binding, from, to, ct);

    Task<SyncPlan> PlanPushAsync(ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct);

    /// <summary>
    /// The normalized local/remote/base comparison a future UI uses to show a diff (decision 3). Never carries a local secret
    /// value: a key that is a secret locally (secrets target, or a secret in the active environment's snapshot) is a
    /// <see cref="StateValue.Secret"/> even when <paramref name="env"/> does not know it as one.
    /// </summary>
    Task<ConfigDiff> DiffAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);

    /// <summary>
    /// Sync status of <paramref name="env"/> built from the local/remote/base comparison (ADR 0013): counters and keys only, never
    /// values. When <paramref name="env"/> is not <c>binding.ActiveEnvironment</c> (OrdinalIgnoreCase) nothing is read and the
    /// summary has <c>IsActive = false</c> with zero counts.
    /// </summary>
    Task<SyncSummary> StatusAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);

    Task<ApplyResult> ApplyAsync(SyncPlan plan, ApplyOptions options, CancellationToken ct);

    /// <summary>Reads the remote configuration of <c>binding.Service</c> in <paramref name="env"/>. Never calls <c>ISecretStore</c>.</summary>
    Task<RemoteConfig> ReadRemoteConfigAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);

    /// <summary>
    /// Pulls only <paramref name="keys"/> of <paramref name="env"/>, keeping every other local value. <paramref name="env"/> must
    /// equal <c>binding.ActiveEnvironment</c> (OrdinalIgnoreCase), else <see cref="InvalidOperationException"/> (also when there
    /// is no active environment). Before any write: the same gitignore and secrets-target safety steps as <see cref="PullAsync"/>.
    /// A selected key: remote plain → ValuesTarget (removed from SecretsTarget); KV reference → secret value to SecretsTarget
    /// (removed from ValuesTarget); missing remotely → removed locally; the scope marker follows the remote entry. Ignored
    /// keys are skipped (listed in Ignored). The snapshot is updated only for <paramref name="keys"/> (secrets as fingerprint).
    /// Returns counts; Blocked = false, LocalChanges = [].
    /// </summary>
    Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct);

    /// <summary>
    /// <see cref="PullSelectedAsync(ProjectBinding, ConfigEnvironment, IReadOnlyCollection{string}, CancellationToken)"/> with the typed
    /// confirmation of <see cref="PullOptions.ConfirmedEnvironment"/>: a protected environment into a tracked <c>appsettings*.json</c>
    /// without it is blocked (<see cref="PullBlockReason.EnvironmentNotConfirmed"/>, ADR 0017 D5); <see cref="PullOptions.Force"/> is
    /// not used here. The old overload is unconfirmed. The default implementation ignores the options (for test doubles).
    /// </summary>
    Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, PullOptions options, CancellationToken ct) =>
        PullSelectedAsync(binding, env, keys, ct);

    /// <summary>
    /// Resolves a local-files conflict of <paramref name="key"/> (active env only, same rule as <see cref="PullSelectedAsync(ProjectBinding, ConfigEnvironment, IReadOnlyCollection{string}, CancellationToken)"/>).
    /// KeepRemote = <c>PullSelectedAsync([key])</c>; a blocked pull (ADR 0017: protected environment into a tracked file, unpatchable
    /// file) throws <see cref="InvalidOperationException"/>. KeepLocal = the snapshot item of <paramref name="key"/> becomes the current
    /// remote item (removed when missing remotely); local files are untouched, so the next <c>PlanPushAsync(LocalFiles)</c>
    /// plans the local value (Add/Update; a local deletion is a Delete only with <c>LocalFiles.Delete</c>, else DeleteSkipped).
    /// </summary>
    Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictResolution resolution, CancellationToken ct);

    /// <summary>
    /// Names of the secrets in the vault new Key Vault references of <paramref name="env"/> point at: the bound vault, else the
    /// most frequent vault of the environment's references (service, then global) — the vault a plan resolves a bare secret name
    /// against. Names and enabled flags only, never values. No known vault → <c>Vault = null</c>, no names, nothing listed. A missing
    /// or forbidden vault throws. The default implementation knows no vault (for test doubles); <c>SyncService</c> lists them.
    /// </summary>
    Task<SecretNameList> ListSecretNamesAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) =>
        Task.FromResult(new SecretNameList(null, []));

    /// <summary>
    /// One App Configuration read and one Key Vault pass for a view (ADR 0019): <see cref="ReadRemoteConfigAsync"/>,
    /// <see cref="DiffAsync"/> and <see cref="StatusAsync"/> results from the same read. The default implementation composes the three
    /// calls (for test doubles); <c>SyncService</c> reads once.
    /// </summary>
    async Task<SyncInspection> InspectAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct) =>
        new(await ReadRemoteConfigAsync(binding, env, ct), await DiffAsync(binding, env, ct), await StatusAsync(binding, env, ct));

    /// <summary>
    /// <see cref="InspectAsync(ProjectBinding, ConfigEnvironment, CancellationToken)"/> for a remote configuration already read
    /// (ADR 0019, after a local write): no App Configuration read, only the local files are read again; Key Vault references are
    /// fingerprinted again. <see cref="SyncInspection.Remote"/> is <paramref name="prefetched"/>. The default implementation
    /// composes <see cref="DiffAsync"/> and <see cref="StatusAsync"/> (for test doubles).
    /// </summary>
    async Task<SyncInspection> InspectAsync(ProjectBinding binding, ConfigEnvironment env, RemoteConfig prefetched, CancellationToken ct) =>
        new(prefetched, await DiffAsync(binding, env, ct), await StatusAsync(binding, env, ct));
}
