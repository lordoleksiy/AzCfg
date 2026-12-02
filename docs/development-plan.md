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
| S3 | 0.10.0 | App Service / Function App settings as remotes + migration (Core, CLI) | 3 | **next** |
| S4 | 1.0.0 | Remotes and migration in the UI, finalization | 3 (UI), finalization | waits for S3 |

**Next action:** the owner smokes the published 0.9.0 (S0-style checklist), then start S3.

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

## S3. App Service / Function App settings as remotes, migration — 0.10.0 (Core, Infrastructure, CLI)
Remark (3): find configuration that lives in the App Settings of App Services / Function Apps and propose moving it into
App Configuration — the step that makes several services (multi-app workspaces) manageable from one store.
Replaces backlog stage 11 (RP0–RP6).

**Read first:** ADR 0014 (providers), 0004 (key naming), 0005, 0008, 0012; backlog stage 11 in git history
(`git show bf73a38:docs/backlog.md`) for the RP1–RP5 details reused below.
**Carried over from S2:** S1 UI carry-overs still open — the Compare **Matrix** table has no resize/column chooser, the
inspector has no drag handle (`Components/Common/InspectorPane`), the "shared" badge in the selected project's panel is not
a link; the user-secrets layer in the inspector's Layers section is labelled `secrets.json`; open owner questions —
should `TargetNotConventional` (Info) fire for web/worker projects bound to user-secrets for both values and secrets, and
should pull remove a stale plain value from a tracked `appsettings*.json` when the key became a Key Vault reference
(today it is kept with `SecretKeyInTrackedFile`); Functions detection via `Directory.Build.props` reads every props file
up the tree (no stop at the repository root).

**Step 0 (orchestrator): ADR 0014 amendment** (= RP0) + migration rules:
1. Providers as in RP1/RP3: `IRemoteConfigProvider`, capabilities, `AppConfigurationProvider` (today's behaviour moved
   unchanged), `AppServiceSettingsProvider` (`A__B` ↔ `A:B`, `@Microsoft.KeyVault(...)` ↔ KV reference, platform keys
   `WEBSITE_*`, `FUNCTIONS_*`, `AzureWebJobs*`, `APPLICATIONINSIGHTS_*`, `APPINSIGHTS_*`, `SCM_*` ignored).
2. **Migration proposal** (Core `MigrationPlanner`, pure): input = the app settings of every app bound in the workspace for
   one environment + the App Configuration entries; per key: `MoveToService`, `GlobalCandidate`, `Keep`,
   `AlreadyThere` (same) / `Drift` (different → `RemoteDrift`).
3. **Same names across projects — be careful.** Many projects share the same setting names (and often identical
   `launchSettings.json` profiles), so a name alone proves nothing: `GlobalCandidate` only when the key **and** the value
   (secrets: the same KV reference) match in ≥ 2 apps; same name with different values → per-service. Nothing is
   classified from `launchSettings.json`, project names or code (ADR 0012 "Never"); global is applied only explicitly
   (like push `@global`).
4. **What stays in App Settings** is not guessed: the platform list above + the user's `Keep` patterns per remote
   (`ProjectBinding.Remotes[].Keep`, `config set project.remote.<name>.keep <pattern>`). The proposal always shows the hint
   "Functions trigger connections and the App Configuration endpoint must stay in App Settings — mark them Keep".
5. **Two-step migration, never automatic deletes:** step 1 copies into App Configuration (a promote); step 2 removes the
   migrated keys from App Settings only on an explicit `--delete` after the app reads App Configuration (warning
   `RestartsApp`; protected env → typed confirmation).
6. CLI stays small (no new top-level command): `--remote <name>` on `pull|use|status|diff|plan|push|edit`;
   `diff dev@app dev` shows the proposal classification; `promote dev@app dev [--key] [--global]` applies step 1;
   `promote … --delete` step 2; `status --check` adds `MigrationCandidate` (Info, count per app) and `RemoteDrift`.

| Agent | Area | Delivers | Accepted when |
| --- | --- | --- | --- |
| S3a | Core (`Remotes/`, `Migration/`, `SyncService`) | RP1 providers + `SyncService` over providers, RP3 `AppServiceSettingsProvider`, `MigrationPlanner` (rules 2–5), health kinds. | **All existing tests pass unchanged**; capability rules on a fake provider; planner tests: shared name/different value → per-service, identical in 2 apps → global candidate, platform/Keep never proposed, KV refs moved as refs. |
| S3b | Infrastructure (`Azure/`) | RP2 `IAppSettingsStore` over ARM (Web App + Function App, slots, ETag, 412 → `Failed`, `AzureErrors`), app discovery for binding candidates (Resource Graph: sites in the subscription, kind web/functionapp), in-memory fake for tests and `--demo`. DI in `AddAzCfg()`. | Store tests on the fake transport; README RBAC section lists the roles needed (Website Contributor or narrower). |
| S3c | CLI (`Commands/`, binding) | RP4 `ProjectBinding.Remotes`, `config set project.remote.<name>.<env> <resource-id>[@slot]`, `.keep`, `--remote`; RP5 `env@remote` sides, `promote --key/--global/--delete`, `status --check` kinds; `--json` everywhere. | Scenario test (`/cli-scenario-test`): two Function Apps sharing a setting name with different values + one identical setting → `status --check` shows candidates → `diff dev@app dev` classification → `promote` → `promote --delete` with `RestartsApp`; canary secret never in `--json`. |

**Done when:** on the in-memory world a two-app migration runs end to end in the CLI with no secret value in any output;
without `--remote` every command behaves exactly as 0.9.0. README: App Service / Functions scenario and migration.

---

## S4. Remotes and migration in the UI, finalization — 1.0.0
**Read first:** ADR 0014 (amended), 0017, `docs/ui-mvp-plan.md` §2.4–§2.7.
**Carried over:** (anything deferred by S1–S3).

**Step 0 (orchestrator):** UI contracts in `AzCfg.Ui.Application`: remote selection in `ProjectSession`
(`SelectedRemote`), compare sides `env@remote`, `MigrationView` (rows from `MigrationPlanner`, selection, apply via the
promote use case). Owner confirms the version (1.0.0 or 0.11.0) at the start.

| Agent | Area | Delivers | Accepted when |
| --- | --- | --- | --- |
| S4a | Project header, Browse, Compare, bind | Remote picker in the project header (App Configuration · App settings of ‹app›); Browse/Compare on any remote; Compare sides `env@remote`; bind wizard "Add App Service / Function App…" with discovered apps; RESOURCES sidebar lists bound apps. | bUnit tests; demo world has two Function Apps and a web app. |
| S4b | Migration view + Problems | Sync › **Migrate** sub-view: groups Move to ‹service› · Global candidates · Keep · Already in App Configuration · Drift; checkboxes; "Mark Keep" writes the pattern; apply = step 1; then a separate "Remove migrated from App Settings" (step 2, restart warning, protected → typed name). Problems: `MigrationCandidate` → "Review migration", `RemoteDrift` → Compare. | bUnit tests for grouping, selection, two-step apply, protected confirmation. |
| S4c | Finalization (docs, CI) | README full pass (web + Functions + migration walkthrough, screenshots from `--demo`); `docs/architecture.md` and `docs/ui-mvp-plan.md` reflect remotes/layers; `docs/backlog.md` trimmed to what is still open; pack smoke covers a remote screen in `--demo`. | Docs reviewed by the owner; pack smoke green. |

**Done when:** the S0-style smoke passes on the published package, including one real Function App migration in a dev
environment; this file is deleted (nothing in work; `docs/backlog.md` holds the rest).
