# AzCfg — development plan (1.4.1 → environment map; deletion journal postponed)

The only active plan. Decided with the owner on 2026-12-01 (S1–S4), extended 2026-12-03 (S5), 2026-12-04 (S6–S8) and
2026-12-12 (1.4.1, S10, S11). **Re-planned 2026-12-21** after the owner's concept review: AzCfg in daily use is too
project-centric; the owner needs one place to see and change configuration across services and environments without
opening the Azure portal, and moving configuration between environments is the most valuable operation.
Goal from 2026-12-21: an **environment map** — rows are services and their keys (also services not cloned locally),
columns are `local`, `dev`, `stage`, `prod`; editing and moving configuration between any two columns happen on the map;
an AI agent reads and plans through the same Core (MCP), and every write is confirmed by the person.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Status |
| --- | --- | --- | --- |
| S1–S8 | 0.8.0–1.4.0 | Workspace and key grid, `appsettings*.json` values and layers, App Service remotes and migration, secrets on push, format-preserving writes, key model, File lens, Sync basket | done (see git and `CHANGELOG.md`) |
| 1.4.1 | 1.4.1 | `azcfg ui [PATH]`, single instance, app window; one binding lookup for environment commands; Key Vault fingerprint cache | done |
| S12 | 1.4.2 | One binding resolver for every client (CLI, UI, MCP) | not started |
| S13 | 1.5.0 | The service is the primary entity: service settings move out of the project binding | not started |
| — | — | Owner experiment (no code): release check by an agent through the skill and `--json` | before S16 |
| S14 | 1.6.0 | Environment map, **read-only** | not started |
| — | — | Checkpoint: one week of real use of the read-only map | after S14 |
| S15 | 1.7.0 | Edit and transfer on the map, explicit secret actions (former S10) | not started |
| S16 | 1.8.0 | MCP server `azcfg mcp` (ADR 0022, amended) | not started |
| S11 | next free minor | JSON keys (`application/json`) | not started; any time after S13 |
| S17 | next free minor | Clean-up: remove what the map replaced | after S15 |
| S9 | — | Deletion journal | **postponed** (owner 2026-12-08) |

