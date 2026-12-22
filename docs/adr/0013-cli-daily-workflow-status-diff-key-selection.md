# 0013. CLI daily workflow: `status`, `diff`, key selection, safe `use`

Status: accepted (CLI 0.4.0, MVP stage 8; ships to `master` **before** the UI). Analysis behind it:
the CLI roadmap analysis (git history).

## Context
- The everyday loop is «switch env → see what differs → change one or two keys → push/pull them». Today the CLI covers it
  only coarsely: no «where am I» view, no env ↔ env comparison, pull/push are all-or-nothing, changing one key needs an
  editor or a local edit + push.
- Core already has the building blocks (added for the UI in C1/C2 on `dev`): `EnvironmentComparer`, `PlanSelection`,
  `EditJsonPatch`, `PullSelectedAsync`, `ResolveConflictAsync`, `ReadRemoteConfigAsync`, `EditedJson.BaseJson`,
  `ApplyGuard`. They are not on `master` yet and the CLI does not use them.
- Some behaviour the CLI also needs was written in `AzCfg.Ui.Application`: local ↔ remote comparison by fingerprint,
  the first-pull overwrite check (G20), the sync summary (FR-S7), environment rules (G18). The CLI cannot reuse it there.
- Known CLI risks: first `use` silently overwrites existing local files; `use prod` writes production secrets locally
  without a warning; `edit` pushes without `BaseJson` (G14); a blocked pull does not say which keys block it.
- The owner does not want the CLI overloaded with commands.

## Decision
### Command budget
- Two new top-level commands: `status`, `diff`. Everything else is a flag or a behaviour of an existing command.
- Rejected as separate commands: `get`/`set`/`unset`, `resolve`, `doctor`, `validate` (see ADR 0012 amendment).
- Existing command names and default behaviour do not change.

### Core (additive, TDD)
- Port C1/C2 to `master` (same code and tests as on `dev`).
- `ISyncService.StatusAsync(binding, env, ct) → SyncSummary(string Environment, bool IsActive, int LocalChanges,
  int RemoteChanges, IReadOnlyList<string> Conflicts, IReadOnlyList<string> BlockedKeys, IReadOnlyList<SyncWarning> Warnings,
  int IgnoredCount)` — built from `DiffAsync`; keys only, never values. For a non-active env: remote-only counts are
  not computed (`IsActive = false`, counts 0).
- `IConfigComparisonService.CompareAsync(binding, CompareSide left, CompareSide right, ct) → ConfigComparison(Items,
  IgnoredCount)`; `CompareSide` = `Local` | `Environment(ConfigEnvironment)`. Local ↔ env: `DiffAsync` local vs remote,
  secrets equal by `ISecretFingerprinter`; env ↔ env: `ReadRemoteConfigAsync` ×2 + `EnvironmentComparer` (secrets by
  name). Local ↔ Local → `ArgumentException`. Items carry `ComparisonKind`, values only for plain keys; secrets never.
- `MissingKeysReport` (static, pure): N effective configurations → keys present in some environments and missing in
  others (`Key`, `PresentIn`, `MissingIn`).
- `ISyncService.UnmanagedLocalKeysAsync(binding, ct)` (G20): local keys when `ActiveEnvironment` is null, else empty.
- `EnvironmentRules` (`IsActive`, `SelectDefault`, `KindOf`) in `Core/Environments`.
- `KeySelector` (static): matches keys against repeatable `--key` patterns with the `IgnoreRules` pattern syntax
  (`*`, optional `global:`).

### CLI
- `azcfg status [--env <ENV>]` — project, service, targets, active env, ⇡ local / ⇣ remote / ! conflicts, blocked keys,
  warnings, ignored count. `--json` = `SyncSummary` + binding info. Exit code 0.
- `azcfg diff [<left>] [<right>] [--missing] [--all]`:
  no args → local ↔ active; `<env>` → local ↔ env; `<a> <b>` → env ↔ env (sides may be `local`).
  Differences only by default (`--same` shows equal keys). `--missing --all` → `MissingKeysReport` over every configured
  environment, exit code 1 when anything is missing (usable in CI). `--json` = the record as-is.
