# AzCfg — development plan (0.8.0 → finalization)

The only active plan. Decided with the owner on 2026-12-01 (replaces the 0.7.x finalization plan; 0.7.2 is published).
Goal: make AzCfg comfortable for a workspace with several services (web apps **and** Function Apps), then finalize.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Owner's remarks covered | Status |
| --- | --- | --- | --- | --- |
| S0 | — | Smoke of 0.7.2, remote branch clean-up | — | **user**, not started |
| S1 | 0.8.0 | Workspace explorer and key grid (UI) | 1, 5, file highlighting | done (PR #73–#76) |
| S2 | 0.9.0 | Local files: App Configuration values in `appsettings*.json`, layers, conventions | 2, 4 | done (PR #78–#82, #83) |
| S3 | 0.10.0 | App Service / Function App settings as remotes + migration (Core, CLI) | 3 | done (PR #84–#87, #88) |
| S4 | 1.0.0 | Remotes and migration in the UI, finalization | 3 (UI), finalization | done (release PR, see git) |
| S5 | 1.1.0 | Secrets on push: new user-secrets keys → Key Vault, references to existing secrets, deleting global keys | 6, 7, 8 | not started |

**Next action:** S5. (The 1.0.x smoke stays with the owner; when S5 is done and smoked, delete this file and its pointer
in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

Decided and **not** in this plan: filtering the JSON view (dropped by the owner — the JSON view always shows the whole
document); multi-root workspaces; user-configurable convention profiles (ADR 0012 "Never"); scanning `launchSettings.json`
or code to classify settings. Manifest v2 / key layout / team environments stay in `docs/backlog.md`.

## How to run a session (every session)
One session = one orchestrator run = one release. Use `/issue-orchestrator` with the session section below as the issue.
1. **Start:** `git fetch`; read this file, the docs listed under *Read first*, `docs/ui-components.md` before UI code.
2. **Step 0 — contract (orchestrator, one PR):** the ADR (or amendment) and the shared Core types the agents build on
   (records, enums, port signatures, `ProjectSession`/state members the UI agents share), TDD, merged into `master` first.
3. **Agents (2–3, parallel worktrees):** one per agent row, each `feature/<session><letter>-<slug>` from
   `origin/master` → tests → code → PR into `master`. Agents touch only their listed area; a needed change in another
   agent's area goes back to the orchestrator.
4. **Integration (orchestrator):** merge the PRs, `dotnet build AzCfg.slnx` + `dotnet test AzCfg.slnx`, the session's
   scenario test (`/cli-scenario-test`), and `azcfg ui --demo` in the browser pane for UI changes (screens from *Done when*).
5. **Release PR:** `<Version>` + `<PackageReleaseNotes>` in `src/AzCfg.Cli/AzCfg.Cli.csproj`, `CHANGELOG.md`, README
   (user-visible usage), `docs/architecture.md` / `docs/ui-mvp-plan.md` sections the session changed. Merging publishes.
6. **Hand-off:** in this file set the session to *done (PR #…)*, move **Next action** to the next session, delete the
   finished session's section (history is in git), note anything deferred under the next session's *Carried over*.
   The owner smokes the published package (same checklist shape as S0) before the next session starts.

---

## S0. Smoke of 0.7.2 and clean-up (owner)
1. `dotnet tool update -g AzCfg` → `azcfg` 0.7.2; `azcfg ui --demo`: every screen opens, Monaco works, no CDN requests,
   console clean.
2. Real Azure, bound repo: `az login` → `azcfg ui` → open folder → project → make dev active → local edit → Sync › push →
   draft with a new secret → choose vault → apply → protected env unlock + typed confirmation → Compare dev ↔ stage →
   `az logout` → AuthRequired → Retry.
3. Problems → a patch task (0.8.x / fixed in S1), not fixes during the smoke.
4. With the owner's OK: delete the merged remote `feature/*` branches.

---

## S5. Secrets on push (1.1.0)

Owner's remarks (2026-12-03):
6. A new key that exists only in user-secrets (e.g. `GoogleDrive:ServiceAccountJsonContent`) is planned as a plain
   **Add** to App Configuration. Cause: `SyncService.ToState` merges `Values` and `Secrets` into `StateValue.Plain`, and
   `ThreeWayDiff.Normalize` makes a local key a secret only when base/remote already know it as a KV reference
   (`docs/architecture.md`: "new secrets only via `@kv` in edit JSON"). A secret value would land in App Configuration
   as plain text.
7. Creating an App Configuration key that references an **existing** secret does not work: `{ "@kv": "name" }` without
   `"value"` for a key unknown to the environment parses to `Secret(null, "")`, plans `CreateSecret` and is then
   **silently dropped** in `PlanPushAsync` (`value is null → continue`). Same for a name known from another key.
8. Deleting an unused key: service keys are covered (`push --delete`, edit JSON, UI Browse › Delete, App Service /
   Function App remotes via `RemoteCapabilities.Delete`). **Global keys cannot be deleted**: `ThreeWayDiff.ToChange`
   returns no change for a `LocalDeleted` item whose base scope is `Global`, without a warning (also in edit JSON).
   Out of scope: detecting "unused" keys (code scanning is "Never").

### Read first
ADR 0007, 0008, 0011, 0014 amendment 2; `docs/architecture.md` (sync, edit JSON); `ThreeWayDiff`, `SyncService.PlanPushAsync`,
`JsonProjection.FromEditJson`, `ISecretStore`.

### Step 0 — contract (orchestrator)
ADR 0018 "Secrets on push" (amends 0007/0011):
- **D1 (remark 6):** when `SecretsTarget != ValuesTarget`, a local key read only from the secrets target and unknown to
  base/remote is a **new secret**: `CreateSecret` named by `KeyMapper.ToKeyVaultSecretName`, vault = bound vault, else
  the most frequent one, else `RequiresVaultChoice`. A key known as plain remotely stays plain (no silent type change;
  `SyncWarning` `SecretKeyStoredPlain` suggests moving it). One shared target (`local.settings.json`) — unchanged, plain.
- **D2 (remark 7):** `{ "@kv": "<name>" }` without `"value"` for a key without a known secret = **reference to an existing
  secret**: resolved in the env's vault (bound / most frequent; `"@kv"` may also be a full secret URI), existence checked
  through `ISecretStore` (new `TryGetUriAsync(vault, name, ct)`, never reads the value), planned as `Add`/`Update` with
  `KeyVaultRef` and no `CreateSecret`. Not found / no vault → plan error naming the key, never a silent skip.
  App Service remotes write it as `@Microsoft.KeyVault(SecretUri=…)` (existing capability).
- **D3 (remark 8):** deleting a global key is planned only when explicit: removed from `@global` in edit JSON, or
  `push --delete` with a `global:` key selected (`--key global:<Key>`); it counts as a global change (global
  confirmation). Otherwise the current behaviour stays, but adds `SyncWarning(DeleteSkipped)` instead of nothing.
  Deleting a KV reference never deletes the secret.
- Shared Core types: `ChangeKind` unchanged; new `SyncWarningKind` values; `ISecretStore.TryGetUriAsync` + fakes.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S5a | Core + Infrastructure | D1 in `PlanPushAsync`/`ThreeWayDiff` (local items carry their source target), D2 in `FromEditJson` + `PlanPushAsync`, `KeyVaultSecretStore.TryGetUriAsync`, D3 in `ThreeWayDiff.ToChange`; TDD per decision |
| S5b | CLI | `plan`/`push` output: kind `Add secret` / `Add reference`, the new warnings, `--json` as-is; README (edit JSON: referencing an existing secret, deleting global keys); scenario test: user-secrets new key → KV + reference, `@kv` existing → reference, `@global` delete with confirmation |
| S5c | UI | Sync › Push changes list: KV badge for `CreateSecret` and reference adds (the screenshot case shows Kind `Add` + "Key Vault"); Browse › Add key: "Key Vault reference" option (secret name input → existing secret); Browse › Delete on a global key with the global confirmation |

### Done when
- The screenshot case: a new key in user-secrets plans as a new Key Vault secret + reference, the value never reaches
  App Configuration, plans, logs or `--json`.
- `{ "@kv": "existing" }` adds a reference in App Configuration and in an App Service remote; a missing secret fails the plan with the key named.
- A global key can be deleted explicitly with the global confirmation; an implicit one gives `DeleteSkipped`.
- `dotnet build` + `dotnet test`, scenario test, `azcfg ui --demo` screens for S5c; release PR 1.1.0 (`CHANGELOG.md`, csproj).

### Release note 1.1.1 — pick an existing secret by name (planned, not started)
Patch after 1.1.0. S5c ships a plain text field for the name of an existing secret; 1.1.1 adds search and selection by name
in the same "Key Vault reference" option of Browse › Add key. Names only: no secret value is ever listed, read or shown.
- **Reuses today's code:** the vault is the one S5 already resolves (bound vault, else the environment's most frequent);
  `ISecretStore.ExistsAsync` still validates the chosen name, so a name that disappears between listing and plan fails the
  plan with the key named, as in 1.1.0.
- **New:** a port method `ISecretStore.ListNamesAsync(vaultUri, ct)` (Key Vault `GetPropertiesOfSecretsAsync`, names and
  enabled flag only, all pages; a missing or forbidden vault throws, as `ExistsAsync` does). Cached per vault for the UI session.
- **UI:** a combo box that filters the cached names by substring as you type; the typed text stays valid for a name not in
  the list (fallback to the 1.1.0 behaviour), and an unknown name is still checked with `ExistsAsync` before the plan.
- **Out of scope:** creating secrets from the picker, showing secret versions or values, browsing other vaults.
- Done when: Browse › Add key filters names of the bound vault and selects one; a name without permission shows the
  error without a crash; `azcfg ui --demo` screen for the picker; release PR 1.1.1 (`CHANGELOG.md`, csproj).
