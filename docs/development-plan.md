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
| S4 | 1.0.0 | Remotes and migration in the UI, finalization | 3 (UI), finalization | **next** |

**Next action:** the owner smokes the published 0.10.0 (S0-style checklist), then start S4.

Decided and **not** in this plan: filtering the JSON view (dropped by the owner — the JSON view always shows the whole
document); multi-root workspaces; user-configurable convention profiles (ADR 0012 "Never"); scanning `launchSettings.json`
or code to classify settings. Manifest v2 / key layout / team environments stay in `docs/backlog.md`.

## How to run a session (every session)
One session = one orchestrator run = one release = **one PR into `master`**, merged only by the owner (the
orchestrator never merges). Use `/issue-orchestrator` with the session section below as the issue.
1. **Start:** `git fetch`; read this file, the docs listed under *Read first*, `docs/ui-components.md` before UI code.
2. **Step 0 — contract (orchestrator):** the ADR (or amendment) and the shared Core types the agents build on
   (records, enums, port signatures, `ProjectSession`/state members the UI agents share), TDD, committed and pushed on
   the session's integration branch `feature/<session>-<slug>` (from `origin/master`).
3. **Agents (2–3, parallel worktrees):** one per agent row, each `feature/<session><letter>-<slug>` from
   the integration branch → tests → code → commit (no push, no PR). Agents touch only their listed area; a needed change in another
   agent's area goes back to the orchestrator.
4. **Integration (orchestrator):** merge the agent branches into the integration branch, `dotnet build AzCfg.slnx` + `dotnet test AzCfg.slnx`, the session's
   scenario test (`/cli-scenario-test`), and `azcfg ui --demo` in the browser pane for UI changes (screens from *Done when*).
5. **Release (same branch):** `<Version>` + `<PackageReleaseNotes>` in `src/AzCfg.Cli/AzCfg.Cli.csproj`, `CHANGELOG.md`, README
   (user-visible usage), `docs/architecture.md` / `docs/ui-mvp-plan.md` sections the session changed. Then the one PR into `master` with a
   short description; the owner merges it, which publishes.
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
