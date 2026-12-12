# AzCfg — development plan (0.8.0 → 1.6.0; deletion journal postponed)

The only active plan. Decided with the owner on 2026-12-01 (S1–S4), extended 2026-12-03 (S5) and 2026-12-04 (S6–S8:
key-centric configuration model + File lens, from the UI architecture review of 2026-12-04), extended 2026-12-12
(1.4.1 patch, S10 secret actions, S11 JSON keys — owner remarks of 2026-12-12).
Goal: make AzCfg comfortable for a workspace with several services (web apps **and** Function Apps), then turn the UI into
one key-centric configuration environment: every key shows its sync state, where it lives and its runtime value; local
files are visible as they are and changed only by structural, format-preserving operations.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Owner's remarks covered | Status |
| --- | --- | --- | --- | --- |
| S0 | — | Smoke of 0.7.2, remote branch clean-up | — | superseded: every release is smoked by the owner; stale remote branches cleaned up by the owner 2026-12-08 |
| S1 | 0.8.0 | Workspace explorer and key grid (UI) | 1, 5, file highlighting | done (PR #73–#76) |
| S2 | 0.9.0 | Local files: App Configuration values in `appsettings*.json`, layers, conventions | 2, 4 | done (PR #78–#82, #83) |
| S3 | 0.10.0 | App Service / Function App settings as remotes + migration (Core, CLI) | 3 | done (PR #84–#87, #88) |
| S4 | 1.0.0 | Remotes and migration in the UI, finalization | 3 (UI), finalization | done (release PR, see git) |
| S5 | 1.1.0 | Secrets on push: new user-secrets keys → Key Vault, references to existing secrets, deleting global keys; local-edit defects D1–D4 | 6, 7, 8, review D1–D4 | done (PR #97) |
| S6 | 1.2.0 | Foundations: format-preserving patch for every local target, safe writes, one read per view | review §4, §3 | done (release PR, see git) |
| S7 | 1.3.0 | Key model in Browse, project file set, duplicate values across local files | review §1, §2, owner 1/6/7/8 | done (release PR, see git) |
| S8 | 1.4.0 | File lens (read-only real files) + Sync as review → apply basket | review §4–§5 | done (PR #102, #103, release PR, see git) |
| S9 | next free minor | Deletion journal: what was deleted, where, when, the original value; restore locally and/or remotely | owner 2026-12-07 | **postponed** (owner 2026-12-08) |
| 1.4.1 | 1.4.1 | Patch: `azcfg ui [PATH]` opens the current folder and project, single instance, app window; one binding lookup for CLI and UI; Key Vault fingerprint cache | 2026-12-12: 3, 4, 5, CLI pull | not started |
| S10 | 1.5.0 | Explicit secret actions on push: new secret / new version / link to existing, rename recognised by fingerprint | 2026-12-12: 1 | not started |
| S11 | 1.6.0 | JSON keys: a section stored as one App Configuration key (`application/json`) | 2026-12-12: 2 | not started |

**Next action:** the 1.4.1 patch, then S10, then S11 (owner 2026-12-12). S9 stays postponed by the owner (2026-12-08):
its draft stays below and is taken up only on the owner's decision, starting with the open questions in §S9; it takes the
next free minor version when resumed. The known gaps after 1.4.0 (§Known gaps) are fixed only when the owner asks.
(When S11 is done and S9 is done or dropped, delete this file and its pointer in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

**Order and dependencies:** S5 → S6 → S7 → S8 → 1.4.1 → S10 → S11 (S9 postponed), strictly sequential (each builds on the previous release's types); inside a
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

## 1.4.1 patch — launch, open project, binding lookup, Key Vault reads (not started)
One `/feature` run (or two small PRs), no new ADR: amendments to ADR 0016 (launcher) and 0019 (reads) in the same PR.
1. **`azcfg ui [PATH]`** (ADR 0016 amendment): `PATH` defaults to the current directory; the UI opens it as the workspace
   and selects the project that contains it. No `PATH` and the current directory is not inside a .NET project → reopen
   the last workspace (user state). **Single instance:** a second `azcfg ui` finds the running host (a lock/port file in
   the state root, loopback only, its login token) and asks it to open `PATH` in a new tab instead of starting a second
   server. **App window:** open the URL with Edge/Chrome `--app=<url>` when available, else the default browser;
   `--no-browser` unchanged. `--json` keeps printing `{ "url": … }`.
2. **Project auto-open:** after a folder is opened the UI selects, in order: the project of the launch path → the last
   project selected in this folder (per-user state) → the only project of the folder; Browse shows the active environment.
3. **One binding lookup for CLI and UI:** today the CLI looks a binding up by the exact current directory
   (`EnvironmentCommandBase`), the UI through `BindingLocator` (own folder, else an ancestor binding that points at this
   csproj; manifest first) — so `azcfg pull` from the repo root binds anew and writes other files than the UI. Move the
   `BindingLocator` rule into Core (`IProjectService.ResolveAsync`) and use it from the CLI. First a failing test that
   reproduces the divergence; paths compared normalised (full path, case-insensitive on Windows).
4. **Key Vault fingerprint cache** (ADR 0019 amendment, decision 16): today every view read calls `GetAsync` for every
   reference, sequentially, only to fingerprint it (`SyncService.ToStateItemAsync`). New: versioned secret URIs →
   fingerprint cached for the process; versionless → one `GetPropertiesOfSecretsAsync` per vault per read, re-read
   (`GetAsync`) only secrets whose `UpdatedOn` changed; first load in parallel with a small bound (4); Refresh bypasses
   the cache; `pull` still reads values (it writes them). Values never enter the cache, logs or state. Exact port shape
   decided in the ADR amendment (fingerprinting stays in Core).
- Done when: `azcfg ui` from a project folder opens that project's Browse without a click; a second `azcfg ui` reuses
  the host; CLI `pull` from the repo root writes the same files as the UI; a test counts Key Vault calls (second read of an
  unchanged view = list calls only); `CHANGELOG.md`, csproj version/notes, README (`azcfg ui [PATH]`), `docs/ui.md`.

---

## S10. Explicit secret actions on push (1.5.0)
Today (`ThreeWayDiff.SecretName`, `SyncService` push plan) a local secret without a known secret URI becomes
`CreateSecret` named after the key in the fallback vault: a renamed key creates a duplicate secret, and an existing name
gets a silent new version (`SetAsync`); the row shows neither vault nor secret name.

### Step 0 — contract (orchestrator)
ADR 0018 amendment (decisions 11–13): Core gives every secret change a `SecretAction` — `NewSecret` (the name does not
exist: `ExistsAsync`, properties only), `NewVersion` (the name exists: warning, never silent), `LinkExisting` (the local
value's fingerprint equals a known secret's from base/remote state: an App Configuration reference only, no Key Vault
write) — plus the target vault and secret name. A local key deleted + a new key with the same fingerprint is shown as a
rename pair (link for the new key; the delete stays explicit). A row can be switched between "create new" and "link to
existing" (the 1.1.1 name picker). Shared types merged first: `SecretAction` and its fields on the plan change.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S10a | Core + CLI | Classification in `SyncService` (fingerprint match, `ExistsAsync`, rename pair), `PlanView` text, additive `--json` fields (`secretAction`, `vault`, `secretName`) + JSON regression test |
| S10b | UI (Sync review) | Secret rows show the action + `vault/secret`, the *New version* warning, the "create new / link to existing" switch |

### Done when
- A renamed secret key plans as *Link to existing secret* (no Key Vault write, scenario test); an existing secret name
  plans as *New version* with a warning; a new name as *New secret* with `vault/secret` shown.
- `dotnet build` + `dotnet test`; `azcfg ui --demo` screen of the review rows; release PR 1.5.0.

---

## S11. JSON keys (1.6.0)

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
  unchanged; a new local array pushes as one JSON key; scenario test; `azcfg ui --demo` screen; release PR 1.6.0.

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
