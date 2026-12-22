# AzCfg — development plan (1.4.1 → safe data, transfer, environment map)

The only active plan. Decided with the owner on 2026-12-01 (S1–S4), extended 2026-12-03 (S5), 2026-12-04 (S6–S8) and
2026-12-12 (1.4.1). Re-planned 2026-12-21 around the environment map; **revised 2026-12-22** after an independent review and
the owner's remarks: data safety first, the map without a new storage model, fewer sessions.
Goal: one place to see and change configuration **across services and environments** without opening the Azure portal —
also for services that are not cloned locally — and an AI agent that finds azcfg and uses it safely through its skill.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Status |
| --- | --- | --- | --- |
| S1–S8, 1.4.1 | 0.8.0–1.4.1 | Workspace and key grid, `appsettings*.json` values and layers, App Service remotes and migration, secrets on push, format-preserving writes, key model, File lens, Sync basket, `azcfg ui [PATH]`, Key Vault fingerprint cache | done (see git and `CHANGELOG.md`) |
| S12 | 1.4.2 | Data safety, one binding resolver, discoverable agent skill | not started |
| S13 | 1.5.0 | Transfer between environments, explicit secret actions (former S10) | not started |
| S14 | 1.6.0 | Environment map of all services, read-only; unreferenced secrets; launch shortcut | not started |
| — | — | Checkpoint: one week of real use of the read-only map | after S14 |
| S15 | 1.7.0 | Edit on the map: several services at once, services without a local project | not started |