**Next action:** S12, then S13 and S14. S10 is folded into S15 (its contract is kept there). S11 keeps its content and
can run any time after S13. S9 stays postponed; its draft is kept below. The known gaps after 1.4.0 are fixed only when
the owner asks or when a session touches that code anyway.
(When S17 is done and S9 is done or dropped, delete this file and its pointer in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

**Order and dependencies:** S12 → S13 → S14 → (checkpoint) → S15 → S16 → S17; S11 after S13 at any point. Strictly
sequential where listed: each builds on the previous release's types. Inside a session the agents run in parallel on
disjoint files.

**Estimate** (owner request, 2026-12-21) in agent tasks of about 40 minutes — one task is one PR with tests:
S12 ≈ 2, S13 ≈ 5–6, S14 ≈ 8–10, S15 ≈ 5–7, S16 ≈ 4–5, S11 ≈ 3–4, S17 ≈ 2–3; total ≈ 30–37 tasks (20–25 hours).
The estimate is from the pace of S5–S8 and is re-checked after S13.

Decided and **not** in this plan (2026-12-21, see the owner decisions below): one read/write contract shared by local
files and Azure; a Roslyn analysis of configuration usage; code generation of options classes from JSON; removing
existing features before the map replaces them. Still not in the plan (earlier decisions): filtering the JSON view or the
File lens text; free-text editing of local files; platform keys of App Settings and deployment slots in the key model; a
file watcher; multi-root workspaces; convention profiles; scanning `launchSettings.json`. Manifest v2 / key layout / team
environments stay in `docs/backlog.md`. CLI contracts change only additively.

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

**Owner decisions (2026-12-12), binding for 1.4.1–S11:**
11. No "Rename key" operation: a rename is a new key pushed + the old key deleted (deletes stay explicit, as today). Push
    instead recognises it: a new local secret whose fingerprint equals a known secret's is a link to that secret, not a new
    secret.
12. Every secret row of a plan names its action, vault and secret name: *New secret* (the name does not exist in the
    vault), *New version of an existing secret* (warning — other keys referencing it change too), *Link to existing secret*
    (no Key Vault write). The user can switch a row between "create new" and "link to existing".
13. The CLI is a secondary client: it gets only what Core already returns (plan text, additive `--json` fields); no new
    commands or UI-only features. CLI and UI must resolve the same binding for the same project (no divergent `pull`).
14. JSON keys: a remote key with content type `application/json` is always one key; a local array is pushed as one JSON
    key by default; an object only by an explicit "Store section as one key".
15. The UI stays a local Blazor Server app launched by `azcfg ui` (no hosted site, no IDE extension, no desktop shell for
    now). Revisit a desktop shell (Photino / BlazorWebView over the same components) only when tray, file watching, native
    dialogs or distribution without the .NET SDK are needed.
16. Key Vault: secret **values** are never cached; fingerprints may be cached in memory for the process lifetime.

**Owner decisions (2026-12-21), binding for S12–S17** (concept review; they supersede decision 13's "no new commands"
only for `azcfg mcp`):
17. **The map is a display, not a new engine.** `local`, `dev`, `stage` and `prod` look the same on the map, but Core keeps
    two write paths: local ↔ environment is the existing pull / push (3-way diff with the snapshot, conflicts, format-preserving
    patch); environment ↔ environment is the existing plan of edited JSON with a base (`PushSource.EditedJson(Json, BaseJson)`,
    2-way, etags). No common source/target interface over `ILocalTarget`, `IConfigStore` and `IRemoteConfigProvider`.
18. **The service is the primary entity.** Settings that belong to a service in an environment — the Key Vault for new
    secrets, App Service / Function App remotes and their Keep patterns — move from `ProjectBinding` (keyed by the repository
    path) to per-user service settings keyed by the service name; `azcfg.json` carries their shared part. `ProjectBinding` keeps
    only what belongs to the local clone: service name, local targets, file set, ignore patterns, active environment, snapshots.
19. **One binding resolver.** Only Core finds and reads a project's binding (`BindingLookup` / `ProjectService`); CLI, UI and
    MCP call it and never call `IUserStateStore.LoadBindingAsync` by a path themselves. A UI-source-rules test enforces it.
20. **Local differs per service.** The `local` column is the effective local value from the configuration layers
    (`ConfigLayersService`); a project whose app also reads App Configuration at runtime marks it in its binding, and that
    environment becomes the lowest layer of `local`. AzCfg never guesses it from code.
21. **Transfer between environments** works on selected keys, a key group or a whole service, and covers missing, changed
    and `global` keys. Every secret row names its action: *link to an existing secret* in the target vault (`{"@kv": name}`),
    *create a new secret* with a value the person types, or *copy the value* from the source secret. A copied value is read and
    written inside Core only (the edit JSON in memory); it never reaches the UI, logs, plans, `--json` or an agent.
22. **Changes per environment are the drafts.** The pending changes of an environment are its `RemoteDraft` (and the local
    files for `local`), shown as a counter on the column header and applied from there. No new "changes" concept; the Sync
    basket gets no new features.
23. **Agent writes:** through MCP an agent may plan and apply in every environment, always with the person's confirmation in
    the client form (elicitation); a protected environment needs its name typed in that form. Without elicitation, writes to a
    protected environment, `force`, deletes and global keys are refused with the CLI command to run. An agent never sees a
    secret value.
24. **Nothing is removed before the map replaces it.** Browse, Compare, Sync, the basket, the File lens and Problems stay as
    they are but get no new features; S17 removes what the map replaced and what the owner did not use (criterion: not used
    since S15).
25. **Code analysis and class generation are not built now.** An agent analyses code per task (skill / MCP). If the map later
    needs a "used in code" mark, the first version is a text search of key segments (extending `ProjectSourceProbe`), and "not
    found" is never shown as "unused". JSON → options class generation is not built (IDEs have "Paste JSON as classes").
26. **Stop rule:** after S14 the owner uses the read-only map for about a week. If it does not replace the Azure portal for
    daily reading, S15 is re-planned before any code.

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

## Known gaps after 1.4.0
Shipped behaviour that differs from the contract or was left out; not scheduled (owner decides).
- Keys enter the basket from the File lens and the inspector only; the Tree context-menu entry of ADR 0021 D3 is not added.
- Reveal of a masked local value (ADR 0021 D2): the inspector's Reveal goes through `ISecretRevealService.RevealLocalAsync`
  (reads the key from the bound targets); a click on a masked line in the lens selects the key, and Reveal is done in the
  inspector. `ILocalFileText.RevealAsync` is implemented by `LocalFileTextReader` but not called by the UI yet.
- `LocalFileTextReader` renders a target without a file (the in-memory demo user-secrets) from its values.
- Push review shows a plain value of a key stored in user-secrets whose Azure side is plain (`SecretKeyStoredPlain`,
  pre-existing since 1.1.0) — to check against AD-6.
- S7 carry-overs: `ReadIncludedAsync` default set, `ConfigRow.HasProblem` fill, `OverriddenBy` only for `Development`,
  `IFileOpener` shell handler, `DeleteSkipped` text match.

---

## Owner experiment (no code) — release check by an agent
Before S16: in a real task, Claude Code with the shipped skill runs `azcfg diff dev stage --missing --json` and
`azcfg diff local dev --json`, reads the PR's code and answers "are all configuration keys this change needs present in
stage?". Record what was missing (a tool, a field, the confirmation) in S16 *Carried over*. If the CLI is enough for
reading, S16 keeps only what reading through the CLI cannot give: confirmed writes.

---

## S12. One binding resolver (1.4.2)

### Read first
ADR 0006, 0012 (amendment 2), 0014 (project settings), 0016 amendment 1; `BindingLookup`, `ProjectService`,
`ProjectSettingsService`, `HealthService`, `WorkspaceService`, `RemoteService`.

### Carried over from 1.4.1
- `config get|set|list`, `ignore add|remove|list` and `status --check` (health) still look the binding up by the exact
  `--project` path; only the environment commands use `BindingLookup`.
- `azcfg ui --demo` ignores `PATH` and never reuses a running host.

### Work (one agent, decision 19)
- Every CLI command, `HealthService`, `ProjectSettingsService`, `WorkspaceService` and `RemoteService` resolve the binding
  through one Core entry point (from a repository root or any project folder, the same project as the UI).
- A UI-source-rules test: no `LoadBindingAsync` call outside Core use cases and the state store.
- Scenario test: bind in the UI layer, then `config list`, `ignore add` and `status --check` from the repository root see
  the same binding.

### Done when
- `dotnet build` + `dotnet test`; scenario test; release PR 1.4.2.

---

## S13. The service is the primary entity (1.5.0)

### Read first
ADR 0005, 0006, 0012 (amendment 2), 0014 (amendments 2–3), 0018; `ProjectBinding`, `ProjectManifest`, `JsonUserStateStore`,
`SyncService` (`ReadEntriesAsync`, vault fallback), `ConfigComparisonService`, `MigrationService`, `ResourcesSection`.

### Step 0 — contract (orchestrator): ADR 0023 "Service settings and the environment map" (decisions 17–20)
- `ServiceSettings(Service, VaultByEnvironment, Remotes, …)` stored per user by service name (state folder, never the
  repository); the shared part in `azcfg.json` as today. Precedence as today: flag > personal > `azcfg.json` > detection.
- `ProjectBinding` loses `VaultByEnvironment` and `Remotes` (read through the service); a migration of `projects.json`
  moves them on first load, idempotently; two projects of one service with different vaults → the newest wins and a
  warning names both.
- Read paths that need no local clone take a service name: reading an environment, comparing two environments, listing
  secret names, migration proposal. Local paths keep taking `ProjectBinding`.
- The binding records "the app reads App Configuration `<env>` at runtime" (decision 20), unset by default.
- CLI contracts unchanged: `config set project.vault.<env>` and `project.remote.*` write the service settings.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S13a | Core + Infrastructure | `ServiceSettings`, store, `projects.json` migration, service-name overloads of the read and compare paths, CLI `config` mapping, scenario test (bind → vault set → second project of the same service sees it) |
| S13b | UI | Resources and binding dialogs read and write service settings; a service without a cloned project can be opened for Compare (read-only) |

### Done when
- Existing tests pass unchanged except the moved fields; migration test of an old `projects.json`; release PR 1.5.0.

---

## S14. Environment map, read-only (1.6.0)

### Read first
ADR 0010, 0017 D6, 0019, 0020, 0023; `EnvironmentComparer`, `ConfigComparisonService`, `ConfigLayersService`,
`AppConfigStore.ListServicePrefixesAsync`, `ISecretStore.ListNamesAsync`; `KeyTreeGrid`, `CompareMatrix`; `docs/ui-components.md`.

### Step 0 — contract (orchestrator): ADR 0023 amendment "Map read model"
- `EnvironmentMap` (Core): services of the stores (prefixes, plus `global`) × the profile's environments, plus `local` for
  services with a bound project. A cell is the effective value (plain value, or secret name + vault, never a value), its
  origin (store and label, App Service remote, local file / layer) and its relation to the row's other cells (missing,
  same, different).