- `--key <pattern>` (repeatable) on `pull`, `plan`, `push`: `pull` → `PullSelectedAsync` (active env only, as in AD-8);
  `plan`/`push` → `PlanSelection.Select`.
- Conflict resolution per key: `pull --key K --force` = keep remote; `push --key K --force` = keep local
  (planned in memory with `PushSource.LocalFiles(KeepLocal: keys)`; the snapshot changes only when the plan is applied,
  so a declined or failed push keeps the conflict). `--force` without `--key` keeps its current meaning. `pull --key`
  leaves keys added locally and never pushed (nothing to pull; `--force` does not delete them).
- `edit --set K=V`, `--unset K`, `--secret K=<secret-name>` (repeatable; `--global` puts them under `@global`) — patch the
  export with `EditJsonPatch`, no editor; then the usual plan → confirm → apply. Secret *values* are not accepted on the
  command line (shell history); a new secret value still goes through the editor or the UI.
- `edit` (both modes) always sends `EditedJson(json, BaseJson: export)`.
- `use <env>`: blocked → list blocked keys + hint (`push`, `pull --key … --force`, `--force`); first activation with
  unmanaged local keys → confirmation; protected env → confirmation «secrets of <env> will be written to local files».
  `--yes` skips the first, `--confirm <ENV>` the second. Active env unreadable (Azure error, lost access) → warning +
  confirmation; `--json` → refusal `unverified`; `--force` skips the check.

## Consequences
- CLI 0.4.0 ships from `master` before the UI; `master` is merged back into `dev`, after which `AzCfg.Ui.Application`
  delegates to the new Core services (UI task M1 in `docs/ui-mvp-plan.md`) instead of keeping its own copies.
- ADR 0012 moves to later releases (0.5.0 health, 0.6.0 project configuration) and is reduced (see its amendment).
- No new packages, no new ports.

## Amendment (CLI 0.5.0): `status --check` — configuration health
Replaces the rejected `doctor`/`validate` commands (MVP stage 9). No new top-level command.

### Core
- `IHealthService.CheckAsync(string repoPath, CancellationToken ct) → HealthReport` (`Core/Health`, DI in `AddAzCfg()`).
  Needs a profile (none → `InvalidOperationException`, like the other use cases). Never prompts, never throws for a failed
  check: every failure becomes a finding. Keys and names only, never values (plain or secret).
- Model (sealed records / enums in `Core/Health`):
  - `HealthReport(AzureAccountCheck Account, IReadOnlyList<EnvironmentCheck> Environments, IReadOnlyList<HealthFinding>
    Findings)` with computed `bool HasErrors` (any finding with `Severity == Error`).
  - `AzureAccountCheck(bool SignedIn, string? Account, string? Error)`.
  - `EnvironmentCheck(string Name, bool Reachable, string? Error)` — one per configured environment, profile order.
  - `HealthFinding(HealthCheckKind Kind, HealthSeverity Severity, string Message, string? Environment = null,
    string? Key = null, string? Fix = null)`; `Fix` is a ready-to-run `azcfg …` command when one exists.
  - `HealthSeverity { Warning, Error }`; `HealthCheckKind { AzureSignIn, EnvironmentAccess, SecretsTargetNotIgnored,
    ValuesTargetNotIgnored, DeadSecretReference, SecretNotVerified, KeyMissingInEnvironments, BindingMismatch }`.
