# Hand-off: orchestrator for S2 (0.9.0) — values in `appsettings*.json`, layers, conventions

Transient file. The orchestrator owns it for S2 and **deletes it in the release PR** (step 6 of
`docs/development-plan.md` → *How to run a session*). The plan's S2 section is the scope; this file is the
*how*: format, ownership, delegation briefs and the verification gates. Where they differ, the plan (and ADRs) win.

## 0. State at hand-off (2026-12-01)

- `origin/master` = `12e3a15` (merge of PR #76, release 0.8.0). S1 is done: PR #73–#76.
- Baseline to record at start: `dotnet build AzCfg.slnx -v q --nologo` + `dotnet test AzCfg.slnx -v q --nologo` → note
  the test counts per project; every gate below compares against them.
- **Leftovers from S1** (clean before fan-out, owner's OK for remote deletes):
  - worktrees `.claude/worktrees/agent-aca40adefd1047346` (`feature/s1a-explorer`) and
    `agent-ad9acb371f8817bd2` (`feature/s1b-key-grid`) — merged; `git worktree remove` both.
  - local branches `feature/s1-*`, `worktree-agent-*`, old `feature/*` — merged; delete locally.
  - remote merged `feature/*` branches (S0 step 4) — only with the owner's yes.
- **Gate before S2 starts:** the owner has smoked the published 0.8.0 (S0-style checklist). Problems found there go
  into S2 *Carried over* or a 0.8.x patch — not mixed into S2 agents.

## 1. Recommended format: one session, two phases, 4 agents

S2 is the largest session so far: 7 decisions, every layer (Core → Infrastructure → CLI → UI), and one decision needs
the owner before code. The plan's 3 agents are unbalanced — S2a alone carries Core rules, an Infrastructure JSON
patcher (the riskiest code of the session) and CLI binding — and S2a/S2b both claim `TrackedFileChanged`, while S2c needs
S2b's outputs. So:

| Phase | Who | Mode | Ends with |
| --- | --- | --- | --- |
| **A. Contract** | orchestrator + owner | interactive, in this checkout | ADR 0017 confirmed by the owner + contract PR merged into `master` |
| **B. Fan-out** | 4 worktree agents in parallel | autonomous, one PR each | 4 PRs, each passed the per-PR gate (§4) |
| **C. Integration + release** | orchestrator | in this checkout | scenario + `--demo` check green, release PR 0.9.0 |

**Why one session, not two:** Phase A is short but blocks on the owner's answers; Phase B needs exactly the context
Phase A produced (the ADR + contract hash). Splitting would force a second orchestrator to re-read everything.
Only if Phase A drags (owner unavailable, ADR reopened) end the session after the contract PR and start Phase B fresh
from this file + ADR 0017 — that is the designed cut point.

**Agent split (replaces the plan's S2a/S2b/S2c rows; acceptance criteria stay as in the plan):**

| Agent | Branch | Owns (may edit) | Must not touch |
| --- | --- | --- | --- |
| S2a | `feature/s2a-appsettings-rules` | `src/AzCfg.Core/Sync/**`, `Mapping/**`, `UseCases/**` (plan rules, decisions 1–5), `src/AzCfg.Cli/**` (binding syntax, `--json`), `tests/AzCfg.Core.Tests/Sync*`, `tests/AzCfg.Cli.Tests/**` incl. the S2 scenario | Infrastructure, UI, `Health/`, `Layers/` |
| S2d | `feature/s2d-json-patcher` | `src/AzCfg.Infrastructure/Local/**` (in-place JSON patcher, `AppSettingsTarget`, `FileName` support in `AppSettingsLocalTarget`), DI in `AddAzCfg`, `tests/AzCfg.Infrastructure.Tests/**` | Core (the port comes from the contract), CLI, UI |
| S2b | `feature/s2b-layers-conventions` | `src/AzCfg.Core/Layers/**`, `src/AzCfg.Core/Health/**`, project-kind detection (`Infrastructure/Local/CsprojDetector.cs` only), CLI `status` command files, their tests | `Sync/`, the patcher, UI |
| S2c | `feature/s2c-ui-layers-bind` | `src/AzCfg.Ui/**`, `src/AzCfg.Ui.Application/**`, `tests/AzCfg.Ui.Tests/**`, demo world (`src/AzCfg.Ui/Demo/**`) | Core, Infrastructure, CLI |

Shared-file exceptions (trivial merges only, orchestrator resolves): `CliApp.cs` registrations, `AddAzCfg` DI lines,
test stubs that gain `NotSupportedException` members.

## 2. Phase A — contract (orchestrator does this itself)

1. Read: `CLAUDE.md`, plan §S2 (*Read first* list), ADR 0006, 0007, 0009, 0012, 0013, `docs/architecture.md` local
   targets, `src/AzCfg.Infrastructure/Local/*Target.cs`, `GitTrackedSettingsReader.cs`, `Core/Health/HealthService.cs`.
2. Draft `docs/adr/0017-values-in-tracked-appsettings-layers-conventions.md` with `/adr` — decisions 1–7 from the
   plan, each with exact types and the default chosen.
3. **Owner checkpoint** (`AskUserQuestion`, one question per open point, default first). Open points to put to them:
   - Decision 1: is `AppSettings` with `FileName = appsettings.{Name}.json` in scope for 0.9.0, or only `appsettings.json`?
   - Decision 3: push of unmanaged keys — selected via `--key`/checkbox only (plan default) — confirm.
   - Decision 4: JSONC files (comments) — patch when the patcher can round-trip, blocker otherwise (default) — confirm.
   - Decision 5: does `use <protected env>` into a tracked file reuse the typed-name confirmation (default yes)?
   - Decision 7: web/worker default values target — `appsettings.local.json` (default) or `appsettings.json`?
   No code merges before the owner's yes on the ADR.
4. **Contract PR** `feature/s2-contract` (TDD in `tests/AzCfg.Core.Tests`, solution compiles, behaviour minimal):
   - `LocalTargetKind.AppSettings`; `LocalTargetBinding.FileName` (nullable, default resolved per kind);
     `azcfg.json` schema field `file`.
   - `SyncWarningKind.TrackedFileChanged`, `SyncWarningKind`/`ApplyBlocker` reasons for "KV ref with no secrets
     target" and "file cannot be patched safely" (names fixed here, so S2a and S2d agree).
   - Extract `IsSecretLike` from `HealthService` (private today) into a shared Core helper (e.g.
     `Security/SecretLikeKey.cs`) — S2a (plan warning) and S2b (health) both use it.
   - Port for the patcher, e.g. `ILocalTarget` stays; add whatever the in-place write needs (managed-keys-only write
     signature) to `Core/Abstractions` + a fake in `tests/AzCfg.Core.Tests/Fakes`.
   - Layers + conventions **records and interfaces only**: `ConfigLayers`/`ConfigLayer`/winner, `ProjectKind`
     (`Web`, `Worker`, `Functions`), `TargetRecommendation`, `HealthCheckKind.TargetNotConventional`,
     `LocalTargetNotLoaded`; the service interface S2c calls (`IConfigLayersService` or a use case) with a stub
     implementation so the UI compiles and the demo can run before S2b lands.
   - UI contract in `AzCfg.Ui.Application`: what the inspector's Layers section and the runtime-environment picker read
     from `ProjectSession` (member names), so S2c does not invent state.
   - Push, open the PR, merge after green CI. Record the merge hash — **every agent branches from it**.

### 2a. Contract as built (`feature/s2-contract`)
Baseline before S2 (master `edb9361`): Core 878, Infrastructure 265, CLI 292, UI 815 tests. After the contract: Core 948, UI 822.
Where things are, per agent (the ADR is the spec):
- **S2a:** `LocalTargetBinding.FileName`/`ResolvedFileName` (validated), `ManifestTarget.File` (serializer/validator done;
  mapping manifest ↔ binding in `ProjectService`/`ManifestBinding` is S2a's), target name `appsettings` in
  `ProjectLookup.KindNames` (`#file` parsing in `ProjectSettingsService.ParseTargetAsync` is S2a's), `PullOptions`,
  `PullBlockReason`, `PullResult.BlockReason/BlockDetail` (S2a sets `LocalChanges` on the existing blocked result),
  `SyncWarningKind.TrackedFileChanged/SecretKeyInTrackedFile/SecretLikeKeyInTrackedFile`, `SyncPlan.LocalOnly`,
  `ConfigDiff.LocalOnly`, `Security/SecretLikeKey`. `ISyncService.PullAsync(…, PullOptions, …)` is a default interface
  method delegating to the old overload — `SyncService` must implement it and make the old overload call it.
  Fake: `tests/AzCfg.Core.Tests/Fakes/FakePatchableLocalTarget.cs`.
- **S2d:** port `Abstractions/IPatchableLocalTarget` + `Model/LocalPatch`, `Model/PatchCheck`; `LocalTargetKind.AppSettings`.
- **S2b:** `Model/ProjectKind`, `ProjectInfo.Kind` (init; detector must set `Web`), `Conventions/TargetConventions` +
  `TargetRecommendation` (implemented, tested — S2b owns `Core/Conventions/**` too), `Layers/*` records,
  `IConfigLayersService` + placeholder `ConfigLayersService` (returns no layers; S2b implements, DI already registered),
  `HealthSeverity.Info = -1`, `HealthCheckKind.TargetNotConventional/LocalTargetNotLoaded`, port
  `Abstractions/IProjectSourceProbe` (S2b implements it in `Infrastructure/Local/ProjectSourceProbe.cs` + DI line).
  CLI `HealthView` groups only Errors/Warnings today — add Info.
- **S2c:** `ProjectSession.RuntimeEnvironment` (default `Development`), `SetRuntimeEnvironment`, `Layers`/`SetLayers`
  (cleared by runtime change and `Invalidate`), `LayerFilter`/`SetLayerFilter` (exclusive with `SourceFilter`).
  `ProblemsSection.razor` labels non-Error groups "Warnings" — add Info. The demo host must register a demo
  `IConfigLayersService`.

## 3. Phase B — delegation

Launch all four in one message: `Agent` with `isolation: "worktree"`, `run_in_background: true`. Model/effort: S2d
(patcher) and S2a on the session's model at high effort; S2b and S2c default. Every brief contains, in this order:

```
You are agent <S2x> of AzCfg session S2 (release 0.9.0). Work only in this worktree.
Start: git fetch && git switch -c <branch> <contract-merge-hash>
Contract: docs/adr/0017-…md sections <n…>; plan docs/development-plan.md §S2 row <S2x> (acceptance criteria).
You own: <paths from §1>. Do not edit: <paths>. If you need a change outside your paths, stop and report it —
do not work around it.
Rules: CLAUDE.md (TDD for Core, one type per file, sealed records, CancellationToken, warnings = errors,
no secret values in tests' expected output except via SecretString "***"). UI agents read docs/ui-components.md
first. CLI changes keep a --json equivalent (/add-cli-command).
Tests you must add: <list from the plan's "Accepted when">.
Verify before reporting: dotnet build AzCfg.slnx -v q --nologo; dotnet test AzCfg.slnx -v q --nologo;
dotnet format AzCfg.slnx --verify-no-changes.
Finish: commit (message ends with the Co-Authored-By trailer), git push -u origin <branch>,
gh pr create --base master --title "S2x: …" (body: what/why, test counts, deviations from the ADR, ends with the
Claude Code line). Do not merge.
Report (≤15 lines): branch, head hash, PR URL, public API added, test counts before/after, deviations, open questions.
```

Agent-specific must-haves to put into the brief:
- **S2a:** the plan's scenario test (bind values to `appsettings.json` → pull → edit → push, `Logging` not pushed,
  canary secret never in the file or `--json`) runs on an **in-memory fake** of the patcher port — the real patcher
  arrives with S2d; Phase C re-runs it against the real target. CLI syntax exactly
  `config set project.values appsettings:<project>[#<file>]` and `appsettings-local:<project>#<file>`.
- **S2d:** round-trip fixtures: comments, trailing commas, key order, `//@global` markers, unmanaged keys
  (`Logging`, `AllowedHosts`) byte-identical after a patch; unpatchable input → blocker, file untouched (assert bytes).
  `AppSettings` target reports `IsSafeForSecrets = false` even when git-ignored.
- **S2b:** layer order `appsettings.json` → `appsettings.{Runtime}.json` → user-secrets (Development only) → bound
  targets → Azure; secrets only presence/fingerprint; runtime env from the caller, never from `launchSettings.json`;
  detection fixtures for web, worker, isolated Functions, in-process Functions `.csproj`; `status --check --json`
  snapshot.
- **S2c:** works against the contract's stub layers service; demo world gains a web project bound to
  `appsettings.json` and a Functions project with `local.settings.json`; `appsettings.json` never appears in the secrets
  list of the bind wizard (bUnit test); file rows: target → Browse with `SourceFilter`, non-target → Layers filter.
  *Carried over from S1* (Matrix resize, inspector drag handle, "shared" badge link) only if time remains — say so in
  the report, do not silently skip.

While agents run: do not edit their paths in this checkout. Answer agent questions via `SendMessage`; a cross-area
request ("I need a new member on X") is decided by the orchestrator — either a tiny follow-up commit on `master`
that the agent rebases onto, or deferred.

## 4. Verification

**Per-PR gate (orchestrator, before merging each agent PR):**
1. Scope: `git diff --stat origin/master...<branch>` — only the agent's paths (+ the shared-file exceptions).
2. Contract: no renamed/changed contract types; deviations listed in the PR body and acceptable.
3. Tests: the plan's *Accepted when* items exist and are meaningful (read them, not only the count); no existing test
   deleted or weakened; counts ≥ baseline.
4. Secret safety: grep the diff for real-looking secret values; canary assertions present where the plan asks.
5. Local: check out the branch, `dotnet build` + `dotnet test` + `dotnet format --verify-no-changes`.
6. Then `/code-review` (high) on the PR; fix-or-reply, then merge. Merge order: **S2d → S2a → S2b → S2c**
   (each later PR rebased on the updated `master` if it conflicts).

**Phase C — integration (after all four are merged):**
1. Full build + test on `master`; counts recorded.
2. S2a's scenario re-run against the real `AppSettingsTarget` (Infrastructure test or scenario with the real file
   target on a temp dir): comments kept, `Logging` untouched, canary absent from file and `--json`.
3. `/cli-scenario-test` for the session workflow if S2a's scenario does not already cover bind → pull → push.
4. UI: `preview_start` `ui-demo` → screenshots of: bind wizard (recommended targets, no `appsettings.json` in
   secrets), explorer file rows → Browse, inspector Layers section with the runtime picker, Problems panel with the new
   health kinds. Console clean, no CDN requests.
5. Plan *Done when* checked item by item; anything not met → fix now or list under S3 *Carried over* with the owner's OK.

## 5. Release PR (`feature/s2-release-0.9.0`)

`<Version>0.9.0</Version>` + `<PackageReleaseNotes>` in `src/AzCfg.Cli/AzCfg.Cli.csproj`; `CHANGELOG.md`; README
(binding values to `appsettings.json`, layers, `status --check` kinds); `docs/architecture.md` local targets;
`docs/ui-mvp-plan.md` sections changed; `CLAUDE.md` (*Key conventions* targets + ADR 0017 in the list); plan: S2 →
*done (PR #…)*, **Next action** → S3, delete §S2, note deferrals under S3 *Carried over*; **delete this file**.
Merging publishes — ask the owner before merging the release PR.

## 6. Launch prompt (paste into a new session in this folder)

```
You are the orchestrator for session S2 (release 0.9.0) of AzCfg. Read docs/handoff-s2.md first and follow it;
docs/development-plan.md §S2 is the scope, ADRs win over both. Start with §0 (baseline, S1 clean-up — ask me before
deleting remote branches), then Phase A: draft ADR 0017 and ask me the open points before writing the contract.
You may push branches and open/merge agent PRs that passed the §4 gate; ask me before merging the ADR and the release PR.
```
