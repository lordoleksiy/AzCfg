# AzCfg UI — type contracts

Section 7 of `docs/ui-mvp-plan.md`, moved here unchanged on 2026-12-23. Search it by type name instead of reading it whole.
Where it differs from the code, the code wins (some signatures have changed since).

## 7. Contracts

Binding 1:1 (change only via 0.6). XML `<summary>` in code carries the comments of these blocks. One type per file.

### 7.1 Core (additive)
```csharp
// ---- F1: AzCfg.Core.Abstractions / AzCfg.Core.Model (types only; implementation I1) ----
public interface IWorkspaceScanner
{
    /// Solutions (only .csproj entries, absolute paths), projects (via IProjectDetector) and well-known config files in
    /// each project folder. A broken solution file is skipped with a logged warning and never fails the scan.
    Task<WorkspaceScan> ScanAsync(string rootPath, CancellationToken ct);
}
public enum SolutionFormat { Sln, Slnx }
public sealed record SolutionInfo(string Path, string Name, SolutionFormat Format, IReadOnlyList<string> ProjectPaths);
public enum ConfigFileKind { AppSettings, AppSettingsEnvironment, AppSettingsLocal, LocalSettings, UserSecrets }
/// EnvironmentName only for AppSettingsEnvironment (appsettings.{Env}.json); UserSecrets: Exists = false when the file does not exist yet.
public sealed record ConfigFileInfo(string Path, ConfigFileKind Kind, string? EnvironmentName, bool Exists);
public sealed record WorkspaceProject(ProjectInfo Project, IReadOnlyList<ConfigFileInfo> ConfigFiles);
public sealed record WorkspaceScan(string RootPath, IReadOnlyList<SolutionInfo> Solutions, IReadOnlyList<WorkspaceProject> Projects);

// ---- C1: AzCfg.Core.Mapping ----
// KeyMapper — add:
/// Secret name of a Key Vault secret URI: the segment after "secrets/" (a version segment is ignored).
/// ArgumentException when the URI has no "secrets/<name>" segment. ThreeWayDiff.SecretName(Uri) delegates to it.
public static string SecretNameOf(Uri secretUri);

public sealed record ScopedKey(ConfigScope Scope, string Key);

/// Pure edits of edit-JSON text (format of JsonProjection.ToEditJson: nesting by ':', Global under "@global"; an object
/// with "@kv" is a leaf). Returns indented JSON (2 spaces); existing properties keep their order, new ones are appended.
/// Invalid JSON → JsonException; a path through a leaf, or a leaf where an object is (and vice versa) → ArgumentException
/// naming the key. Messages never contain values.
public static class EditJsonPatch
{
    public static string SetPlain(string editJson, ScopedKey key, string value);
    public static string SetSecretReference(string editJson, ScopedKey key, string secretName);          // {"@kv": name}
    /// {"@kv": name, "value": value}. The result contains the secret: pass it straight to Core; never store, log or render it.
    public static string SetSecretValue(string editJson, ScopedKey key, string secretName, SecretString value);
    /// No-op when missing; removes parents that become empty and an empty "@global".
    public static string Remove(string editJson, ScopedKey key);
    /// `target` with the node of `key` taken from `source` (removed from target when `source` has none).
    public static string CopyKey(string source, string target, ScopedKey key);
    /// Deep clone of the node of `key`, or null.
    public static JsonNode? Get(string editJson, ScopedKey key);
    /// Leaves that differ between two texts (added, removed or changed; a secret reference compares as its JSON),
    /// ordered by scope (Global first) then key, ordinal.
    public static IReadOnlyList<ScopedKey> ChangedKeys(string before, string after);
}

// ---- C1: AzCfg.Core.Sync ----
public static class PlanSelection
{
    /// Restricts `plan` to `keys` (ordinal): Changes whose (After ?? Before).Key is in keys, Conflicts and Warnings whose
    /// Key is in keys. A CreateSecret with Before == null and After == null (awaiting a vault, its key is unknown) is kept
    /// regardless of keys. Recomputes TouchesGlobal (a selected change other than Delete whose After or Before has Scope
    /// Global) and RequiresVaultChoice (a selected CreateSecret with After == null). Binding, Environment unchanged.
    /// Applying the result updates the snapshot only for the selected keys (existing ApplyAsync rule).
    public static SyncPlan Select(SyncPlan plan, IReadOnlySet<string> keys);
}
public enum ComparisonKind { Same, Different, OnlyLeft, OnlyRight }
/// One key of two effective configurations (after ScopeMerger). Secret values are never involved.
public sealed record ComparisonItem(string Key, ComparisonKind Kind, ConfigEntry? Left, ConfigEntry? Right);
public static class EnvironmentComparer
{
    /// Matches by Key (ordinal), ordered by Key. Plain↔Plain: ordinal value equality. KeyVaultRef↔KeyVaultRef (or
    /// ResolvedSecret, value ignored): equal KeyMapper.SecretNameOf (vault hosts may differ). Plain↔reference: Different.
    /// Scope and label do not affect Kind. A duplicate key within one side → ArgumentException naming the key.
    public static IReadOnlyList<ComparisonItem> Compare(IReadOnlyList<ConfigEntry> left, IReadOnlyList<ConfigEntry> right);
}

// ---- C2: AzCfg.Core.Sync ----
// PushSource — change:
/// Push from developer-edited JSON (azcfg edit, UI drafts). BaseJson = the edit JSON the edit started from. With BaseJson,
/// PlanPushAsync uses it (parsed with FromEditJson and the known secrets) as the 3-way base instead of the current remote:
/// Azure changes made after the export are not reverted, keys changed on both sides become Conflicts. Without BaseJson
/// the behaviour is unchanged (base = current remote).
public sealed record EditedJson(string Json, string? BaseJson = null) : PushSource;
// EditedJson and Promote get PrintMembers: "Json = ***" (+ "BaseJson = ***" or "BaseJson = null"; Promote keeps
// "FromEnvironment = <name>").

/// Effective remote configuration of a service in one environment, without secret values: Entries = after LabelSelector
/// (ADR 0008) and ScopeMerger (one entry per key, service overrides global), labels and ETags kept; Shadowed = global
/// entries hidden by a service override.
public sealed record RemoteConfig(ConfigEnvironment Environment, IReadOnlyList<ConfigEntry> Entries, IReadOnlyList<ConfigEntry> Shadowed)
{
    public IReadOnlyList<SyncWarning> Warnings { get; init; } = [];
}
public enum ConflictResolution { KeepLocal, KeepRemote }
public enum ApplyBlocker { Conflicts, VaultChoiceRequired, EnvironmentNotConfirmed, GlobalNotConfirmed }
public static class ApplyGuard
{
    /// Every reason ApplyAsync refuses `plan` with `options`, in this order; empty → ApplyAsync proceeds.
    /// SyncService.ApplyAsync calls it and throws InvalidOperationException with today's message of the first blocker.
    public static IReadOnlyList<ApplyBlocker> Check(SyncPlan plan, ApplyOptions options);
}

// ---- C2: AzCfg.Core.UseCases.ISyncService — add (CLI test stubs: => throw new NotSupportedException()) ----
/// Reads the remote configuration of binding.Service in env. Never calls ISecretStore.
Task<RemoteConfig> ReadRemoteConfigAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
/// Pulls only `keys` of `env`, keeping every other local value. `env` must equal binding.ActiveEnvironment
/// (OrdinalIgnoreCase), else InvalidOperationException (also when there is no active environment). Before any write: the
/// same gitignore and secrets-target safety steps as PullAsync. A selected key: remote plain → ValuesTarget (removed from
/// SecretsTarget); KV reference → secret value to SecretsTarget (removed from ValuesTarget); missing remotely → removed
/// locally; the scope marker follows the remote entry. Ignored keys are skipped (listed in Ignored). The snapshot is
/// updated only for `keys` (secrets as fingerprint). Returns counts; Blocked = false, LocalChanges = [].
Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct);
/// Resolves a local-files conflict of `key` (active env only, same rule as PullSelectedAsync).
/// KeepRemote = PullSelectedAsync([key]). KeepLocal = the snapshot item of `key` becomes the current remote item (removed
/// when missing remotely); local files are untouched, so the next PlanPushAsync(LocalFiles) plans the local value
/// (Add/Update; a local deletion is a Delete only with LocalFiles.Delete, else DeleteSkipped).
Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictResolution resolution, CancellationToken ct);
```

