# 0017. Values in tracked `appsettings*.json`, configuration layers, target conventions

Status: accepted (owner, 2026-12-02; session S2, release 0.9.0; `docs/development-plan.md` §S2). Amends ADR 0006 (target kinds), ADR 0007
(pull writes), ADR 0012 (health kinds). Supersedes the backlog line "never write tracked `appsettings*.json`". The rule
"secrets are never written to git-tracked files" (CLAUDE.md, ADR 0006) stays absolute.

## Context
- Owner remark (2): App Configuration **values** (not secrets) should be syncable into the project's own
  `appsettings.json` / `appsettings.{Name}.json`, not only into the git-ignored `appsettings.local.json`.
- Owner remark (4): a developer cannot see which config file a runtime value comes from, nor where a setting *should*
  live for a web app vs a Function App.
- Today every local target is fully overwritten on pull (`JsonFileTarget.WriteAsync`), and the 3-way diff treats every
  key of the file as managed. For a tracked `appsettings.json` that would drop comments and push framework defaults
  (`Logging`, `AllowedHosts`) to Azure — both unacceptable.
- Absorbs backlog MV4 (custom git-ignored JSON file name), MV5 (`LocalTargetNotLoaded`) and the "effective
  configuration" candidate.

## Decision

### D1. Target `AppSettings` and `FileName`
- `LocalTargetKind.AppSettings` — a git-tracked (or trackable) `appsettings.json` / `appsettings.{Name}.json` next to
  the `.csproj`, `LocalFileFormat.NestedJson` only. **Values only.**
- `LocalTargetBinding(Kind, ProjectPath, Format, string? FileName = null)` — bare file name, no directory part.
  Validation (in the record, like the existing `LocalSettings` rule):
  - `AppSettings`: `null` (= `appsettings.json`) or a name matching `appsettings.json` / `appsettings.<Name>.json`
    (case-insensitive), except `appsettings.local.json` (that is `AppSettingsLocal`).
  - `AppSettingsLocal`: `null` (= `appsettings.local.json`, existing case-insensitive match kept) or any `*.json` name —
    MV4's custom git-ignored file. Secret safety is still decided by `InspectAsync` (git-ignored and untracked).
  - `UserSecrets`, `LocalSettings`: must be `null`.
  - `LocalTargetBinding.ResolvedFileName` → the name used when `FileName` is `null`.
- `AppSettings` is never safe for secrets: its target reports `IsSafeForSecrets = false` even when the file is
  git-ignored; `BindAsync`, `config set project.secrets` and the manifest reject it as a secrets target, so a binding with
  secrets in an `AppSettings` file is unrepresentable.
- Persistence: `projects.json` gains optional `fileName`; `azcfg.json` `ManifestTarget(Target, Project, string? File = null)`
  → JSON field `"file"`, schema stays `1` (additive). Target names: `appsettings` is added next to `user-secrets`,
  `appsettings-local`, `local-settings`.
- CLI: `config set project.values appsettings:<project>[#<file>]` and `appsettings-local:<project>#<file>`
  (`#` because `:` already separates the project path). `config get` shows the same form.

### D2. No secrets in a tracked file
- Pull: Key Vault references always go to the secrets target (unchanged); an `AppSettings` values target never receives
  a secret value. The existing guard (pull throws before writing when the secrets target is not safe) stays.
- A key the remote or the snapshot knows as a Key Vault reference that also has a value in an `AppSettings` file:
  the file's value is ignored (never pushed, never treated as the secret), warning `SecretKeyInTrackedFile`.
- A plain remote value under a secret-like key written to an `AppSettings` file → warning `SecretLikeKeyInTrackedFile`
  (same rule as the health check). The secret-like rule moves from `HealthService` (private) to
  `Core/Security/SecretLikeKey.IsSecretLike(string key)`; health and sync share it.