- Checks:
  | Check | How | Severity |
  |---|---|---|
  | Azure sign-in | new port `IAzureAccountProbe.CheckAsync(ct) → AzureAccountCheck` (Infrastructure: `DefaultAzureCredential` token for the management scope; claims read for the account name, the token is never stored or logged) | Error |
  | Environment access | first item of `IConfigStore.ReadAsync(env, binding.Service)` (no binding: `ListServicePrefixesAsync(env)`) — same probe as the UI `AzureStatusService`. Skipped (unreachable, no finding per env) when sign-in failed | Error |
  | Secrets target safe | `ILocalTarget.InspectAsync(binding.SecretsTarget).IsSafeForSecrets == false` | Error |
  | Values target ignored | values target (≠ secrets target) not safe → warn, fix: `azcfg config set gitignoreLocalFiles true` | Warning |
  | Dead KV references | for each reachable env, each `ConfigValue.KeyVaultRef` of `ReadRemoteConfigAsync`: `ISecretStore.ExistsAsync(secretUri)` = false → Error; the call throws (e.g. no permission) → `SecretNotVerified` Warning. Distinct URIs are checked once | Error / Warning |
  | Missing keys | `MissingKeysReport.Compute` over the reachable environments (≥ 2), one finding per key, `Environment` = comma-separated `MissingIn` | Warning |
  | Binding mismatch (after editable project settings, ADR 0014) | service has no keys in any reachable env; a target's project path no longer exists; `VaultByEnvironment` names an env the profile does not have. `Fix` = `azcfg config set project.…` | Warning / Error |
  Without a binding only sign-in and environment access run.
- New port method: `ISecretStore.ExistsAsync(Uri secretUri, CancellationToken ct) → bool` — reads secret **properties**
  only (Infrastructure: `SecretClient` properties of the referenced version / latest; 404 → `false`), never the value.
  A disabled secret counts as missing (versioned URI: that version disabled; versionless: the newest version disabled).
  The port changes of 0.5.0 are `ISecretStore.ExistsAsync` and `IUserStateStore.DeleteSnapshotsAsync(repoPath, ct)`
  (drops a repo's snapshots; used by ADR 0014 editable settings); the UI on `dev` adds both to its fakes when merging
  `master` (M2).

### CLI
- `azcfg status --check [--project <PATH>]`: sign-in line, one line per environment (✓ / ✗ + error), findings grouped by
  severity with the fix command. `--json` = `HealthReport` as-is. Exit code 1 when `HasErrors`, else 0 (warnings do not
  fail). `--check` ignores `--env`.

## Amendment 2 (2026-12-22, 1.4.2): the first pull never deletes silently (owner decision 27)
Moves G20 (first activation) from `use` and the UI into Core, so every client and `pull` have it.
- `PullAsync` and `PullSelectedAsync` without a usable snapshot (first activation, after `config set project.service`, a missing
  snapshot file) compute the local keys the pull would **remove or change**. Any → blocked before the first write with
  `PullBlockReason.UnmanagedLocalKeys`; `PullResult.LocalChanges` names them (sorted, never values).
- Not listed: keys whose local value already equals the pulled one (secrets by fingerprint), ignored keys, unmanaged keys of a tracked
  `appsettings*.json` (never touched), and for `PullSelectedAsync` keys that are not selected.
- `PullOptions.ConfirmUnmanaged` or `Force` continues. CLI: `pull --yes` / `--force`; interactive `pull` and `use` list the keys and ask
  (default no), then pull again with the confirmation. The UI activation dialog uses the same result.
- `ISyncService.UnmanagedLocalKeysAsync` is removed. `use --json` keeps its `UseRefusal` with reason `unmanaged`.
- **Behaviour change:** `pull --json` on such a project returns the blocked `PullResult` with exit 1 instead of overwriting.

## Amendment 3 (2026-12-22, 1.4.2): one binding resolver (owner decision 19)
- Only `BindingLookup` (Core) calls `IUserStateStore.LoadBindingAsync`. It gets two more entry points: `FindForPathAsync` (what a user
  passes as `--project`: a folder or a `.csproj`; own binding, else the projects of the folder) and `ReloadAsync` (the current stored
  state of a binding already resolved, by its `RepoPath`).
- After resolving, everything keyed by the project (saving the binding, snapshots, manifest) uses `binding.RepoPath`, never the path passed.
- `config get|set|list`, `ignore *` and `status --check` resolve like `pull`. A source-rules test forbids other callers.