#### 1.7.0 additions (ADR 0024)
```csharp
// ---- 1.7.0 additions (ADR 0024): AzCfg.Core.Plans, AzCfg.Core.Sync ----
public sealed record PlanFile(DateTimeOffset CreatedAt, string Service, PlanFileSide? Source, PlanFileSide Target, IReadOnlyList<PlanFileRow> Changes);
    // const int Version = 1; only version read or written
public sealed record PlanFileSide(string Environment, Uri Store, string? Label = null);
public sealed record PlanFileRow(string Key, ConfigScope Scope, PlanOperation Operation, PlanExpected Expected); // + Value, Sensitive, SecretName, Vault, SourceETag, Status?, Reason? (init)
public sealed record PlanExpected(bool Exists, string? ETag = null, PlanExpectedSecret? Secret = null);
public sealed record PlanExpectedSecret(string Name, bool? Exists, DateTimeOffset? UpdatedOn = null);
public enum PlanOperation { Set, Delete, Reference }
public enum PlanStatus { Ready, RequiresInput, Blocked, NoChange }
public enum PlanReason { SecretValueInFile, SecretUpdated, Stale, OtherLabel, VaultUnknown, VaultMismatch, SecretNotFound, SecretDisabled, SecretNotChecked, DuplicateSecret }
public sealed class PlanFileException(string message, Exception? innerException = null) : Exception(message, innerException);
public static class PlanFileSerializer { public static PlanFile Read(string json); public static string Write(PlanFile file); }
public static class PlanFileRows { public static PlanFile PlanAgain(PlanFile file, PlanCheck check, IReadOnlySet<ScopedKey> ids); }
public sealed record PlanCheck(string Service, string? Source, string Target, IReadOnlyList<PlanCheckRow> Rows, SyncPlan Plan)
    // + Warnings (init), bool CanApply => every row Ready or NoChange
public sealed record PlanCheckRow(string Key, ConfigScope Scope, PlanOperation Operation, PlanStatus Status); // + Reason, Message, Sensitive, Value, Current, SecretName, Vault, SecretExists, SecretAction, CanKeepPlain, Now (init)
public sealed record PlanApplyResult(PlanCheck Check, ApplyResult? Result);
public abstract record PlanInput { public sealed record Value(SecretString Text, bool KeepPlain = false) : PlanInput; public sealed record Link(string SecretName) : PlanInput; }
public abstract record PlanEdit(ScopedKey Id) { public sealed record Set(ScopedKey Id, string? Value); public sealed record Delete(ScopedKey Id); public sealed record Reference(ScopedKey Id, string SecretName); }
public interface IPlanFileService
{
    Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct);
    Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct);
    /// Writes nothing. Environments: the person's; the target must match one of them (store and label), else PlanFileException.
    Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct);
    /// Checks the selected rows again (null = all); writes only when each is Ready or NoChange.
    Task<PlanApplyResult> ApplyAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlySet<ScopedKey>? selected, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, ApplyOptions options, CancellationToken ct);
}
public sealed class PlanFileService(IConfigStore store, ISecretStore secrets, TimeProvider? time = null) : IPlanFileService;
public sealed record CompareOptions(bool SecretValues = false);
public enum SecretValueComparison { Same, Different, Unreadable }

```