- Reads: one store read per environment for all services (not one per service), Key Vault names once per vault
  (fingerprint cache of ADR 0019 amendment 1); `local` from `ConfigLayersService` with the runtime-App-Configuration layer
  of decision 20.
- **Unreferenced secrets:** per vault, secret names no App Configuration entry and no bound App Service references. Shown
  as "not referenced by App Configuration or bound apps" — never "unused" (an app may read the vault directly).
- Port additions only if a read cannot be built from existing ports (expected: a store read without a service filter).

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S14a | Core + Infrastructure | `EnvironmentMap` builder, all-services store read, unreferenced secrets, performance test on a seeded in-memory store (100 services × 3 environments) |
| S14b | UI | The map as the home screen: grid of services/keys × columns, cell inspector (origin, layers), column JSON (read-only export), filters (differences, missing, secrets); a service row opens its project tab when cloned |
| S14c | Launch + demo | `azcfg ui --install-shortcut` (Start menu / desktop shortcut that starts or reuses the UI), demo world seeded for the map; docs/ui.md screens |

### Done when
- The demo shows services without a local project, differences across columns and unreferenced secrets; `dotnet test`;
  release PR 1.6.0. Then the checkpoint (decision 26).

---

## S15. Edit and transfer on the map (1.7.0)

### Read first
ADR 0011, 0018, 0019, 0021, 0023; `DraftService`, `RemoteDraft`, `CompareCopier`, `SyncService.PlanPushAsync`
(`EditedJson` with `BaseJson`, `ResolveReferenceAsync`), `ExportPromoteJsonAsync`, `PromoteCommand`.

