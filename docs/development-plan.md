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
| — | 1.6.1 | Two UI defects, Promote / Transfer entry point | done (release PR, see git) |
| S15 | 1.7.0 | Plan file: made by an agent, reviewed and completed by a person, checked for staleness, applied from the UI or the CLI (ADR 0024) | done (release PR, see git) |
| — | 1.7.x | Check on real Azure (continues the checkpoint of the map); fixes only | next |
| S16 | 1.8.0 | Simplify the UI from real use | scope decided after 1.7.x |

**Next action:** 1.7.x. **Order:** 1.7.x → S16. The owner keeps using the map meanwhile. Inside a session the agents run in
parallel on disjoint files. The known gaps after 1.4.0 are fixed only when the owner asks or a session touches that code anyway.
(When S16 is done, delete this file and its pointer in `CLAUDE.md`; what is left lives in `docs/backlog.md`.)

**Estimate:** S16 is estimated when its scope is known.

**Not committed** (contracts and drafts in `docs/backlog.md`): editing on the map, per-user service settings, copying a secret value
between vaults, MCP server, JSON keys, deletion journal. Each needs the owner's decision.

Decided and **not** in this plan: one read/write contract shared by local files and Azure; a Roslyn analysis of
configuration usage; code generation of options classes from JSON. Still not in the plan (earlier decisions): filtering the
JSON view or the File lens text; free-text editing of local files; platform keys of App Settings and deployment slots in the
key model; a file watcher; multi-root workspaces; convention profiles; scanning `launchSettings.json`. Manifest v2 / key
layout / team environments stay in `docs/backlog.md`. CLI contracts change only additively, except where S12 closes a data
loss (listed there).

**Owner decisions 1–35** are binding and live in `docs/owner-decisions.md`. S15 was built on 21–24 and 28–35.

## How to run a session (every session)
One session = one orchestrator run = one release. Use `/issue-orchestrator` with the session section below as the issue.
1. **Start:** `git fetch`; read this file, the docs listed under *Read first*, `docs/ui-components.md` before UI code.
2. **Integration branch:** `feature/<session>-<slug>` from `origin/master`. Everything of the run goes there.
3. **Step 0 — contract (orchestrator):** the ADR (or amendment) and the shared Core types the agents build on (records, enums, port
   signatures, `ProjectSession`/state members the UI agents share), TDD, committed and pushed to the integration branch, no PR yet.
4. **Agents (2–3, parallel worktrees):** one per agent row, each on its own branch from the integration branch → tests → code → commit.
   Agents do not push, open PRs or merge. They touch only their listed area; a needed change in another agent's area goes back to
   the orchestrator.
5. **Integration (orchestrator):** merge the agent branches into the integration branch, `dotnet build AzCfg.slnx` + `dotnet test
   AzCfg.slnx`, the session's scenario test (`/cli-scenario-test`), and `azcfg ui --demo` in the browser pane for UI changes (screens
   from *Done when*).
6. **Release bump:** `<Version>` + `<PackageReleaseNotes>` in `src/AzCfg.Cli/AzCfg.Cli.csproj`, `CHANGELOG.md`, README
   (user-visible usage), `docs/architecture.md` / `docs/ui-mvp-plan.md` sections the session changed.
7. **Hand-off:** update `docs/NOW.md`; in this file set the session to *done (PR #…)*, move **Next action** to the next session, delete
   the finished session's section (history is in git), note anything deferred under the next session's *Carried over*.
8. **One PR into `master`** with all of the above. The orchestrator waits for CI and gives the link. **Only the owner merges**; merging
   publishes to NuGet. The owner smokes the published package (same checklist shape as S0) before the next session starts.
9. **Clean up** after the merge: remove the run's worktrees and merged local branches.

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
In 1.7.x, in a real task: an agent with only the shipped skill reads the PR's code and answers "are all configuration
keys this change needs present in stage?", across every service the change touches. Record what was missing. If the CLI is enough,
the MCP server stays in the backlog; the remaining reason for it is a confirmation the agent cannot forge (ADR 0022).

---

## 1.7.x. Check on real Azure
No new features: the owner and an agent use 1.7.0 on real stores for real tasks; what breaks is fixed in patches. The checkpoint of decision 26
continues here.
- **The main question:** does "agent prepares, person completes" cover the main scenario, a change that goes from dev to stage? Record for every
  use: where the plan was made, where it was applied (UI, CLI, portal), what was missing.
- Not verified on real Azure since S12: an agent with only the installed skill ("which keys are missing in stage?", two services);
  pushes to disabled and shared secrets; `promote --changed --with-global`; the map on a real store, its time and its behaviour without access to
  `prod`.
- New in 1.7.0: a real concurrent change, the Key Vault limits of ADR 0024 D4 (`updatedOn` has a resolution of one second), the hidden prompt
  of `push --in` in a real terminal, comparing secret values without the permission in one vault.
- Known, older than 1.7.0: after a partial apply (412) the Sync basket drops the failed key instead of marking it, because the store reports
  `service:Key` and the basket holds `Key` (`PushView`, `Session.CompleteBasket`). The error message itself is right.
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