**Next action:** S12. **Order:** S12 → S13 → S14 → checkpoint → S15. Inside a session the agents run in parallel on
disjoint files. The known gaps after 1.4.0 are fixed only when the owner asks or a session touches that code anyway.
(When S15 is done, delete this file and its pointer in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

**Estimate** in agent tasks of about 40 minutes (one task is one PR with tests): S12 ≈ 6–7, S13 ≈ 4–5, S14 ≈ 6–8,
S15 ≈ 5–6; total ≈ 21–26 (was 30–37). Not measured; re-checked after S13.

**After S15, not committed** (contracts and drafts in `docs/backlog.md`): per-user service settings, copying a secret value
between vaults, MCP server, JSON keys, deletion journal. Each needs the owner's decision.

Decided and **not** in this plan: one read/write contract shared by local files and Azure; a Roslyn analysis of
configuration usage; code generation of options classes from JSON. Still not in the plan (earlier decisions): filtering the
JSON view or the File lens text; free-text editing of local files; platform keys of App Settings and deployment slots in the
key model; a file watcher; multi-root workspaces; convention profiles; scanning `launchSettings.json`. Manifest v2 / key
layout / team environments stay in `docs/backlog.md`. CLI contracts change only additively, except where S12 closes a data
loss (listed there).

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

**Owner decisions (2026-12-12), binding for 1.4.1 and later:**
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

**Owner decisions (2026-12-21, revised 2026-12-22), binding for S12–S15:**
17. **The map is a display, not a new engine.** `local`, `dev`, `stage` and `prod` look the same on the map, but Core keeps
    two write paths: local ↔ environment is the existing pull / push (3-way diff with the snapshot, conflicts, format-preserving
    patch); environment ↔ environment is the existing plan of edited JSON with a base (`PushSource.EditedJson(Json, BaseJson)`,
    2-way, etags). No common source/target interface over `ILocalTarget`, `IConfigStore` and `IRemoteConfigProvider`.
18. **The service is the unit of the map, not a new stored entity.** A service is its key prefix in the store; reading and
    editing it needs no local clone and no binding. `ProjectBinding` stays as it is; moving vaults and remotes out of it (per-user
    service settings) is deferred to the backlog until the map shows a need.
19. **One binding resolver.** Only Core finds and reads a project's binding (`BindingLookup` / `ProjectService`); every client
    calls it and never calls `IUserStateStore.LoadBindingAsync` by a path itself. A source-rules test enforces it.
20. **Local differs per service.** The `local` column is the effective local value from the configuration layers
    (`ConfigLayersService`), filled only for services with a bound project. An app that also reads App Configuration at runtime is
    not guessed from code; a mark for it is added only if the checkpoint shows the column misleads.
21. **Transfer between environments** works on selected keys or a key group and covers missing, changed and `global` keys. Every
    secret row names its action: *link to an existing secret* in the target vault (`{"@kv": name}`) or *create a new secret /
    version* with a value the person types. Copying a secret value between vaults is deferred.
22. **Changes are the drafts.** The pending changes of a service in an environment are its `RemoteDraft`; the map keeps several
    at once, one per service and environment. No new "changes" concept; the Sync basket gets no new features.
23. **Agents use the skill and `--json`.** The skill must be easy to find and complete in the README (S12), and everything the map
    reads has a `--json` form (S14). An agent never sees a secret value. The MCP server is decided after the owner experiment.
24. **Nothing is removed before the map replaces it**, and what a session replaces is removed in that same session (its ADR,
    tests and docs included). There is no separate clean-up session.
25. **Code analysis and class generation are not built now.** If the map later needs a "used in code" mark, the first version is
    a text search of key segments (extending `ProjectSourceProbe`), and "not found" is never shown as "unused".
26. **Checkpoint:** after S14 the owner uses the read-only map for about a week. Editing on the map stays the goal; if the map does
    not replace the Azure portal for daily reading, the design of S15 is changed before any code.
27. **Safety first (2026-12-22).** Known ways to lose local keys, write a secret as plain text, overwrite a Key Vault secret
    silently or drop setting metadata are fixed before new features.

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
- `azcfg ui --demo` ignores `PATH` and never reuses a running host.

---

## S12. Data safety, one resolver, agent skill (1.4.2)
The four defects below were reproduced on 1.4.1 with throwaway tests (in-memory fakes, not a real Azure store).

### Read first
ADR 0006, 0007, 0013 (G20), 0014 (project settings), 0016 amendment 1, 0018; `SyncService`, `UseCommand`, `PullCommandBase`,
`AppConfigStore.ToSetting`, `RunningHost`, `BindingLookup`, `ProjectService`; README *AI agents*, `skills/azcfg/SKILL.md`.

### Step 0 — contract (orchestrator): ADR 0018 amendment, ADR 0013 amendment
- **First pull never deletes silently.** The check moves from `use` and the UI into Core `PullAsync`: without a usable snapshot
  (first activation, after `config set project.service`, a missing snapshot file), local keys that the pull would remove or change
  block it with the key names and a new `PullBlockReason`. `pull --yes` / `--force` and the UI confirmation continue. **Behaviour change:**
  `pull --json` on such a project now returns a blocked result (exit 1) instead of overwriting; named in `CHANGELOG.md`.
- **No new plain secret from a shared target.** With one target for values and secrets (`local.settings.json`, the
  non-interactive binding) a new `SecretLikeKey` is planned as a Key Vault secret, as from a separate secrets target; keeping it
  plain is an explicit choice. Plain values under secret-like keys are `"***"` in plan output and `--json`.
- **An existing secret is never overwritten silently.** A new key whose secret name already exists in the vault gets a warning
  naming vault and secret, and needs an explicit confirmation (`--yes` alone is not enough). S13 replaces it with `SecretAction`.
- **Metadata survives an update.** `ConfigEntry` carries content type and tags; an update writes them back unchanged.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S12a | Core + Infrastructure | The four fixes with regression scenario tests; `host.json`, `fingerprint.key` and snapshots readable only by the user on Linux/macOS |
| S12b | Core + clients | One binding resolver (decision 19): `config get\|set\|list`, `ignore *`, `status --check`, `HealthService`, `ProjectSettingsService`, `WorkspaceService`, `RemoteService`; source-rules test; scenario test (bind in the UI layer, then the CLI sees it from the repository root) |
| S12c | Agent skill + docs | See below |

**S12c — a skill an agent can find and use.** The skill and a README section exist, but the section is near the end of the
README and the skill assumes one bound project.
- README: a short *Use it with an AI agent* block near the top (one install command, one example request) linking to the full
  section; the full section covers what an agent can do, install per agent, example requests, which permissions it needs, what it
  must never do, updating the skill together with the tool, and troubleshooting (not found, not signed in, not bound).
- `SKILL.md`: a description with the words people use (App Configuration, Key Vault, appsettings, user-secrets, connection string,
  compare environments, missing keys); recipes for a repository with **several services** (find the projects, `--project` per
  service, one plan per service) and for the new blocked `pull`.
- NuGet package description and tags mention the skill; `npx skills add` is verified in an empty folder with Claude Code and one
  more agent.
- A test checks that every command and flag named in `SKILL.md` exists in the CLI command tree.
- Correct stale docs: `docs/ui.md` *Compare* (between environments secrets compare by name, not by fingerprint), ADR 0014 *project
  settings* (the first-pull confirmation), the `AccessToken` summary (valid while the host runs, stored in `host.json`).

**Release safety (owner, repository settings):** protect `master`; pin the GitHub Actions of `publish-cli.yml` to commit SHAs.

### Done when
- Each defect has a test that fails on 1.4.1 and passes now; canary tests find no secret in plan or `--json`; an agent with only the
  installed skill answers "which keys are missing in stage?" for two services of one repository; release PR 1.4.2.

---

## S13. Transfer between environments, secret actions (1.5.0)

### Read first
ADR 0011, 0018, 0019; `ThreeWayDiff`, `SyncService.PlanPushAsync` (`ResolveReferenceAsync`), `ExportPromoteJsonAsync`, `PromoteCommand`,
`DraftService`, `CompareMatrix`, `CompareCopier`, `ApplyDialog`.

### Carried over from S10
A renamed key creates a duplicate secret today, and plans do not name the vault (CLI and UI show only the secret name).
Decisions 11–13 stand: every secret change has a `SecretAction` with its vault and secret name — `NewSecret` (the name does not
exist), `NewVersion` (it exists: warning, never silent), `LinkExisting` (fingerprint equals a known secret's: a reference only, no
Key Vault write). A local delete plus a new key with the same fingerprint is a rename pair; a row can switch between "create new"
and "link to existing".

### Step 0 — contract (orchestrator): ADR 0018 amendment "Secret actions and transfer"
- `SecretAction` in the plan; additive `--json` fields `secretAction`, `vault`, `secretName`.
- Transfer builds the target's edit JSON on top of its export (`BaseJson`) and uses the existing `PlanPushAsync` / `ApplyAsync`.
- CLI: `promote --changed` adds changed keys. `promote --global` keeps its meaning (write the keys into the global scope); taking the
  source's own `global` keys gets a new flag, named in the ADR.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S13a | Core + CLI | `SecretAction` classification, transfer of missing / changed / global keys, `promote` flags, `PlanView` text, JSON regression test, scenario dev → stage with every secret action, skill recipe |
| S13b | UI | Compare and Matrix: link a missing or different secret to an existing one, names from the target vault ([#110](https://github.com/lordoleksiy/AzCfg/issues/110)); a larger Apply review where single changes can be removed ([#94](https://github.com/lordoleksiy/AzCfg/issues/94)) |

### Done when
- A renamed secret key plans as *Link to existing secret*, an existing name as *New version* with a warning, a new name as *New
  secret*, all with `vault/secret`; dev → stage plans missing + changed + chosen global keys; no secret value in any plan, log or
  `--json` (canary test); issues #94 and #110 closed; release PR 1.5.0.

---

## S14. Environment map of all services, read-only (1.6.0)

### Read first
ADR 0010, 0016, 0017 D6, 0019, 0020; `CompareService.MissingKeysAsync` and `CompareMatrix` (today's one-service map),
`EnvironmentComparer`, `ConfigLayersService`, `AppConfigStore`, `ISecretStore.ListNamesAsync`; `KeyTreeGrid`; `docs/ui-components.md`.

### Step 0 — contract (orchestrator): ADR 0023 "Environment map"
- `EnvironmentMap` (Core): every service of the stores (prefixes) plus `global` × the profile's environments, plus `local` for
  services with a bound project. **A service needs no local clone and no binding.** A cell has the effective value (plain value, or
  secret name + vault), its origin (store and label, local file / layer) and its relation to the row (missing, same, different).
- **Secrets on the map compare by reference** (secret name), shown as "same reference", never as "same value". The map never reads a
  secret value, so it needs no secret-read permission for `prod`.
- Reads: one store read per environment for all services, Key Vault names once per vault. A store or vault without access shows as an
  unavailable column or vault; the rest of the map still works.
- **Unreferenced secrets:** per vault, the secret names that no App Configuration entry and no bound App Service references. Shown as
  "not referenced by App Configuration or bound apps", never "unused" (an app may read the vault directly). Names only.
- CLI: the same read model as `--json` through a flag of `diff` (no new command, ADR 0013), so an agent sees all services at once.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S14a | Core + Infrastructure + CLI | `EnvironmentMap` builder, all-services store read, unreferenced secrets, the `diff` flag, skill recipe, performance test on a seeded in-memory store (100 services × 3 environments) |
| S14b | UI | The map as the home screen, extending the Matrix: services as expandable groups, choose **one, several or all services**, filters (differences, missing, secrets, text), cell inspector, the *Unreferenced secrets* view; a service row opens its project tab when cloned. Replaces Compare › Matrix (decision 24) |
| S14c | Launch + demo | `azcfg ui --install-shortcut` (Start menu / desktop on Windows, application menu on Linux, an app launcher on macOS) that starts or reuses the UI, and removing it again; demo world for the map; `docs/ui.md` screens |

### Done when
- The demo shows services without a local project, differences across columns, two services side by side and unreferenced secrets;
  a test proves that building the map never calls `ISecretStore.GetAsync`; the shortcut opens the UI after a restart of Windows;
  release PR 1.6.0. Then the checkpoint (decision 26) and the owner experiment.

---

## Owner experiment (no code) — release check by an agent
During the checkpoint, in a real task: an agent with only the shipped skill reads the PR's code and answers "are all configuration
keys this change needs present in stage?", across every service the change touches. Record what was missing. If the CLI is enough,
the MCP server stays in the backlog; the remaining reason for it is a confirmation the agent cannot forge (ADR 0022).

---

## S15. Edit on the map (1.7.0)

### Read first
ADR 0011, 0018, 0019, 0023; `DraftService`, `RemoteDraft`, `SyncService.PlanPushAsync` / `ApplyAsync`; the checkpoint's notes.

### Step 0 — contract (orchestrator): ADR 0023 amendment "Editing"
- **Services without a local project are editable.** Reading, planning and applying take a service name; without a binding there is no
  snapshot to read or save, and the plan is 2-way against `BaseJson` with etags. The vault for a new secret is the most frequent one
  among the service's references, then among `global` ones, else it is chosen in the review (not remembered).
- **Several services at once.** Drafts are kept per service and environment; `global` keys have their own draft, so two services
  cannot change the same global key twice. The column header counts the pending changes of all services.
- **Apply** shows one review grouped by service, then applies one plan per service; the typed confirmation of a protected
  environment and the global confirmation are asked once per apply. A failure in one service is reported, does not stop or
  roll back the others, and its draft stays.
- An unreferenced secret can be linked to a key (a reference, no Key Vault write). Deleting secrets is out of scope.
- The `local` column is edited through the existing local edit, and only for services with a bound project.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S15a | Core + application layer | Service-name overloads of read / plan / apply, drafts per service and environment, multi-service apply with a result per service, scenario tests (service without a clone; two services, one failing with 412) |
| S15b | UI | Cell edit, "Transfer to…" on a selection across services with the secret action picker (S13), column counter, grouped review, linking an unreferenced secret |

### Done when
- In the demo: a key of a service that is not cloned is edited and applied; one apply changes two services; a changed key in one of
  them (412) leaves the other applied and is reported; `prod` asks for its name once; canary test; release PR 1.7.0.