### Carried over from S10 (explicit secret actions)
Today a local secret without a known secret URI becomes `CreateSecret` named after the key in the fallback vault: a
renamed key creates a duplicate secret and an existing name gets a silent new version; the row shows neither vault nor
secret name. Decisions 11–13 stand: every secret change has a `SecretAction` — `NewSecret` (the name does not exist),
`NewVersion` (the name exists: warning, never silent), `LinkExisting` (fingerprint equals a known secret's: a reference
only, no Key Vault write) — with the target vault and secret name; a local delete + a new key with the same fingerprint is a
rename pair; a row can switch between "create new" and "link to existing".

### Step 0 — contract (orchestrator): ADR 0018 amendment + ADR 0023 amendment "Transfer"
- `SecretAction` as above, plus `CopyValue` for transfers between environments (decision 21).
- `TransferPlanner` (Core): from selected source cells (keys, a key prefix or a whole service) builds the target's edit JSON
  on top of its export (`BaseJson`) — missing, changed and `global` keys (global still needs the global confirmation); secret
  rows get the chosen action; the result is planned and applied by the existing `PlanPushAsync` / `ApplyAsync`. `local` as a
  source is a push, `local` as a target is a pull of the selected keys (`PullSelectedAsync`).
- Editing a cell puts the change into the column's draft (decision 22).

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S15a | Core + CLI | `SecretAction` classification in push plans (former S10a), `TransferPlanner`, `CopyValue` inside Core, `promote` gains changed and global keys (`--changed`, `--global` additive), `PlanView` text, additive `--json` fields (`secretAction`, `vault`, `secretName`) + JSON regression test, scenario test dev → stage with all three secret actions |
| S15b | UI | Cell edit into drafts, column change counter and apply, "Transfer to…" on a selection with the per-secret action picker (names from the target vault), review → typed confirmation for protected environments |

