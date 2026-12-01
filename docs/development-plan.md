# AzCfg — development plan (0.8.0 → finalization)

The only active plan. Decided with the owner on 2026-12-01 (replaces the 0.7.x finalization plan; 0.7.2 is published).
Goal: make AzCfg comfortable for a workspace with several services (web apps **and** Function Apps), then finalize.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Owner's remarks covered | Status |
| --- | --- | --- | --- | --- |
| S0 | — | Smoke of 0.7.2, remote branch clean-up | — | **user**, not started |
| S1 | 0.8.0 | Workspace explorer and key grid (UI) | 1, 5, file highlighting | **next** |
| S2 | 0.9.0 | Local files: App Configuration values in `appsettings*.json`, layers, conventions | 2, 4 | waits for S1 |
| S3 | 0.10.0 | App Service / Function App settings as remotes + migration (Core, CLI) | 3 | waits for S2 |
| S4 | 1.0.0 | Remotes and migration in the UI, finalization | 3 (UI), finalization | waits for S3 |

**Next action:** start S1 (S0 is the owner's and does not block it).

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

## S1. Workspace explorer and key grid — 0.8.0
UI-only plus one additive Core enum value; no ADR. Remarks: (1) find projects in a big workspace, see `azcfg.json`;
(5) adjustable columns, optional columns instead of more detail; (2/4, first half) see which files a project syncs.

**Read first:** `docs/ui-mvp-plan.md` §2.2–§2.5, §2.12, §9; `src/AzCfg.Ui/Components/KeyTree/`,
`src/AzCfg.Ui/Features/Workspace/`, `src/AzCfg.Ui/Features/Platform/LayoutState.cs`,
`src/AzCfg.Infrastructure/Local/WorkspaceScanner.cs`.

**Step 0 (orchestrator):**
- `ConfigFileKind.Manifest` (Core) — the `azcfg.json` that applies to a project (searched from the project folder up to the
  git root, as the manifest reader does); `ConfigFileInfo.Path` is its real path (may be an ancestor folder).
- `ProjectSession.SourceFilter` (`string?` — a local source: `user-secrets`, `appsettings.local.json`,
  `local.settings.json`) + a command `browse.filterBySource` the explorer can call.
- UI layout store: `<UiStatePaths.Root>/ui/layout.json` (port in `AzCfg.Ui.Application`, atomic write like
  `workspaces.json`): sidebar/inspector widths and per-grid column settings `{ gridId: { column: { width, visible } } }`.

| Agent | Area | Delivers | Accepted when |
| --- | --- | --- | --- |
| S1a | Scanner + Explorer (`WorkspaceScanner`, `Features/Workspace`) | Manifest row per project ("shared" badge links to it). Filter box in the WORKSPACE header (palette command "Filter projects"; substring on project/solution name; matching projects keep their solution parent; `Esc` clears) and toggle chips **Apps** (hide libraries/tests) · **Bound** · **Shared**; filter + chips persisted per workspace. Config file rows: the bound values/secrets target files are **highlighted** (accent text + `values`/`secrets` badge); clicking a target row opens the project tab in Browse with `SourceFilter` set; other file rows stay informational in S1 (S2 makes them open Layers). | Scanner tests (manifest in project folder / ancestor / none); bUnit tests for filter + chips; empty state "No projects match ‘x’ [Clear]". |
| S1b | Key grid (`Components/KeyTree`, `Features/Browse`, `Features/Compare`, `LayoutState`) | Resizable columns: drag handle in each header, double-click resets, min widths (Key 160, others 80), widths persisted per grid (`browse`, `browse-remote`, `compare`). Column chooser: header context menu with checkboxes; Key always visible; new optional **Source** column (file name of the local value) — off by default; hidden-column state persisted. Browse toolbar: Source dropdown (All / each bound target) bound to `SourceFilter`, shown as a removable chip. Sidebar/inspector widths persisted too. | bUnit tests: resize clamps and persists, hidden column not rendered, Source filter limits rows and survives mode switch; layout store tests (missing/corrupt file → defaults). |

**Done when:** in `azcfg ui --demo` a workspace with ≥ 2 solutions can be narrowed to one bound project by typing; the
project's target files are visibly highlighted and a click shows only that file's keys; Key/Local column widths survive a
reload; the Source column can be turned on and off. CHANGELOG `[0.8.0] Added`; `docs/ui-mvp-plan.md` §2.3/§2.5 updated.

---

## S2. Local files: values in `appsettings*.json`, layers, conventions — 0.9.0
Remarks: (2) sync **App Configuration values (not secrets)** into the project's own `appsettings.json` /
`appsettings.{Name}.json`, not only `appsettings.local.json`; (4) see each config file and how a local value relates to
Azure; recommend where things belong for web apps vs Function Apps. Absorbs backlog MV4 (custom JSON file) and MV5
(`LocalTargetNotLoaded`) and the "effective configuration" candidate.

**Read first:** ADR 0006, 0007, 0009, 0012 (health, "Never"), 0013 (key selection); `docs/architecture.md` local targets;
`src/AzCfg.Infrastructure/Local/*Target.cs`, `GitTrackedSettingsReader.cs`.

**Step 0 (orchestrator): ADR 0017 "Values in tracked appsettings files, configuration layers, target conventions"** —
supersedes the "never write tracked `appsettings*.json`" line of the backlog; the security rule "secrets are never
written to git-tracked files" stays absolute. Decisions to write (confirm with the owner before merging the ADR):
1. **Target.** `LocalTargetKind.AppSettings` + optional `LocalTargetBinding.FileName` (default `appsettings.json`; any
   `appsettings.{Name}.json`; for `AppSettingsLocal` the same field gives MV4's custom git-ignored name). `AppSettings` is
   **values-only**: never offered or accepted as a secrets target (`IsSafeForSecrets = false` even if git-ignored).
2. **No secrets in it.** KV references go to the secrets target; with no secrets target the pull of that key is an
   `ApplyBlocker`. A plain value under a secret-like key → plan warning (reuse the `SecretLikeKeyInTrackedFile` rule).
3. **Managed keys only.** Pull writes/updates only keys of the service (+ global) scope; keys the file already has that
   Azure never had (`Logging`, `AllowedHosts`, …) are untouched. Push from a tracked file: such unmanaged keys are listed
   as "local only, not pushed" and are pushed only when selected (`--key`, UI checkbox) — no surprise uploads of defaults.
4. **In-place edit.** The writer patches values and keeps formatting, comments, key order and `//@global` markers; a file
   it cannot patch safely (JSON with comments it cannot round-trip) → blocker with the reason, never a rewrite.
5. **Visible git impact.** A pull/use that changes a tracked file adds warning `TrackedFileChanged` ("commit or revert
   appsettings.json"); `use <protected env>` into a tracked file needs the same confirmation as a protected apply.
6. **Layers (read-only).** Core `ConfigLayers` for a project + runtime environment name (UI picker, default
   `Development`; azcfg never guesses it from `launchSettings.json`): ordered sources `appsettings.json` →
   `appsettings.{Runtime}.json` → user-secrets (Development only) → bound targets → Azure, each value or `***`, and which
   one wins at runtime. No values of secrets, only presence/fingerprint.
7. **Conventions (hard-coded, not configurable).** Project kind from the `.csproj` (Functions: `AzureFunctionsVersion` or
   the Functions worker SDK package; otherwise web/worker). Recommended: Functions → values + secrets `local.settings.json`;
   web/worker → values `appsettings.local.json` (or `appsettings.json` per decision 1), secrets user-secrets. Bind wizard
   preselects the recommendation; `status --check` adds `TargetNotConventional` (Info) and MV5 `LocalTargetNotLoaded`
   (Warning: `appsettings.local.json`/custom file not referenced in the project's `*.cs`, user-secrets without
   `UserSecretsId`, `local.settings.json` in a non-Functions project). File names only in reports.

| Agent | Area | Delivers | Accepted when |
| --- | --- | --- | --- |
| S2a | Targets: Core sync rules + Infrastructure targets + CLI binding | `AppSettings` target and `FileName` (decisions 1–5): plan rules in Core (TDD), in-place JSON patcher in Infrastructure, `config set project.values appsettings:<project>[#<file>]` and `appsettings-local:<project>#<file>`, `azcfg.json` schema accepts `file`. | Core tests for every decision 1–5; Infrastructure tests: comments/order preserved, unmanaged keys untouched, unpatchable file → blocker; scenario test: bind values to `appsettings.json` → `pull` → edit → `push` (unmanaged `Logging` not pushed) → canary secret never in the file or `--json`. |
| S2b | Layers + conventions (Core `Layers/`, `Health/`, CLI `status`) | `ConfigLayers` service (decision 6), project-kind detection + recommendations (decision 7), health kinds `TargetNotConventional`, `LocalTargetNotLoaded`, `TrackedFileChanged` wiring; `status --check` output + `--json`. | TDD for layer order/winner incl. secrets masked; detection on fixture `.csproj` files; health check tests; `status --check --json` snapshot test. |
| S2c | UI (`Features/Project` bind wizard, `Features/Browse` inspector, `Features/Workspace` file rows) | Bind wizard: `appsettings.json` option for values (never in the secrets list), recommended targets preselected with a one-line reason. Every config file row is clickable: target → Browse with `SourceFilter` (S1); non-target (`appsettings.json` when not a target, `appsettings.{Env}.json`) → Browse with a **Layers** filter showing that file's keys. Inspector **Layers** section: the ordered sources for the selected key, the winner marked, runtime-environment picker in the section header. Problems panel shows the new health kinds with "Rebind…" action. | bUnit tests for wizard options and the Layers section; demo world gets a web project bound to `appsettings.json` and a Functions project with `local.settings.json`. |

**Done when:** a web project can be bound with values in `appsettings.json`; pull changes only managed keys and keeps
comments; the inspector shows where a key's runtime value comes from; the Functions demo project is recommended
`local.settings.json`; no secret value ever reaches a tracked file (canary test). ADR 0017 linked from `CLAUDE.md`;
CLAUDE.md *Key conventions* updated (targets).

---

## S3. App Service / Function App settings as remotes, migration — 0.10.0 (Core, Infrastructure, CLI)
Remark (3): find configuration that lives in the App Settings of App Services / Function Apps and propose moving it into
App Configuration — the step that makes several services (multi-app workspaces) manageable from one store.
Replaces backlog stage 11 (RP0–RP6).

**Read first:** ADR 0014 (providers), 0004 (key naming), 0005, 0008, 0012; backlog stage 11 in git history
(`git show bf73a38:docs/backlog.md`) for the RP1–RP5 details reused below.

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