### 7.2 Infrastructure
```csharp
// ---- F1: AzCfg.Infrastructure.Azure ----
public enum AzureErrorKind { Auth, Forbidden, NotFound, PreconditionFailed, Network, Validation, Other }
public static class AzureErrors
{
    /// Today's CliErrors.Describe texts unchanged, plus 404, 412 and network texts.
    public static string Describe(Exception ex);
    /// AuthenticationFailedException, CredentialUnavailableException, 401 → Auth; 403 → Forbidden; 404 → NotFound;
    /// 412 → PreconditionFailed; HttpRequestException, TaskCanceledException not caused by the token,
    /// RequestFailedException{Status: 0} → Network; ArgumentException, JsonException, InvalidOperationException → Validation;
    /// anything else → Other.
    public static AzureErrorKind Classify(Exception ex);
}
// CliErrors.Describe(ex) => AzureErrors.Describe(ex).

// ---- I1 ----
// DependencyInjection.AddAzCfg: services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
// AppConfigStore, the SecretClient factory of KeyVaultSecretStore and ArmClient take it from the IServiceProvider;
// services.AddSingleton<IWorkspaceScanner, WorkspaceScanner>().
// JsonUserStateStore: private SemaphoreSlim(1,1) around every write and the read-modify-write of SaveBindingAsync.

// ---- T1: AzCfg.Infrastructure.InMemory (moved from tests/AzCfg.Cli.Tests/Scenario, behaviour unchanged, public) ----
// InMemoryAppConfig, RemoteSetting, InMemorySecretStore, InMemoryUserStateStore, InMemoryLocalTarget (Kind = UserSecrets;
// its xunit Assert helpers become LINQ Single(...) / InvalidOperationException), FixedProjectDetector, FixedResourceDiscovery.
/// Unsigned JWT access token with "upn"/"preferred_username" and "tid" claims, valid for 1 hour; for tests and --demo.
public sealed class StaticTokenCredential(string account = "demo@azcfg.local", string tenantId = "00000000-0000-0000-0000-000000000000") : TokenCredential;
/// The in-memory Azure + user state of one test or demo session.
public sealed class InMemoryWorld
{
    public InMemoryAppConfig AppConfig { get; } = new();
    public InMemorySecretStore Secrets { get; } = new();
    public InMemoryUserStateStore State { get; } = new();
    public InMemoryLocalTarget UserSecrets { get; } = new();
    public FixedResourceDiscovery Discovery { get; } = new();
    public StaticTokenCredential Credential { get; init; } = new();
    /// null keeps the real CsprojDetector (scans real folders).
    public FixedProjectDetector? Detector { get; init; }
}
public static class InMemoryServiceCollectionExtensions
{
    /// Call after AddAzCfg(): replaces IConfigStore, ISecretStore, IUserStateStore, IResourceDiscovery and TokenCredential
    /// with the world's instances, IProjectDetector when world.Detector is set, and the UserSecretsTarget registration of
    /// ILocalTarget with world.UserSecrets (AppSettingsLocalTarget stays real).
    public static IServiceCollection AddAzCfgInMemory(this IServiceCollection services, InMemoryWorld world);
}
```