### Done when
- A renamed secret key plans as *Link to existing secret*; an existing name as *New version* with a warning; a new name as
  *New secret* with `vault/secret` shown; a dev → stage transfer of a whole service plans missing + changed + global keys
  and the three secret actions; no secret value in any plan, log or `--json` (canary test); release PR 1.7.0.

---

## S16. MCP server (1.8.0)

### Read first
ADR 0022 (proposed), 0023; the owner experiment's notes; `skills/azcfg/SKILL.md`; `CliJson`.

### Step 0 — contract (orchestrator): ADR 0022 accepted with amendment (decision 23)
- Tools mirror the map and the transfer: read (`map`, `status`, `diff`, `missing_keys`, `export`), plan (`plan_push`,
  `plan_edit`, `plan_transfer`), apply (`push`, `edit`, `transfer`, `pull`) — every apply re-plans and asks the person by
  elicitation; protected environment → typed name in the form. No `confirm` / `yes` / `force` parameters.
- The binding comes from the S12 resolver only; the server never stores its own binding.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S16a | MCP host + tools | `src/AzCfg.Mcp`, `azcfg mcp` over stdio, tools over Core, tool ↔ `--json` parity tests |
| S16b | Confirmation + docs | Elicitation forms, fallback without elicitation, skill update, README *AI agents*, `.mcp/server.json` |

### Done when
- A scenario on in-memory fakes: plan transfer → elicitation accept → applied; decline → nothing written; protected
  environment without the typed name → refused; release PR 1.8.0.

---

## S17. Clean-up (next free minor)
Decision 24. Step 0: the owner lists what was used since S15. Candidates in order: the Sync basket (replaced by the map's
selection and drafts), Compare pairwise / matrix (replaced by the map), Problems as a separate panel (findings as marks on
map cells), File lens. Each removal: its ADR amended, tests removed with it, README and `docs/ui.md` updated; release PR.

---

## S11. JSON keys (next free minor; any time after S13)

### Read first
ADR 0004, 0006, 0017, 0019, 0020; `JsonProjection`, `KeyMapper`, the App Configuration store, every `ILocalTarget`.

### Step 0 — contract (orchestrator)
ADR 0023 "JSON keys" (decision 14):
- Model: `ConfigValue.Json` (or a content type on the entry — decided in the ADR) for a key whose value is a JSON array or
  object; the App Configuration store reads and writes the content type `application/json` (today it is ignored, the value
  is a plain string). Verify and record which .NET provider versions expand such values into a section at runtime.
- Pull: a JSON key is written into nested local files as a real array/object under its key (format-preserving patch);
  `local.settings.json` (`FlatDictionary`) keeps it as a JSON string value.
- Push: a remote JSON key stays one key; a local array under a new key is one JSON key by default; an object only when
  the key is marked "store as one key" (where the mark lives — project setting or binding — decided in the ADR). The
  index keys `A:0`, `A:1` of such a key are never pushed separately.
- Diff/fingerprint: JSON values compared normalised (whitespace and property order ignored).
- Out of scope: JSON values inside Key Vault secrets; JSON keys of App Service remotes.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S11a | Core + Infrastructure | Model, store content type, `JsonProjection`/targets read/write, diff normalisation, CLI plan text |
| S11b | UI | Browse and the File lens show a JSON key as one row with its value; "Store section as one key" action; inspector support |

### Done when
- `EdmConfig:EdmRecipients:AllowedEdrpou = ["123","456"]` (content type JSON) pulls as an array, pushes back as one key
  unchanged; a new local array pushes as one JSON key; scenario test; `azcfg ui --demo` screen; release PR (next free minor).

---

