# Owner decisions

Binding for every session; moved unchanged from `docs/development-plan.md` on 2026-12-23. New decisions are added at the end
with the next number. Where a decision differs from an ADR, the ADR wins.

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

**Owner decisions (2026-12-28), scope boundary, binding for S16 and later:**
36. **azcfg manages configuration in Azure.** The core is comparing and transferring between environments, editing, the reviewed plan, and
    showing where a value comes from. A new feature is accepted only if it makes a change between environments faster or safer.
37. **Local sync is frozen, not removed.** `pull`, `push` and the local targets, `local.settings.json` included, get fixes only.
38. **Not started:** class generation and code analysis (as decisions 25 and 35), schema validation of values, encryption of local secrets, running
    an app with injected values. The existing safety checks (secrets in tracked files, dead references) stay.
39. **Varlock is neither a dependency nor an export target.** It may be tried separately on one dev service. Replacing local sync with it, or an
    export to `.env.schema`, needs a new decision after that trial, including a start from Visual Studio or Rider.
40. **S16 removes from the UI what real tasks did not use** (with decision 33). The clumsiness is in the UI, so it is simplified there first.
