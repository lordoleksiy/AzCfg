# AzCfg — development plan (0.8.0 → 1.4.0)

The only active plan. Decided with the owner on 2026-12-01 (S1–S4), extended 2026-12-03 (S5) and 2026-12-04 (S6–S8:
key-centric configuration model + File lens, from the UI architecture review of 2026-12-04).
Goal: make AzCfg comfortable for a workspace with several services (web apps **and** Function Apps), then turn the UI into
one key-centric configuration environment: every key shows its sync state, where it lives and its runtime value; local
files are visible as they are and changed only by structural, format-preserving operations.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Owner's remarks covered | Status |
| --- | --- | --- | --- | --- |
| S0 | — | Smoke of 0.7.2, remote branch clean-up | — | **user**, not started |
| S1 | 0.8.0 | Workspace explorer and key grid (UI) | 1, 5, file highlighting | done (PR #73–#76) |
| S2 | 0.9.0 | Local files: App Configuration values in `appsettings*.json`, layers, conventions | 2, 4 | done (PR #78–#82, #83) |
| S3 | 0.10.0 | App Service / Function App settings as remotes + migration (Core, CLI) | 3 | done (PR #84–#87, #88) |
| S4 | 1.0.0 | Remotes and migration in the UI, finalization | 3 (UI), finalization | done (release PR, see git) |
| S5 | 1.1.0 | Secrets on push: new user-secrets keys → Key Vault, references to existing secrets, deleting global keys; local-edit defects D1–D4 | 6, 7, 8, review D1–D4 | done (PR #97) |
| S6 | 1.2.0 | Foundations: format-preserving patch for every local target, safe writes, one read per view | review §4, §3 | done (release PR, see git) |
| S7 | 1.3.0 | Key model in Browse, project file set, duplicate values across local files | review §1, §2, owner 1/6/7/8 | not started |
| S8 | 1.4.0 | File lens (read-only real files) + Sync as review → apply basket | review §4–§5 | not started |

**Next action:** S7. (The 1.0.x smoke stays with the owner; each release is smoked by the owner before the next session.
When S8 is done and smoked, delete this file and its pointer in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

**Order and dependencies:** S5 → S6 → S7 → S8, strictly sequential (each builds on the previous release's types); inside a
session the agents run in parallel on disjoint files. Four sessions are the minimum: S5 is already planned and owns the
code D4 lives in; S6 is the base every structural operation and view needs; S7 and S8 are split only because together
they would need four agents on the same Browse files.

Decided and **not** in this plan: filtering the JSON view or the File lens text (dropped by the owner — the views always
show the whole document); free-text editing of local files (File lens is read-only; structural operations + "Open in
IDE"); platform keys of App Settings and deployment slots in the key model; a file watcher (hash/mtime check before every
write instead); multi-root workspaces; user-configurable convention profiles (ADR 0012 "Never"); scanning
`launchSettings.json` or code to classify settings, or to learn the real configuration load order (`Program.cs` structure —
`docs/backlog.md` candidate). Manifest v2 / key layout / team environments stay in `docs/backlog.md`. CLI contracts do not
change, except the additive `--json` values named in S5.

**Owner decisions (2026-12-04), binding for S5–S8:**
1. A key duplicated **within one runtime layer** (values ↔ secrets target, `appsettings.json` ↔ `appsettings.local.json`
   / a custom git-ignored file) blocks push of that key until resolved; the UI resolves it in place (keep one copy, remove
   or move the others, format preserved). Overrides across environment layers (`appsettings.json` ↔
   `appsettings.{Env}.json`) are normal configuration: shown as "overridden", never blocking.
2. One universal format-preserving patch for every local target (no full rewrites of existing files).
3. Performance/maintainability of reads: one remote read per view, invalidation by cause (S6).
4. Sync with an empty basket behaves as today (all changes selected); a non-empty basket preselects only its keys.
5. The basket lives in the session only (like drafts).
6. AzCfg sees every supported `appsettings*.json` of the project; which ones it includes is a per-user project setting
   with a default from the conventions (S7). Included-but-not-bound files are never synced with Azure; they are written
   only to resolve duplicates.
7. A key that differs only in case between files: a warning on that key, not a health finding.
8. Duplicates are configuration management, not runtime diagnostics: the UI shows every copy and its file and lets the
   user pick; no load-order caveats in that flow.
9. `local.settings.json`: values are written plainly into `Values` — no `//@global` markers (scope comes from Azure/base).
10. The new duplicate blocker is an **additive extension of the `--json` contract** (S5): existing fields, values, exit
    codes and other scenarios unchanged; consumers checked, the value documented, a JSON regression test added.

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

## 1.1.1 patch — pick an existing secret by name (done, release PR)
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
---

## S7. Key model in Browse, project file set, duplicates (1.3.0)

Carried over from S6: the UI recognises a skipped global delete by the `DeleteSkipped` message text (pinned by a Core test) —
a structured flag would be cleaner if S7 touches `SyncWarning`. After a local edit Browse recomputes diff and summary from the
cached remote configuration (`InspectAsync` with a prefetched remote: no App Configuration read, Key Vault references are
fingerprinted again). `InMemoryLocalTarget` / `FakeLocalTarget` are not patchable (no patch parity in the test fakes).

### Read first
ADR 0017 (D1, D3, D6), 0019; review notes in this section; `ConfigurationService`, `BrowseRows`, `BrowseInspector`,
`LayersSection`, `ConfigLayersService`, `IWorkspaceScanner`, `JsonUserStateStore` (`projects.json`).

### Step 0 — contract (orchestrator)
ADR 0020 "Key-centric configuration model, project file set, local duplicates" (owner decisions 1, 6, 7, 8):
- **Key model:** no stored aggregate. The Browse row/inspector is a projection, at render time, of independent
  sub-models joined by key: Sync (`ConfigDiff`, incl. `LocalOnly` = unmanaged, ignored), Placement (remote scope/label/KV
  reference; local files and their role), Runtime (`ConfigLayers`), Draft, Problems (`ProblemRow.Key`), Migration class.
  Each keeps its own source, cache and invalidation (ADR 0019). The row key is ordinal (as sync); Runtime joins ignoring
  case; keys differing only in case get a per-key warning (decision 7, not a health finding).
- **Sync state vs runtime:** sync state is relative to the bound targets; a key overridden by another layer (e.g.
  `appsettings.{Env}.json`) is marked "overridden by ‹file›", never a sync state and never a blocker.
- **Project file set (decision 6):** every supported file of the project (`appsettings.json`, `appsettings.{Name}.json`,
  `appsettings.local.json`/custom, user-secrets, `local.settings.json`) has a role — values target, secrets target,
  included, excluded. Default from `TargetConventions` and the scan; stored per user in `projects.json` (optional,
  additive field; the CLI ignores it — no CLI contract change). Included files are shown and read, never synced with Azure.
- **Duplicates (decisions 1, 8):** `LocalCopies(Key, Copies)` — copies of one key in files of **one runtime layer**
  (values ↔ secrets target; `appsettings.json` ↔ `appsettings.local.json`/custom; never across environment layers). Pure
  Core `DuplicatePlanner`: Keep this copy (others removed) / Move to ‹file› (set there, removed elsewhere) → one
  `LocalPatch` per file. Invariants: a secret copy (by `LocalSecrecy`) never moves into a tracked file; secret values move
  server-side as `SecretString`, shown only as masks/fingerprints; all stamps checked before the first write; destination
  written first, removals after (every intermediate state is a valid, re-resolvable state). The S5 blocker
  `DuplicateLocalKey` is extended to every same-layer duplicate.
- Shared types merged first: `LocalCopies`, `LocalCopy`, `DuplicateResolution`, `ProjectFileRole`, `ProjectFileSet`,
  the `IDuplicateService` / file-set service signatures in Ui.Application, the `ConfigRow` additions the UI agent needs.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S7a | Core + Infrastructure + Ui.Application services | `DuplicatePlanner` (TDD), duplicate detection over the file set, blocker extension; file-set scan + `projects.json` field (old files read as the default); `IDuplicateService` (stamps → patches through ADR 0019 writes); `ConfigurationService` fills unmanaged, overridden, case-mismatch, copies, problem keys |
| S7b | UI | Browse Tree: unmanaged (muted), overridden ⧉, case warning, problem and duplicate badges; inspector sections Sync / Files (every copy, file:line, Open in IDE) / Runtime / Azure; inline conflict actions Keep local / Keep remote / own value (= local set + `KeepLocal`); Copies section with Keep this / Move to; Sync shows "Resolve duplicate" on the blocked key; project settings: file set with roles and "reset to default" |

### Done when
- Scenario (in-memory + real files in tests): a key in `appsettings.json` and `appsettings.local.json` → Browse shows both
  copies → Keep this → both files patched, comments kept → push unblocked; values ↔ secrets duplicate resolved without the
  secret value reaching markup, logs or a tracked file.
- `appsettings.Development.json` overriding a bound key shows "overridden", push not blocked.
- Unmanaged keys of `appsettings.json` are visible and pushable only when selected (ADR 0017 D3 unchanged).
- An own value resolves a conflict and is then pushed; `dotnet build` + `dotnet test`; `azcfg ui --demo` screens (Tree with
  markers, inspector Copies, file-set settings); release PR 1.3.0.

---

## S8. File lens and Sync as review → apply (1.4.0)

### Read first
ADR 0011 (AD-6), 0019, 0020; `docs/ui-components.md`; `CodeEditor`, `BrowseView`, `PushView`, `PullView`, `SyncMode`,
AD-10 cross-feature flows (`IActivationFlow` pattern).

### Step 0 — contract (orchestrator)
ADR 0021 "File lens and Sync basket":
- **File lens:** Browse presentation Tree | File | JSON (Azure); File replaces the synthesized "Local JSON". Read-only
  Monaco with the file's real text, never filtered; gutter decorations from the key model (A/M/D, ⇣, !, unmanaged,
  overridden, global, duplicate, problem, draft); a click selects the key in the shared inspector; "Open in IDE". Any file
  of the project file set. Source: a Core port `ILocalFileText.ReadAsync(file) → LocalFileText(Text, Spans, Stamp)` —
  value spans by key from `JsonSyntaxParser`; the UI receives text in which every value that `LocalSecrecy` marks secret
  is replaced by `"***"` server-side (AD-6 rule 7 — user-secrets, secrets targets, shared `local.settings.json`).
- **Basket (decisions 4, 5):** lanes ⇡ Local → active, ✎ Edits → env (the existing draft), ⇣ Active → Local; Migrate stays
  its own two-step view. The basket holds keys only, per lane, in `ProjectSession` (session lifetime, survives mode
  switches and invalidation). Keys enter from the gutter, the Tree and the inspector ("Add to push/pull"); review always
  re-plans in Core and intersects with the basket (`PlanSelection`, `PullSelectedAsync`); keys no longer changed are
  listed as such; "N more changes outside the basket [Add]". Empty basket = today's behaviour. Remove from basket (no
  change) ≠ Discard change (local: pull the key; draft: revert). A key in two lanes of one env gets a warning. After apply:
  applied keys leave the basket, failures (412) stay marked. Cross-feature entry through `IBasketFlow` (no-op default,
  replaced by the Sync feature).
- Shared types merged first: `ILocalFileText` + `LocalFileText`, the basket members of `ProjectSession`, `IBasketFlow`.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S8a | Infrastructure + Browse | `ILocalFileText` over `JsonSyntaxParser` (server-side masking, stamps), File mode in Browse with gutter + selection sync, Explorer file rows open the File lens, "Add to push/pull" through `IBasketFlow` |
| S8b | Sync feature | Lanes, basket-preselected review, outside-the-basket counter, stale keys, Remove vs Discard, two-lane warning, post-apply clean-up, `IBasketFlow` implementation |

### Done when
- Security invariant tests: no secret value in the File lens text for user-secrets, a secrets target and a shared
  `local.settings.json`; comments of the real file visible; the text is never filtered.
- Sync with an empty basket behaves exactly as 1.3.0 (existing tests unchanged); add three keys from the File lens →
  review shows only them + "N more outside" → apply → basket empty; a 412 key stays marked.
- `dotnet build` + `dotnet test`; `azcfg ui --demo` screens (File lens with gutter, basket review); release PR 1.4.0;
  README / `docs/ui-mvp-plan.md` §2.5, §2.7 updated.