### 7.3 Application (`AzCfg.Ui.Application`, F1; one type per file, folder = namespace suffix)
```csharp
// ---- Operations ----
public enum OperationKind { Read, Write }
public enum OperationErrorKind { Auth, Forbidden, NotFound, PreconditionFailed, Network, Validation, Other }
public sealed record OperationInfo(Guid Id, string Title, OperationKind Kind, DateTimeOffset StartedAt);
public sealed record OperationOutcome(OperationInfo Info, bool Succeeded, string? Message, DateTimeOffset FinishedAt);
public abstract record OperationResult<T>
{
    public sealed record Success(T Value) : OperationResult<T>;
    public sealed record Failed(string Message, OperationErrorKind Kind) : OperationResult<T>;
    public sealed record Cancelled : OperationResult<T>;
}
public interface IOperationRunner                                          // singleton
{
    IReadOnlyList<OperationInfo> Running { get; }
    IReadOnlyList<OperationOutcome> Recent { get; }                        // last 20, newest first
    event Action? Changed;
    /// Read: cancelled by uiToken. Write: ignores uiToken, runs with ApplicationStopping (AD-9). Never throws.
    Task<OperationResult<T>> RunAsync<T>(string title, OperationKind kind, Func<CancellationToken, Task<T>> work, CancellationToken uiToken);
    Task<OperationResult<bool>> RunAsync(string title, OperationKind kind, Func<CancellationToken, Task> work, CancellationToken uiToken);
}

// ---- Security ----
public static class SecretPolicy                                           // implemented by F1
{
    public const string Mask = "••••••";
    /// AD-6 (3): true when the diff's Remote/Base value is StateValue.Secret, or `remote` is a KeyVaultRef/ResolvedSecret,
    /// or `localSource` == binding.SecretsTarget while binding.SecretsTarget != binding.ValuesTarget.
    public static bool IsSecret(DiffItem? diff, ConfigEntry? remote, LocalTargetBinding? localSource, ProjectBinding binding);
}

// ---- Workspace ----
/// Root of the UI's own files. AzCfgUiApp registers new UiStatePaths(UiHostOptions.StateRoot); --demo re-registers it
/// with the demo folder (last registration wins).
public sealed record UiStatePaths(string Root);
public sealed record WorkspaceEntry(string RootPath, string DisplayName, DateTimeOffset LastOpened, bool Pinned);
public interface IWorkspaceRegistry                                        // <UiStatePaths.Root>/ui/workspaces.json
{
    Task<IReadOnlyList<WorkspaceEntry>> ListAsync(CancellationToken ct);  // pinned first, then LastOpened desc
    Task AddOrTouchAsync(string rootPath, CancellationToken ct);
    Task RemoveAsync(string rootPath, CancellationToken ct);              // never touches projects.json
    Task SetPinnedAsync(string rootPath, bool pinned, CancellationToken ct);
}
public sealed record ProjectNode(WorkspaceProject Project, ProjectBinding? Binding) { public string Id => Project.Project.CsprojPath; }
public sealed record SolutionNode(SolutionInfo Solution, IReadOnlyList<ProjectNode> Projects);
public sealed record WorkspaceTree(string RootPath, IReadOnlyList<SolutionNode> Solutions, IReadOnlyList<ProjectNode> LooseProjects);
public sealed record ProjectSetupProposal(ProjectInfo Project, ProjectResolution Resolution);
public interface IWorkspaceService
{
    /// Scan + binding lookup (G4) + registry touch.
    Task<WorkspaceTree> OpenAsync(string rootPath, CancellationToken ct);
    /// IProjectService.ResolveAsync(folder of the .csproj) + G19 for a bound project.
    Task<ProjectSetupProposal> ProposeSetupAsync(ProjectNode project, CancellationToken ct);
    /// New binding: RepoPath = folder of the .csproj. Existing (project.Binding): its RepoPath, changed keys go through
    /// IProjectSettingsService (vaults and ignore kept; a new service clears ActiveEnvironment and snapshots — G5, M1).
    Task<ProjectBinding> BindAsync(ProjectNode project, string service, LocalTargetBinding values, LocalTargetBinding secrets, CancellationToken ct);
    Task<ProjectBinding> SetVaultAsync(ProjectBinding binding, string environment, Uri? vault, CancellationToken ct); // null removes
    Task<ProjectBinding> AddIgnoreAsync(ProjectBinding binding, string pattern, CancellationToken ct);              // IProjectService
    Task<ProjectBinding> RemoveIgnoreAsync(ProjectBinding binding, string pattern, CancellationToken ct);
}
public sealed record DirectoryItem(string Name, string FullPath, bool HasDotNetProjects);
public sealed record DirectoryListing(string? Path, string? Parent, IReadOnlyList<DirectoryItem> Items); // Path null → roots
public interface IDirectoryBrowser
{
    Task<DirectoryListing> ListAsync(string? path, CancellationToken ct); // folders only, no hidden; no access → empty
    IReadOnlyList<string> Complete(string partialPath, int max = 20);
}

// ---- Environments ----
public enum EnvironmentKind { Development, Staging, Production, Custom }
// EnvironmentRules — static class created by S1 (not F1):
//   bool IsActive(ProjectBinding binding, ConfigEnvironment env)              ActiveEnvironment == Name, OrdinalIgnoreCase
//   ConfigEnvironment? SelectDefault(IReadOnlyList<ConfigEnvironment> envs, ProjectBinding? binding)   active (if listed) → "dev" → first → null
//   EnvironmentKind KindOf(ConfigEnvironment env)     IsProtected → Production; dev|development → Development;
//                                                     stage|stg|staging|test|qa|uat → Staging; else Custom
/// Profile as saved plus the environments resolved for operations; Environments is empty when Profile is null.
public sealed record EnvironmentsSnapshot(UserProfile? Profile, IReadOnlyList<ConfigEnvironment> Environments);
public interface IEnvironmentService
{
    Task<EnvironmentsSnapshot> LoadAsync(CancellationToken ct);
    Task<IReadOnlyList<EnvironmentCandidate>> DiscoverAsync(CancellationToken ct);
    Task<IReadOnlyList<string>> ListLabelsAsync(Uri store, CancellationToken ct);
    /// Saves the whole profile as given (Mode, DefaultLabel, GitIgnoreLocalFiles included) and returns the new snapshot.
    /// ArgumentException: empty or duplicate name (OrdinalIgnoreCase), endpoint not an absolute https URI.
    Task<EnvironmentsSnapshot> SaveAsync(UserProfile profile, CancellationToken ct);
}
public enum ConnectionState { Unknown, Checking, Connected, AuthRequired, Forbidden, Unreachable }
public sealed record AzureAccountStatus(ConnectionState State, string? Account, string? TenantId, string? Message);
public sealed record EnvironmentHealth(string Environment, ConnectionState State, string? Message, DateTimeOffset CheckedAt);
public interface IAzureStatusService                                       // singleton; results cached 5 min
{
    AzureAccountStatus Account { get; }
    IReadOnlyDictionary<string, EnvironmentHealth> Environments { get; }  // by name, OrdinalIgnoreCase
    event Action? Changed;
    /// Token for https://management.azure.com/.default; account/tenant from JWT claims (upn | unique_name |
    /// preferred_username, tid; base64url decode without validation, display only). Token never stored or logged.
    Task<AzureAccountStatus> CheckAccountAsync(CancellationToken ct);
    /// Probe: first item of IConfigStore.ReadAsync(env, service), or of ListServicePrefixesAsync when service is null.
    Task<EnvironmentHealth> CheckEnvironmentAsync(ConfigEnvironment env, string? service, CancellationToken ct);
}

// ---- Configuration (Browse, Compare, local values, reveal) ----
public enum ConfigSide { Local, Remote }
/// Value is null when Masked.
public sealed record LocalCell(string? Value, bool Masked, LocalTargetBinding Source, ConfigScope Scope);
/// Value and ShadowedGlobalValue only for plain values.
public sealed record RemoteCell(string? Value, bool IsSecret, Uri? SecretUri, string? SecretName, string? VaultHost,
    ConfigScope Scope, string? Label, string? ShadowedGlobalValue);
/// Status null in remote-only views and for ignored keys.
public sealed record ConfigRow(string Key, DiffKind? Status, bool IsSecret, bool IsIgnored, LocalCell? Local, RemoteCell? Remote);
public sealed record ConfigurationView(ProjectBinding Binding, ConfigEnvironment Environment, bool IsRemoteOnly,
    IReadOnlyList<ConfigRow> Rows, IReadOnlyList<SyncWarning> Warnings, DateTimeOffset LoadedAt);
public sealed record ConfigFilter(string? Text = null, bool ChangedOnly = false, bool SecretsOnly = false, bool IgnoredOnly = false, ConfigScope? Scope = null);
// ConfigFilters — static class created by S2: IReadOnlyList<ConfigRow> Apply(IReadOnlyList<ConfigRow> rows, ConfigFilter filter)
//   text matches the key (ignore case) and plain unmasked values; never secret values.
public interface IConfigurationService
{
    /// Active env: DiffAsync + ReadRemoteConfigAsync + ReadAsync of each target (Source, Scope, ignored keys). Other env:
    /// ReadRemoteConfigAsync only — IsRemoteOnly, no ISecretStore call. Masking per SecretPolicy. Ignored keys are rows
    /// with IsIgnored = true and Status = null. Rows ordered by key (ordinal).
    Task<ConfigurationView> LoadAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
    /// Remote: ToEditJson of the remote entries ({"@kv": name}, "@global"). Local: nested JSON of local values with
    /// secret values replaced by "***".
    string ToJson(ConfigurationView view, ConfigSide side);
}
// CompareSide is Core's AzCfg.Core.Sync.CompareSide { Local, Environment(ConfigEnvironment Env) } (M1: no UI copy).
public enum CompareResult { Same, Different, OnlyLeft, OnlyRight }
/// Value only for plain values.
public sealed record CompareCell(string? Value, bool IsSecret, string? SecretName, ConfigScope Scope, string? Label);
public sealed record CompareRow(string Key, CompareResult Result, CompareCell? Left, CompareCell? Right);
public sealed record ComparisonView(ProjectBinding Binding, CompareSide Left, CompareSide Right, IReadOnlyList<CompareRow> Rows,
    int IgnoredCount, string LeftJson, string RightJson, DateTimeOffset LoadedAt);
public interface ICompareService
{
    /// Remote↔Remote: two ReadRemoteConfigAsync + EnvironmentComparer (secrets by name). Local↔Remote (either order):
    /// DiffAsync(binding, env), Local vs Remote ignoring Base; a local secret equals a remote one when
    /// ISecretFingerprinter.Fingerprint(local) == remote fingerprint; ignored keys excluded (IgnoredCount).
    /// Local↔Local → ArgumentException. JSON per IConfigurationService.ToJson rules.
    Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);
}
public interface ILocalValuesService
{
    /// Writes through ILocalTarget.ReadAsync/WriteAsync (full rewrite, ADR 0009 formatting) and keeps the key's scope
    /// marker. Plain → ValuesTarget (removed from SecretsTarget); secret → SecretsTarget (removed from ValuesTarget).
    /// Writing a secret re-checks InspectAsync(SecretsTarget).IsSafeForSecrets → InvalidOperationException, nothing written.
    Task SetPlainAsync(ProjectBinding binding, string key, string value, CancellationToken ct);
    Task SetSecretAsync(ProjectBinding binding, string key, SecretString value, CancellationToken ct);
    Task RemoveAsync(ProjectBinding binding, string key, CancellationToken ct);              // no-op when missing
    Task SetScopeAsync(ProjectBinding binding, string key, ConfigScope scope, CancellationToken ct); // //@global marker
}
public interface ISecretRevealService
{
    Task<SecretString> RevealRemoteAsync(Uri secretUri, CancellationToken ct);
    Task<SecretString?> RevealLocalAsync(ProjectBinding binding, string key, CancellationToken ct);
}

// ---- Health (problems panel, UX1) ----
public sealed record ProblemRow(HealthSeverity Severity, HealthCheckKind Kind, string Message, string? Environment, string? Key, string? Fix);
public sealed record ProblemsReport(IReadOnlyList<ProblemRow> Rows) { int Errors; int Warnings; }   // errors first
public interface IProblemsService                                          // singleton; adapter over Core IHealthService, no rules of its own
{
    Task<ProblemsReport> CheckAsync(string repoPath, CancellationToken ct);
}

// ---- Sync (push/pull previews, drafts) ----
public enum ConflictChoice { KeepLocal, KeepRemote }
public enum PushOrigin { LocalFiles, Draft }
/// Key = (After ?? Before)?.Key, or the SecretName for a CreateSecret awaiting a vault (AwaitsVault). Before/After only plain.
public sealed record ChangeRow(string Key, ChangeKind Kind, ConfigScope Scope, bool IsSecret, string? Before, string? After, string? SecretName, bool AwaitsVault);
/// Base/Local/Remote only plain, else null.
public sealed record ConflictRow(string Key, ConfigScope Scope, bool IsSecret, string? Base, string? Local, string? Remote);
public sealed record PushPreview(ProjectBinding Binding, ConfigEnvironment Environment, PushOrigin Origin, SyncPlan Plan,
    IReadOnlyList<ChangeRow> Changes, IReadOnlyList<ConflictRow> Conflicts, IReadOnlyList<SyncWarning> Warnings);
/// Local/Remote only plain, else null.
public sealed record PullRow(string Key, DiffKind Kind, bool IsSecret, string? Local, string? Remote);
/// Incoming = Remote{Added,Modified,Deleted}; Conflicts = Conflict; LocalChanges = keys Local{Added,Modified,Deleted}.
public sealed record PullPreview(ProjectBinding Binding, ConfigEnvironment Environment, IReadOnlyList<PullRow> Incoming,
    IReadOnlyList<PullRow> Conflicts, IReadOnlyList<string> LocalChanges);
public sealed record ApplyConfirmation(string? TypedEnvironmentName, bool GlobalConfirmed);
public enum ApplyBlock { NothingSelected, Conflicts, VaultChoiceRequired, EnvironmentNotConfirmed, GlobalNotConfirmed }
public interface ISyncWorkflowService
{
    /// Active env only (AD-8), else InvalidOperationException. PlanPushAsync(LocalFiles(includeDeletes)).
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, CancellationToken ct);
    /// PlanPushAsync(IDraftService.ToPushSource(draft)); any env.
    Task<PushPreview> PreviewDraftAsync(RemoteDraft draft, CancellationToken ct);
    /// Core PlanSelection.Select; rows filtered accordingly.
    PushPreview Select(PushPreview preview, IReadOnlySet<string> keys);
    /// NothingSelected (no changes) + Core ApplyGuard mapped 1:1.
    IReadOnlyList<ApplyBlock> Check(PushPreview selected, ApplyConfirmation confirmation);
    Task<ApplyResult> ApplyAsync(PushPreview selected, ApplyConfirmation confirmation, CancellationToken ct);
    Task<IReadOnlyList<AzureResource>> ListVaultsAsync(CancellationToken ct);              // ordered by name
    /// Active env only. From DiffAsync.
    Task<PullPreview> PreviewPullAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
    Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, bool force, CancellationToken ct);
    Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct);
    Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictChoice choice, CancellationToken ct);
}
public sealed record DraftKey(ConfigScope Scope, string Key);
public sealed record DraftSecret(string SecretName, SecretString Value);
/// Pending Azure edits of one environment (AD-5). Json/BaseJson never contain secret values. PrintMembers prints only
/// the environment name and counts.
public sealed record RemoteDraft(ProjectBinding Binding, ConfigEnvironment Environment, string BaseJson, string Json,
    IReadOnlyDictionary<DraftKey, DraftSecret> Secrets);
public sealed record JsonDiagnostic(string Message, string? Key, int? Line, int? Column);
public interface IDraftService
{
    Task<RemoteDraft> StartAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct); // export; Base == Json
    RemoteDraft SetValue(RemoteDraft draft, DraftKey key, string value);
    /// Secret name: the existing reference's name (Json, else BaseJson), else
    /// KeyMapper.ToKeyVaultSecretName(KeyMapper.ToStoreKey(scope, service, key)). Json gets {"@kv": name}.
    RemoteDraft SetSecretValue(RemoteDraft draft, DraftKey key, SecretString value);
    RemoteDraft MoveToKeyVault(RemoteDraft draft, DraftKey key);       // the plain value becomes the secret value
    RemoteDraft Remove(RemoteDraft draft, DraftKey key);
    RemoteDraft Revert(RemoteDraft draft, DraftKey key);               // CopyKey(Base → Json), drops its pending secret
    /// Monaco edits; keeps Secrets whose key still holds {"@kv"} with the same name.
    RemoteDraft ReplaceJson(RemoteDraft draft, string json);
    /// FromEditJson on the injected text; no network; messages and keys only, never values.
    IReadOnlyList<JsonDiagnostic> Validate(RemoteDraft draft);
    /// EditJsonPatch.ChangedKeys(BaseJson, Json) ∪ Secrets keys.
    IReadOnlyList<DraftKey> PendingKeys(RemoteDraft draft);
    /// EditedJson(Json with secret values injected via EditJsonPatch.SetSecretValue, BaseJson).
    PushSource ToPushSource(RemoteDraft draft);
    /// Fresh export; KeepRemote: CopyKey(fresh → Json) and CopyKey(fresh → BaseJson) (key no longer pending); KeepLocal: CopyKey(fresh → BaseJson).
    Task<RemoteDraft> ResolveConflictAsync(RemoteDraft draft, string key, ConflictChoice choice, CancellationToken ct);
}
```