- No new `ApplyBlocker` for "KV ref with no secrets target": every binding has a secrets target and it can never be an
  `AppSettings` file (D1), so the state cannot occur. (The plan's wording is satisfied by construction.)

### D3. Managed keys only
- Applies to the `AppSettings` kind; all other kinds keep full-overwrite semantics.
- **Managed** key of an `AppSettings` file = a key present in the remote (merged service + global) of the environment or
  in the active environment's snapshot. Every other key of the file (`Logging:*`, `AllowedHosts`, …) is **unmanaged**.
- Pull writes/updates managed keys and removes managed keys that disappeared remotely; unmanaged keys are untouched and
  never block a pull (excluded from the local-changes check).
- Push / plan / diff from an `AppSettings` file: unmanaged keys are not in `SyncPlan.Changes` nor `ConfigDiff.Items`;
  they are listed in `SyncPlan.LocalOnly` / `ConfigDiff.LocalOnly` (keys, ordinal) and the CLI prints them as
  "local only, not pushed". They enter a plan only when selected: `--key` (ADR 0013 `KeySelector`) or the UI checkbox
  (`PlanSelection`), then as `LocalAdded`.

### D4. In-place patch
- New port `Core/Abstractions/IPatchableLocalTarget : ILocalTarget`:
  ```csharp
  Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct);
  Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct);
  ```
  `LocalPatch(IReadOnlyList<LocalValue> Set, IReadOnlyList<string> Remove)`; `PatchCheck(bool CanPatch, string? Reason)`
  (reason has no values). Core uses it for `AppSettings`; `WriteAsync` of that target throws `NotSupportedException`.
- The patcher keeps formatting, comments, key order, trailing commas and `//@global` markers; new keys are appended
  at the end of their parent object; a new global key gets a `//@global` marker. A missing file is created.
- A file the patcher cannot round-trip → pull is blocked **before any write** (values or secrets):
  `PullResult.BlockReason = PullBlockReason.TargetNotPatchable`, the reason in `PullResult.BlockDetail`; the file is never
  rewritten. `PullBlockReason { LocalChanges, TargetNotPatchable, EnvironmentNotConfirmed }`; `Blocked` stays.

### D5. Visible git impact
- A pull/`use` that changes an `AppSettings` file adds `SyncWarningKind.TrackedFileChanged` (`Key` = the file name,
  message "commit or revert <file>"). New `SyncWarningKind`s: `TrackedFileChanged`, `SecretKeyInTrackedFile`,
  `SecretLikeKeyInTrackedFile`.
- A pull/`use` of a **protected** environment into an `AppSettings` target needs the typed environment name, like a
  protected apply: `PullOptions(bool Force, string? ConfirmedEnvironment)` + overload
  `PullAsync(binding, env, PullOptions, progress, ct)`; the old overload equals `PullOptions(force, null)`. Without the
  name → `Blocked`, `PullBlockReason.EnvironmentNotConfirmed`, nothing written.

### D6. Configuration layers (read-only)
- `IConfigLayersService.GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct) → ConfigLayers`.
  `runtimeEnvironment` comes from the caller (UI picker, default `Development`); azcfg never reads it from
  `launchSettings.json`.
- Runtime layers in .NET order, only files that exist: `appsettings.json` → `appsettings.{Runtime}.json` → user-secrets
  (only when runtime = `Development`) → bound targets not already listed (`appsettings.local.json`/custom file,
  `local.settings.json`). Read through the existing `ILocalTarget`s (an `AppSettings` binding with `FileName` reads any
  `appsettings.*.json`) — no new file port.
- **Azure is a reference row, not a runtime layer:** the active environment's last-pull snapshot (no network), shown per
  key with its relation to the winner (`Same`, `Differs`, `MissingLocally`, `MissingInAzure`). The app does not read
  App Configuration at runtime unless it is wired to; making Azure "always win" would be wrong for apps that read only
  local files.
- Types: `ConfigLayerKind { AppSettings, AppSettingsEnvironment, UserSecrets, LocalTarget }`,
  `ConfigLayer(ConfigLayerKind Kind, string FileName, bool IsBound)`,
  `KeyLayerValue(int LayerIndex, StateValue Value)`, `KeyLayers(string Key, IReadOnlyList<KeyLayerValue> Values,
  int? WinnerLayerIndex, StateValue? Azure, AzureRelation Relation)`,
  `ConfigLayers(string RuntimeEnvironment, IReadOnlyList<ConfigLayer> Layers, IReadOnlyList<KeyLayers> Keys)`.
  Values from user-secrets, the secrets target, or of keys known as Key Vault references are `StateValue.Secret`
  (fingerprint only); never a secret value.

### D7. Conventions (hard-coded)
- `ProjectKind { Library, Web, Worker, Functions }`; `ProjectInfo.Kind` (set by `CsprojDetector`): Functions =
  `AzureFunctionsVersion` or a `Microsoft.Azure.Functions.Worker.Sdk` / `Microsoft.NET.Sdk.Functions` package
  (isolated and in-process); Web = `Microsoft.NET.Sdk.Web`; other applications = Worker; else Library.
  `ProjectInfo.IsAzureFunctions` stays (= `Kind == Functions`).
- `TargetConventions.Recommend(ProjectInfo) → TargetRecommendation(LocalTargetBinding Values, LocalTargetBinding Secrets,
  string Reason)` (pure Core): Functions → values + secrets `local.settings.json`; Web/Worker → values
  `appsettings.local.json`, secrets user-secrets. The bind wizard preselects it with the one-line reason.
- Health (`status --check`): `HealthSeverity.Info` added; `TargetNotConventional` (Info) — binding differs from the
  recommendation; `LocalTargetNotLoaded` (Warning) — `appsettings.local.json`/custom file not referenced in the project's
  `*.cs`, user-secrets bound without `UserSecretsId`, `local.settings.json` bound in a non-Functions project. New port
  `IProjectSourceProbe.ReferencesFileAsync(ProjectInfo, string fileName, CancellationToken)` (text search of `*.cs`,
  skipping `bin`/`obj`). File names only in findings.

### Agent ownership (S2)
S2a: Core sync D2–D5 + CLI binding syntax; S2d: Infrastructure patcher + `AppSettings` target + `FileName`; S2b: layers
D6, conventions + health D7, `CsprojDetector`, `IProjectSourceProbe` implementation, `status`; S2c: UI. Details in
`docs/handoff-s2.md`.

## Owner decisions (2026-12-02, defaults confirmed)
- `AppSettings` with `FileName = appsettings.{Name}.json` in 0.9.0 — **yes** (D1), only `appsettings.json` otherwise.
- Unmanaged keys pushed only when selected — **yes** (D3).
- JSONC that cannot round-trip — **blocker** (D4), never a rewrite.
- Protected `use`/pull into a tracked file needs the typed name — **yes** (D5).
- Web/worker default values target — **`appsettings.local.json`** (D7).
- Azure in the layers view — **reference row**, not the last runtime layer (D6; differs from the plan's list).

## Consequences
- A web project can keep its App Configuration values in the committed `appsettings.json` with comments and defaults
  intact; secrets still only in user-secrets / git-ignored files / Key Vault.
- A manifest with `"file"` or target `appsettings` needs azcfg ≥ 0.9.0 (older versions report `ManifestInvalid`, since
  unknown fields are schema errors).
- `ISyncService` gains a `PullOptions` overload; `PullResult` gains `BlockReason`/`BlockDetail`; `SyncPlan`/`ConfigDiff`
  gain `LocalOnly`. All additive; existing `--json` fields unchanged.
