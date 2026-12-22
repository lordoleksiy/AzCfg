# AzCfg — development plan

The only active plan. Decided with the owner on 2026-12-01 (S1–S4), extended 2026-12-03 (S5), 2026-12-04 (S6–S8) and
2026-12-12 (1.4.1). Re-planned 2026-12-21 around the environment map; **revised 2026-12-22** after an independent review and
the owner's remarks: data safety first, the map without a new storage model, fewer sessions. **Re-planned 2026-12-23** after the owner's
first use of 1.6.0: the agent with the skill was the strongest part, the UI felt overloaded and promote could not be found in it.
Goal: one place to see and change configuration **across services and environments** without opening the Azure portal —
also for services that are not cloned locally — where **an AI agent prepares a change, a person completes and approves it, and azcfg
applies it safely**. Competing with the portal in the number of editing features is not a goal.
Where this plan differs from an ADR, the ADR wins; each session's first step writes or amends the ADR it needs.

## State

| Session | Release | Theme | Status |
| --- | --- | --- | --- |
| S1–S8, 1.4.1 | 0.8.0–1.4.1 | Workspace and key grid, `appsettings*.json` values and layers, App Service remotes and migration, secrets on push, format-preserving writes, key model, File lens, Sync basket, `azcfg ui [PATH]`, Key Vault fingerprint cache | done (see git and `CHANGELOG.md`) |
| S12 | 1.4.2 | Data safety, one binding resolver, discoverable agent skill | done (release PR, see git) |
| S13 | 1.5.0 | Transfer between environments, explicit secret actions (former S10) | done (release PR, see git) |
| S14 | 1.6.0 | Environment map of all services, read-only; unreferenced secrets; launch shortcut | done (release PR, see git) |
| — | 1.6.1 | Two UI defects, Promote / Transfer entry point | not started |
| S15 | 1.7.0 | Plan file: made by an agent, reviewed and completed by a person, checked for staleness, applied from the UI or the CLI | not started |
| — | 1.7.x | Check on real Azure (continues the checkpoint of the map); fixes only | after S15 |
| S16 | 1.8.0 | Simplify the UI from real use | scope decided after 1.7.x |