#### 1.7.0 additions (ADR 0024)
```csharp
// ---- 1.7.0 additions (ADR 0024): AzCfg.Ui.Application.PlanReview, Configuration, Launch ----
public sealed record LaunchRequest(string? Path, string? From = null, string? Review = null); // Review = full path of the plan file
public enum PlanOrigin { File, Transfer }
public enum PlanRowOutcome { Applied, Conflict }
public enum PlanApplyKind { Applied, Partial, NothingWritten, Failed }
public sealed record PlanApplyOutcome(PlanApplyKind Kind, int Applied, IReadOnlyList<string> Failed, string? Message);
public sealed record PlanFileLoad(PlanFile? File, ProjectBinding? Binding, string? Error) { static PlanFileLoad Failed(string error); }
public interface IPlanFileLoader { Task<PlanFileLoad> LoadAsync(string path, string? preferPath, CancellationToken ct); }
public interface IPlanReviewOpener
{
    Task OpenFileAsync(string path, string? preferPath, CancellationToken ct);
    Task<string?> OpenTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct); // null = opened
}
public sealed record PlanReviewRow(ScopedKey Id, PlanOperation Operation, PlanStatus Status, PlanReason? Reason, string? Message, bool Sensitive,
    string CurrentText, string? NewText, string? SecretName, string? Vault, SecretAction? Action, bool CanKeepPlain)
    // + Applied (init); Selectable, NeedsInput, IsStale, NeedsVault (computed)
public sealed record PlanReviewGroup(PlanStatus Status, string Title, IReadOnlyList<PlanReviewRow> Rows);
public static class PlanReviewRows { public static IReadOnlyList<PlanReviewGroup> Group(PlanCheck check, IReadOnlyDictionary<ScopedKey, PlanReviewRow>? applied = null); public static PlanReviewRow Row(PlanCheckRow row); }
public static class PlanReviewSelection
{
    public static HashSet<ScopedKey> Initial(PlanOrigin origin, PlanCheck check);
    public static HashSet<ScopedKey> After(PlanOrigin origin, PlanCheck? previous, PlanCheck current, IReadOnlySet<ScopedKey> selected);
}
public sealed class PlanReviewService(...)
{
    public Task OpenFileAsync(string path, string? preferPath, CancellationToken ct);
    public Task<PlanReviewState> OpenAsync(string path, string? preferPath, CancellationToken ct);
    public Task<string?> OpenTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);
    public Task<(PlanReviewState? State, string? Error)> PrepareTransferAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);
    public Task CheckAsync(PlanReviewState state, CancellationToken ct);
    public Task SetInputAsync(PlanReviewState state, ScopedKey id, PlanInput input, CancellationToken ct);
    public Task ClearInputAsync(PlanReviewState state, ScopedKey id, CancellationToken ct);
    public Task PlanAgainAsync(PlanReviewState state, ScopedKey id, CancellationToken ct);
    public Task SetVaultAsync(PlanReviewState state, Uri vault, CancellationToken ct);
    public Task<PlanApplyOutcome> ApplyAsync(PlanReviewState state, IReadOnlySet<ScopedKey> ids, ApplyOptions options, CancellationToken ct);
}
public sealed class PlanReviewState  // FromFile(id, title, fileName, binding, file); FromTransfer(id, title, binding, file); Failed(id, title, fileName, error)
public sealed class PlanReviews : IDisposable  // PlanReviews(TabsState); Find(string? id); Add(PlanReviewState); event Action<string>? Replaced
public static class TransferPlans { public static Task<PlanFile> CreateAsync(IPlanFileService plans, ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct); }
public sealed record CompareRow(string Key, CompareResult Result, CompareCell? Left, CompareCell? Right)
    // + SameSecret (init), SecretValues: SecretValueComparison? (init; never a value)
public sealed record ComparisonView(...) // + SecretValuesCompared (init)
public interface ICompareService
{
    Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CompareOptions options, CancellationToken ct);
}

```