## S9. Deletion journal (next free minor) — postponed
**Postponed by the owner on 2026-12-08.** The draft below is kept as is; nothing of it is implemented. Before step 0 the
owner answers the open questions and re-checks the scope.

Owner 2026-12-07: deletions are tracked with their context and can be undone, separately for the local and the remote side.
It is **not** a config source and **not** the Sync basket (ADR 0021 D3): it never feeds sync, Browse or layers; it only
records what azcfg deleted and restores it on request.

### What exists today (not covered)
- Push is upsert; deletes only with `--delete`, global deletes explicitly (ADR 0018); a draft can be discarded before apply.
- Nothing remembers a delete after it is applied: a local key removed by Browse › Remove, a duplicate resolution or a pull,
  or a remote key removed by `push --delete` / a draft, is gone except for Azure's own history (App Configuration
  revisions, Key Vault soft-delete).

### Read first
ADR 0007 (secret safety), 0011 (AD-6, AD-7), 0018 (global deletes), 0019 (patch, stamps), 0020 (file set, duplicates), 0021.

### Step 0 — contract (orchestrator): ADR (next free number; 0022 is the MCP server) "Deletion journal"
- **Entry** `DeletionEntry(Id, OperationId, At, Key, Side, Origin, Original, Operation)`:
  - `Side`: `Local` | `Remote` — a local delete and a remote delete are different entries, restored independently; one push
    that deletes on both sides shares an `OperationId`, so the UI groups them and offers "restore local", "restore remote", "both".
  - `Origin` (where): local — project, file name, `ProjectFileRole`, section, `//@global` marker; remote — environment,
    store endpoint, scope (`global`/service), label, Key Vault reference (vault + secret name).
  - `Original`: a plain value; a secret is **never stored** — only the reference and a fingerprint
    (`ISecretFingerprinter`), per the security invariants.
  - `Operation`: Remove local key, Duplicate resolution, Pull, Push `--delete`, Draft apply, Global delete.
- **Port** `IDeletionJournal` (Core): `AppendAsync`, `ListAsync(projectId)`, `MarkRestoredAsync`. Infrastructure: a JSON
  file in the user state folder (never in the repo), per project, with retention (proposal: 30 days or 500 entries).
- **Recording** in Core after a successful write only (a failed or refused write records nothing): `SyncService` push/pull,
  `DuplicateService`, local edits.
- **Restore** (`IDeletionService.RestoreAsync(entry, side)`), always as a normal reviewed change:
  - local: format-preserving patch back into the same file (ADR 0019, stamp check); the key exists with another value → a
    conflict to choose, never a silent overwrite;
  - remote App Configuration: set with `If-None-Match: *` (the key must still be absent) else a conflict; protected
    environments need the typed confirmation (AD-7);
  - Key Vault: a reference is restored as a reference; a deleted secret is recovered only through Key Vault soft-delete
    (`RecoverDeletedSecret`) when the vault has it and the user has the role; otherwise the entry says "not restorable";
  - a local secret (user-secrets, secrets target): its value is not journaled; restorable only from the Key Vault secret it
    references or was pushed to (pull of that key); otherwise "not restorable".

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S9a | Core + Infrastructure | journal store, recording in every delete path, restore use case, scenario test (delete → restore local only / remote only) |
| S9b | UI | "Recently deleted" view (grouped by operation, filter by side/env/file), restore actions with review, inspector "Deleted here" history for a key |

### Open questions for the owner (before step 0)
1. Local secrets: accept "not restorable unless in Key Vault", or keep their values encrypted per user (OS keychain/DPAPI — a new dependency)?
2. CLI: add `azcfg deleted` / `azcfg restore <id>` with `--json`, or UI only in its release?
3. Retention: 30 days / 500 entries per project?
4. Record only deletes, or also overwritten values (an "undo" for value changes)?

### Done when
- Every delete path writes one entry with key, side, origin, time and the original (plain) value; no secret value in the
  journal file (security invariant test with a canary).
- Restore local only, remote only and both from one push `--delete`; a conflict when the key came back meanwhile.
- `dotnet build` + `dotnet test`; `azcfg ui --demo` screen "Recently deleted"; release PR (next free minor).