**Next action:** 1.6.1, then S15. **Order:** 1.6.1 → S15 → 1.7.x → S16. The owner keeps using the map meanwhile. Inside a session the agents run in
parallel on disjoint files. The known gaps after 1.4.0 are fixed only when the owner asks or a session touches that code anyway.
(When S16 is done, delete this file and its pointer in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

**Estimate** in agent tasks of about 40 minutes (one task is one PR with tests): 1.6.1 ≈ 1, S15 ≈ 7–9.
A rough guess, not measured. S16 is estimated when its scope is known.

**Not committed** (contracts and drafts in `docs/backlog.md`): editing on the map, per-user service settings, copying a secret value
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

**Owner decisions (2026-12-21, revised 2026-12-22), binding from S12 on:**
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

**Owner decisions (2026-12-23), binding for S15 and later:**
28. **The agent prepares, the person completes, azcfg executes.** The agent analyses, builds the plan and marks unknown values; the person
    checks the diff, enters secrets and confirms; azcfg validates, applies and reports.
29. **A plan is bound to the state it was made from.** Apply never overwrites a newer state silently. This is part of a safe Apply in 1.7.0, not a
    later improvement.
30. **The plan file is a versioned contract** between CLI, UI, agents and later MCP, not the internal format of one command.
31. **The CLI stays a full interface.** Every plan can be made, checked and applied without the UI. This narrows decision 13: still no new
    commands, but the plan workflow is not UI-only.
32. **An unknown value is shown, never invented.** It is a row that needs input; no placeholder is written to Azure.
33. **S16 follows evidence.** The review workflow is checked in real use first; then duplicated functions are removed. Compare is not removed
    automatically: it is useful as a read-only view on its own.
34. **No MCP server now.** With a stable plan file it can later be a thin layer: read a diff, make a plan, hand it to the person, read the result.
35. **Code templates and generation are not part of azcfg's current plan** (as decision 25); an idea for a separate project.
Decisions 21, 22, 24 and 26 stay valid: pending edits in the UI are still drafts, and a plan file is how a prepared change is handed over, not a
second editing model; "editing on the map" is no longer the goal of S15 and is decided in S16.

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

## Owner experiment (no code) — release check by an agent
Before S15 if possible, else in 1.7.x, in a real task: an agent with only the shipped skill reads the PR's code and answers "are all configuration
keys this change needs present in stage?", across every service the change touches. Record what was missing. If the CLI is enough,
the MCP server stays in the backlog; the remaining reason for it is a confirmation the agent cannot forge (ADR 0022).

---

## 1.6.1. Two UI defects and an entry point for Promote
A small patch through `/feature` (no ADR, no agents), released before S15. Found on 2026-12-23 in `azcfg ui --demo`.
- **Compare filter hides equal keys.** `CompareView` decides "No keys match" by `KeyTreeModel.TotalCount`, which counts only *different* rows, so
  a filter that matches only equal keys (`Signing` → `Auth:Jwt:SigningKey`) shows nothing. Decide by the number of rows.
- **"Copy to stage" looks like it did nothing.** The draft bar shows only the environment selected in the header. In Compare it also shows the
  pending edits of the right side, with *Review*; the changed row shows the pending value.
- **Promote / Transfer** in the command palette (found by both words): asks for source and target when they are not known, then opens Compare on
  them. Read-only until something is copied, as today.
- **Skill correction.** `skills/azcfg/SKILL.md` promises that keys changed in Azure since the export are conflicts. That is not true for
  `promote --changed --in`: the base is read when the command runs. Until S15 the skill says to export again right before applying.

Done when: a bUnit test per defect; the promote path walked in the demo; release PR 1.6.1.

---

## S15. The agent prepares, the person completes (1.7.0)
Decisions 28–32. The agent analyses the configuration and writes a plan; the person reviews the diff, fills in what only they know and confirms;
azcfg checks the plan again, applies it and shows the result.

### Read first
ADR 0007, 0011, 0013, 0018 (B1–B5), 0022, 0023; `SyncPlan`, `Change`, `PushSource`, `PlanSelection`, `ApplyGuard`,
`SyncService.PlanPushAsync` / `ApplyAsync`, `AppConfigStore.ApplyAsync`, `SecretFingerprints`, `RunningHost`; `skills/azcfg/SKILL.md`.

### What is wrong today
- **A plan can be stale and nobody notices.** ETags protect only the moment between planning and writing inside one command.
  `promote --changed --in` exports its base when it runs (ADR 0018 B5): a key planned at 12:00, changed by someone at 12:10 and
  applied at 12:15 is overwritten silently.
- **A refused write can still change Key Vault.** `ApplyAsync` writes the secrets first and App Configuration after, so a stale
  ETag is found when the new secret version already exists.
- **A new version of a secret does not change the ETag** of the setting that references it (versionless URI), so an ETag alone does not
  prove that a secret is unchanged.
- **One unknown value fails the whole plan:** `{"@kv": name, "value": null}` throws at the first such key.
- `promote` and `edit` have no dry run. `plan --json` cannot be applied later: it masks values and holds local paths.
- Secrets are compared by name only, so an equal value in dev and stage, or stage pointing at the vault of dev, is not visible.

### Step 0 — contract (orchestrator): ADR 0024 "Plan file", amendments to ADR 0018 (B5), 0022 and 0023 (D3, D5)
**The file.** A versioned contract between CLI, UI, agents and later MCP; its own record in Core, not a serialized `SyncPlan`. Illustration, the
ADR fixes the names:

```json
{
  "version": 1,
  "createdAt": "2026-12-23T12:00:00Z",
  "service": "orders",
  "source": { "environment": "dev", "store": "https://appcs-shop-dev.azconfig.io" },
  "target": { "environment": "stage", "store": "https://appcs-shop-stage.azconfig.io", "label": null },
  "changes": [
    { "key": "Features:Experiments:Enabled", "scope": "service", "operation": "set", "value": "true",
      "expected": { "exists": false }, "status": "ready" },
    { "key": "Auth:Jwt:SigningKey", "scope": "service", "operation": "set", "sensitive": true, "value": null,
      "secretName": "orders--Auth--Jwt--SigningKey",
      "expected": { "exists": true, "etag": "…", "secretUpdatedOn": "2026-11-02T08:14:00Z" }, "status": "requiresInput" }
  ]
}
```

- `operation`: `set`, `delete`, `reference` (link to an existing secret, no Key Vault write). `status`: `ready`, `requiresInput`, `blocked`
  (with a `reason`: `stale`, `secretNotFound`, …), `noChange`. Enum values are camelCase, like every `--json` output.
- One file = one service and one target. A row is identified by scope **and** key (`PlanSelection` uses the key only today).
- `source` is absent for a plan made by `edit`. A transfer never contains a `delete`.
- **The file is input, not authority.** azcfg computes `status`, the secret action and the warnings again every time it reads the file.
  `sensitive` can only be raised: `false` on a secret-like key or on a Key Vault reference is ignored. Confirmations (`prod`, `global`, existing
  secrets) are never stored in the file.
- **No secret value in the file, ever:** a sensitive row has `value: null`, also when the source holds the secret as a plain value; a file with a
  value in a sensitive row is refused. A plain value can still be private, so docs say: do not commit plan files.
- An unknown `version` or an unknown field is an error (as `azcfg.json`). A change of meaning raises `version`. A JSON regression test guards it.
- The store and label of the target must match the person's profile; the same environment name on another store is refused.

**Stale plan detection.** `expected` is the state of the target when the plan was made.
- Before **any** write azcfg reads the target again and compares every selected row: existence, ETag, and for a secret also `UpdatedOn`. A difference
  makes the row `blocked` / `stale`. Nothing is merged or retried silently, and there is no flag to ignore it.
- App Configuration writes use the ETag from the file (`If-Match`; `If-None-Match` for a new key), so a change after the check is a 412, not an
  overwrite.
- If the target already holds the wanted plain value or reference, the row is `noChange`. Applying the same file twice is safe.
- A source that changed since is a warning, not a blocker: the row carries the value the person reviews.
- Known limits, written in the ADR. The write itself is not a transaction: a key changed *between* the check and the write fails alone (412) and is
  reported, the other rows stay applied, and a secret written just before may keep its new version. Key Vault has no conditional write, so the
  same small window stays for secrets. Without permission to list secrets their state is unknown and the existing `--overwrite-secrets`
  confirmation applies.
- In the UI a stale row shows the current value and *Plan again* for that row, which the person reviews anew.

**CLI (flags, no new command).** The CLI does the whole workflow without the UI:

| Step | Command |
| --- | --- |
| Make | `promote dev stage [--changed] [--with-global] [--key …] --plan [FILE]`, `edit --set/--unset/--secret … --plan [FILE]` |
| Check | `plan --in FILE [--json]`: status per row against Azure now, writes nothing; exit 1 unless every row is `ready` or `noChange` |
| Review and apply (person) | `ui --review FILE` |
| Apply (person or automation) | `push --in FILE [--key …]` |

- `push --in` checks all or nothing: one selected row that is not `ready` or `noChange` refuses the whole apply before any write, exit 1. `--key`
  narrows the selection. Interactively it asks for missing secret values with a hidden prompt; with `--json` or `--yes` it refuses, so
  automation uses `reference` rows.
- After the apply an agent learns the result with `plan --in FILE --json`: applied plain values and references are `noChange`. How an applied new
  secret value is reported, which cannot be compared without reading it, is decided in the ADR.
- `promote --in` (edited JSON) keeps working; with `--changed` or `--with-global` it warns that its base is read now and points to `--plan`.

**Review screen.** `ui --review FILE` opens the existing Apply review on the file (also in an already running host). Rows that need input come
first; the person types a value or links an existing secret; rows that are not ready cannot be selected and say why. Typed values stay
in memory and are never written back to the file.

**Changed keys are not preselected** in a transfer in the UI: values differ between environments on purpose. Missing keys are.

**Comparing secret values.** `diff dev stage --secret-values`, and *Compare secret values* in Compare:
- Only on an explicit request: it reads the secrets, needs that permission in both vaults and appears in the Key Vault logs. Building the map still
  never reads a secret.
- The answer per key is *same value*, *different value* or *could not read*, by fingerprint (`SecretFingerprints`). Never a value, length or fingerprint.
- "Same" is a hint, not a problem: some secrets are shared on purpose.
- Two environments that reference the same secret in the **same vault** are always marked; that needs no secret read.

**Replacing a plain value with a reference** warns that the plain value is no longer in the current configuration.

### Agents
| Agent | Area | Work |
| --- | --- | --- |
| S15a | Core + Infrastructure | Plan file record, reader and writer; `expected` and the stale check before any write; statuses; secret value comparison; same-vault mark |
| S15b | CLI + skill | `--plan`, `--in`, `--secret-values`, `ui --review`, hidden prompt; skill recipe "prepare a plan, hand it to the person"; README |
| S15c | UI | Review from a file with values to fill in, stale rows, transfer defaults, *Compare secret values* |

### Done when
- Scenario test of the 12:00 / 12:10 / 12:15 case, for a changed plain key, a new key that appeared meanwhile and a new secret version: refused, and
  **nothing** was written to App Configuration or Key Vault.
- A plan with two unknown secrets and three ready keys lists all five; `push --in` refuses it, `push --in --key` applies the ready ones; the UI
  completes the rest. Applying the file again changes nothing.
- The whole workflow passes in the CLI alone.
- Tampering tests: `status: "ready"`, `sensitive: false`, a secret value in the file, another store, an unknown version.
- Canary test: no secret value in the plan file, output, logs or state. Demo screens; release PR 1.7.0.

---

## 1.7.x. Check on real Azure
No new features: the owner and an agent use 1.7.0 on real stores for real tasks; what breaks is fixed in patches. The checkpoint of decision 26
continues here.
- **The main question:** does "agent prepares, person completes" cover the main scenario, a change that goes from dev to stage? Record for every
  use: where the plan was made, where it was applied (UI, CLI, portal), what was missing.
- Not verified on real Azure since S12: an agent with only the installed skill ("which keys are missing in stage?", two services);
  pushes to disabled and shared secrets; `promote --changed --with-global`; the map on a real store, its time and its behaviour without access to
  `prod`.
- New in 1.7.0: a real concurrent change, the Key Vault limits above, comparing secret values without the permission in one vault.
- Not verified: the launch shortcut after a restart of Windows, and on Linux and macOS.
- Two unrelated secrets with an equal value are linked by default on push (ADR 0018 B3); the plan shows it, the UI can switch the row.
- Owner, repository settings: protect `master`.

---

## S16. Simplify the UI from real use (1.8.0)
**Not a contract yet.** It is designed after 1.7.x from the notes above; the orchestrator does not start it before the owner confirms the scope.

What is known (demo, 1440×900): the project view shows about 89 controls, 34 of them in the side bar; environments are listed three times; the
`prod` column of the map does not fit; moving one key from dev to stage took 12 clicks (the shortest path in the code is 8).

- **Remove duplicated ways to do one thing, not the ability to see.** Compare stays as a read-only view. Candidates to merge: the places that start
  a write (Compare, Browse, Sync tabs), which should all lead to the one review of S15.
- Candidates to move: *Resources* to Settings; a side bar collapsed on the map.
- Candidate: editing on the map (the contract drafted for the former S15 is in `docs/backlog.md`), if 1.7.x shows that people start from the map.
- Target, to be confirmed: move one key in at most 5 clicks, change one value in at most 4. Azure portal is the reference for single edits, not a
  competitor in the number of editing features.