### 7.4 State (`AzCfg.Ui.Application.State`, F1 — working implementation, scoped)
```csharp
public sealed class WorkspaceState
{
    public WorkspaceTree? Tree { get; }
    public EnvironmentsSnapshot? Environments { get; }          // null until loaded; Profile null → first run
    public string? SelectedProjectId { get; }
    public event Action? Changed;
    public void SetTree(WorkspaceTree? tree);
    public void SetEnvironments(EnvironmentsSnapshot? environments);
    public void SelectProject(string? projectId);
    public ProjectNode? FindProject(string projectId);
    public void UpdateBinding(string projectId, ProjectBinding binding);   // replaces the node in Tree
}
public enum ProjectMode { Browse, Compare, Sync }
public enum SyncView { Push, Pull, Draft }
public sealed class ProjectSession                               // one per open project tab
{
    public ProjectSession(string projectId);
    public string ProjectId { get; }
    public string? EnvironmentName { get; }                      // selected env
    public ProjectMode Mode { get; }                             // default Browse
    public SyncView SyncView { get; }                            // default Push
    public ConfigFilter Filter { get; }
    public string? SelectedKey { get; }
    public bool JsonView { get; }
    public ConfigurationView? View { get; }
    public CompareSide? CompareLeft { get; }
    public CompareSide? CompareRight { get; }
    public ComparisonView? Comparison { get; }
    public SyncSummary? Summary { get; }                         // cached StatusAsync of the active env (header, sidebar counters)
    public IReadOnlyDictionary<string, RemoteDraft> Drafts { get; } // by env name, OrdinalIgnoreCase
    public event Action? Changed;
    public void SetEnvironment(string name);                     // a different name clears View and Comparison
    public void SetMode(ProjectMode mode);
    public void SetSyncView(SyncView view);
    public void SetFilter(ConfigFilter filter);
    public void Select(string? key);
    public void SetJsonView(bool on);
    public void SetView(ConfigurationView? view);
    public void SetComparison(CompareSide left, CompareSide right, ComparisonView? view);
    public void SetSummary(SyncSummary? summary);
    public void SetDraft(string environment, RemoteDraft? draft, int pendingCount); // null removes
    public RemoteDraft? DraftFor(string environment);
    public int PendingCount(string environment);
    public int TotalPending { get; }
    public void Invalidate();                                    // View = Comparison = Summary = null; drafts kept
}
public sealed class ProjectSessions
{
    public ProjectSession GetOrCreate(string projectId);
    public bool TryGet(string projectId, out ProjectSession session);
    public void Close(string projectId);
    public void InvalidateAll();
    public event Action? Changed;
}
public sealed class ProtectedUnlockState                         // key: env name, OrdinalIgnoreCase
{
    public bool IsUnlocked(string environment);
    public void Unlock(string environment);
    public void Lock(string environment);
    public event Action? Changed;
}
public enum TabKind { Welcome, Project, Settings, Map }
public sealed record TabDescriptor(TabKind Kind, string? ProjectId = null);   // dedupe key
public sealed record WorkbenchTab(Guid Id, TabDescriptor Descriptor, string Title, bool IsDirty, bool IsLoaded);
public sealed class TabsState
{
    public const int MaxLoaded = 8;
    public IReadOnlyList<WorkbenchTab> Tabs { get; }
    public Guid? ActiveId { get; }
    public event Action? Changed;
    public Guid Open(TabDescriptor descriptor, string title);    // existing → activate (title updated)
    public bool RequestClose(Guid id);                           // false → dirty, needs confirmation
    public void ForceClose(Guid id);
    public void SetDirty(Guid id, bool dirty);
    public void Activate(Guid id);                               // loads it; > MaxLoaded → unload the oldest inactive non-dirty
}
public sealed class WorkbenchNavigator(TabsState tabs, ProjectSessions sessions, WorkspaceState workspace)
{
    /// Opens/activates the project tab and applies the optional env, mode and selected key to its session.
    public void OpenProject(string projectId, string? environment = null, ProjectMode? mode = null, string? key = null);
    public void OpenSettings();
    public void OpenWelcome();
}
```

#### 1.7.0 additions (ADR 0024)
```csharp
// ---- 1.7.0 additions (ADR 0024) ----
public enum TabKind { Welcome, Project, Settings, Map, PlanReview }   // PlanReview: the Review plan tab
public sealed record TabDescriptor(TabKind Kind, string? ProjectId = null, string? PlanId = null);  // PlanId: key of a PlanReview tab in PlanReviews
public sealed class WorkbenchNavigator { public void OpenPlanReview(string planId, string title); }  // tabs.Open(new TabDescriptor(PlanReview, PlanId: planId), title)

```

### 7.5 UI shared contracts (`AzCfg.Ui.Shared`, F1)
```csharp
public sealed record TabRegistration(TabKind Kind, Type Component);               // [Parameter, EditorRequired] WorkbenchTab Tab
public sealed record ProjectModeRegistration(ProjectMode Mode, Type Component);   // [Parameter, EditorRequired] ProjectSession Session
public sealed record SidebarSectionRegistration(string Id, string Title, Type Component, int Order);
public enum StatusBarAlignment { Left, Right }
public sealed record StatusBarItemRegistration(Type Component, StatusBarAlignment Alignment, int Order);
public static class UiRegistrationExtensions                                       // duplicate Kind/Mode/Id → InvalidOperationException at registration
{
    public static IServiceCollection AddTab(this IServiceCollection services, TabKind kind, Type component);
    public static IServiceCollection AddProjectMode(this IServiceCollection services, ProjectMode mode, Type component);
    public static IServiceCollection AddSidebarSection(this IServiceCollection services, string id, string title, Type component, int order);
    public static IServiceCollection AddStatusBarItem(this IServiceCollection services, Type component, StatusBarAlignment alignment, int order);
    public static IServiceCollection AddCommands<TContributor>(this IServiceCollection services) where TContributor : class, ICommandContributor; // scoped
}
public sealed record UiCommand(string Id, string Title, string Category, string? Shortcut, Func<Task> Execute, Func<bool>? IsEnabled = null);
public interface ICommandContributor { IEnumerable<UiCommand> Commands { get; } }
public interface ICommandRegistry                                                 // scoped; implemented by P1
{
    IReadOnlyList<UiCommand> All { get; }                                         // contributors + dynamic
    IDisposable Register(UiCommand command);
    Task<bool> ExecuteAsync(string id);                                           // false: unknown or disabled
    event Action? Changed;
}
public static class CommandIds { /* every id of §2.10 + workspace.openFolder, workspace.refresh, project.bind,
    project.settings, env.setup, env.manage, env.makeActive, project.unlock, project.lock, draft.discard,
    sync.pullSelected — const string each */ }
/// Make `environment` active for the project (FR-S6). Implemented by U4; default (F1) shows "not available yet".
public interface IActivationFlow { Task<bool> MakeActiveAsync(string projectId, ConfigEnvironment environment); }
/// Bind / re-bind wizard (FR-W5). Implemented by U1; default (F1) shows "not available yet".
public interface IBindingFlow { Task<bool> BindAsync(string projectId); }
```
