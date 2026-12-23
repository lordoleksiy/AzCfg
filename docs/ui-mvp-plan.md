# AzCfg UI — reference (product, UX, architecture, contracts)

**Status (2026-12-01):** the UI MVP is implemented and shipped in the `azcfg` tool (`azcfg ui`, 0.6.0; share with team,
0.7.0). The task list, waves and orchestrator protocol were removed — history is in git and `CHANGELOG.md`; the
integration/polish tasks Q1/Q2 were dropped. Later UI work (0.8.0–1.4.0) is recorded in the FR sections below and in
`docs/development-plan.md` (S1–S8 done; S9 postponed).

This file is now a reference for changing the UI. Section numbers are kept because ADR 0010/0011 cite them (§5, §5.3,
§7.1); §0, §3, §8, §10, §11, §14 no longer exist. Notation: `G*` — gaps (§4), `AD-*` — architecture decisions (§5),
`FR-*` — requirements (§1.3); task ids (F1, C1, S2, …) in the text name the task that introduced a type.
Where this file differs from the code or an ADR, the code/ADR wins.

---

## 1. Product and scope

### 1.1 Product
**AzCfg UI** is a local developer workspace on top of `AzCfg.Core`/`AzCfg.Infrastructure`: open a folder with .NET
projects, bind a project to a service in Azure App Configuration, browse an environment's configuration, compare it
(local ↔ Azure, environment ↔ environment), edit it and synchronise local files with Azure with a preview.

Model: **Project → Environment → Sources**.

| Level | What | Where from |
| --- | --- | --- |
| Project | `.csproj` + `ProjectBinding` (service, targets, vault per env, active env, ignore) | `IWorkspaceScanner`, `IProjectService`, `projects.json` |
| Environment | `ConfigEnvironment(Name, StoreEndpoint, Label, IsProtected, WriteLabel)`; mode `UserProfile.Mode` (ADR 0008) | `profile.json` (one per user) |
| Sources | local targets (user-secrets, `appsettings.local.json`), App Configuration store, Key Vaults of KV references | `ILocalTarget`, `IConfigStore`, `ISecretStore` |

App Configuration and Key Vault are one source per environment: a secret exists in the UI only as a KV reference;
the vault comes from the reference URI (ADR 0005). There is no "browse a whole Key Vault" view.

### 1.2 Goals and non-goals
**Goals:** every CLI scenario (`init`, `pull`, `use`, `plan`, `push`, `edit`, `ignore`, `config`) available in the UI
without the CLI; tree + JSON view; compare; selective sync; conflicts; secrets never reach the browser before an
explicit Reveal; protected environments read-only by default; demo mode without Azure.

**Non-goals (MVP):** a separate promote flow (Compare "copy to ‹env›" covers it, UX2; since 1.6.1 the palette has an entry point to it), environment rename,
raw editing of local files in the UI, creating Key Vaults, vault ranking, light theme, remote/multi-user access,
browser E2E (Playwright), a separate UI package or installer (the UI ships inside the `azcfg` tool as `azcfg ui` —
X1), cross-process lock CLI ↔ UI.

### 1.3 Functional requirements
**[MVP]** is part of the DoD; **[S]** — stretch.

Workspace
- FR-W1 [MVP] Open folder: server-side folder browser (AD-1), path input with completion, recent and pinned folders.
- FR-W2 [MVP] Scan `.sln`, `.slnx`, `.csproj` (G2): tree Solution → Project → config files; projects outside any
  solution under "Projects"; a project in several solutions under each; libraries/test projects dimmed (no targets).
- FR-W3 [MVP] Config files shown: `appsettings.json`, `appsettings.{Env}.json`, `appsettings.local.json`, user-secrets,
  `local.settings.json` (read-only until UX3 makes it a target, CLI 0.6.0); badges "values"/"secrets" on bound targets.
- FR-W4 [MVP] Project status: unbound / bound (service, active env); change counters once a view is loaded.
- FR-W5 [MVP] Bind / re-bind wizard: service (candidates, confident one preselected, free text), values target,
  secrets target (only `IsSafeForSecrets`, disabled ones with the reason); re-bind keeps vaults and ignore
  patterns; a new service clears the active env and snapshots, as `config set project.service` (G5, G19, M1).
  0.9.0 (ADR 0017 D1, D7): the recommended targets for the project kind (`TargetConventions`) are preselected with a
  one-line reason and "recommended" tags; `appsettings.json` is offered for values only and never appears in the
  secrets list (even if a target reports it safe); Functions projects are not offered `appsettings.json`.
- FR-W6 [MVP] Recent folders: remove (bindings untouched), pin.
- FR-W7 [MVP] Share the binding with the team: write `azcfg.json` (`project.shared`), "shared" badge; a project with a
  manifest opens bound without the wizard (UX3, ADR 0012 amendment 2).

Environments
- FR-E1 [MVP] First-run wizard: mode (one store per environment / one store + labels), discovery candidates, names,
  `IsProtected` (default from `IsProtectedByName`), labels in label mode (offered from the store), manual endpoint.
- FR-E2 [MVP] Settings: add/remove environments, edit endpoint/label/protected, default label, `gitignoreLocalFiles`;
  no rename (G15).
- FR-E3 [MVP] Kind and colour (Development/Staging/Production/Custom), derived (`EnvironmentRules.KindOf`).
- FR-E4 [MVP] *Select* an environment to view (no side effects) vs *Make active* (= `azcfg use`, writes local files).
- FR-E5 [MVP] Vault for new secrets per environment (`VaultByEnvironment`).
- FR-E6 [MVP] Status: account; per environment Connected / Checking / Auth required / Forbidden / Unreachable.

Browse
- FR-B1 [MVP] Key tree-grid (segments by `:`): Key / Local / Azure·env / Status; branch counters; virtualised.
- FR-B2 [MVP] Search (key + plain values, never secret values) and filters (changed, secrets, ignored, scope).
- FR-B3 [MVP] Inspector: key, scope (+ "overrides global" with the global value), label, type, local value + source
  target + `//@global` marker, remote value or KV reference (vault host, secret name), status, warnings, Reveal (30 s).
- FR-B4 [MVP] Azure edits go into the environment's draft: edit value, add key (service; global with confirmation),
  delete, set secret value, move to Key Vault, revert; draft bar with the count → Review.
- FR-B5 [MVP] Local edits: set/remove a local value, toggle the `//@global` marker, ignore locally / stop ignoring.
- FR-B6 [MVP] Tree | File | JSON: Azure JSON = the draft in Monaco (editable, schema, diagnostics); File = the File lens
  (ADR 0021 D1: the real text of one project file, read-only, gutter marks, secrets `***` server-side) — it replaced the
  synthesized Local JSON in 1.4.0.
- FR-B7 [MVP] Non-active environment → remote-only view + "Make active" bar.

Compare
- FR-C1 [MVP] Sides: Local or any environment on each side; default Local ↔ active env; swap.
- FR-C2 [MVP] Grid Key / Left / Right / Result (same, different, only left, only right); "differences only" (default);
  counts.
- FR-C3 [MVP] JSON diff (Monaco diff editor) of both sides; secrets as references (Azure) or `***` (local).
- FR-C4 [MVP] Secrets compared without exposing values: local ↔ Azure by fingerprint, Azure ↔ Azure by secret name.
- FR-C5 [MVP] "Copy to <right env>" for plain values (adds to the right environment's draft) — UX2.
- FR-C6 Consistency matrix: removed in 1.6.0, replaced by the environment map (ADR 0023).

Health
- FR-H1 [MVP] Problems panel: the `status --check` report (sign-in, access, unsafe targets, dead references, missing
  keys, binding mismatch, manifest, secret-like keys in tracked files) with actions — UX1. 0.9.0: an **Info** group
  with its own count (`TargetNotConventional`) next to Errors / Warnings; `TargetNotConventional` and
  `LocalTargetNotLoaded` offer "Rebind…" (opens the bind wizard).

Sync
- FR-S1 [MVP] Push local files → **active** env: conflicts, changes with checkboxes, warnings; "Include deletions"
  (default off = upsert).
- FR-S2 [MVP] Pending edits (draft) → selected env: same list and apply.
- FR-S3 [MVP] Pull active env → local: incoming changes with checkboxes; Pull selected / Pull all (blocked handling).
- FR-S4 [MVP] Conflicts: base/local/remote; Keep local / Keep remote; a conflict blocks only its own key.
- FR-S5 [MVP] Apply: summary; protected → typed name; touches global → checkbox; requires vault → vault picker;
  failures (412) → "Refresh plan".
- FR-S6 [MVP] Make active: first-pull overwrite warning (G20), blocked → Push first / Discard local changes / Cancel;
  protected → warning that its secrets will be written locally.
- FR-S8 Basket (ADR 0021 D3): per environment and lane (Push, Edits, Pull), keys only, session lifetime; the review
  preselects the basket's keys, "N more outside the basket [Add]", keys no longer changed, Remove (no change) vs Discard
  (undo), two-lane warning, applied keys leave and failed (412) keys stay marked; an empty basket = all changes selected.
- FR-S7 [MVP] Sync summary (⇡ local, ⇣ remote, ! conflicts) in the project header and the status bar.

Security, protected environments
- FR-X1 [MVP] Protected env read-only until "Unlock editing" (per browser tab, per env); red top border, lock,
  PROTECTED badge.
- FR-X2 [MVP] Secret values never rendered before Reveal; auto-hide after 30 s, on tab change and on dispose.
- FR-X3 [MVP] Loopback host with a one-time token (AD-1).

General
- FR-U1 [MVP] Dark theme. FR-U2 [MVP] Tabs keep state. FR-U3 [MVP] Command palette, quick open, keyboard (§2.10).
- FR-U4 [MVP] Notifications, loading/empty/error states (§2.9). FR-U5 [MVP] Responsive (§2.11).
- FR-U6 [MVP] `--demo` mode on in-memory Azure, never touching real Azure or real user state (DH).

---

## 2. UX specification

### 2.1 Principles
- **Dark-first developer workspace**, visual language of VS Code, Postman and Infisical. Fluent 2 dark theme as the
  base, brand/accent `#5B9DFF`.
- **Compact and information-dense:** 28 px rows, 13 px UI text, monospace keys/values, small (24 px) controls. No
  cards, no hero blocks, no illustrations, no oversized buttons; an empty state is one line of text + one action.
- **Three modes, no screen hopping:** Browse / Compare / Sync live in one project tab and switch in place (`Alt+1/2/3`)
  keeping the environment, filter and selected key. An operation never navigates away from the project.
- **Context always visible:** environment colour pills, sync summary in the tab header and status bar, inspector on
  the right always describing the selected key.
- **Non-intrusive notifications:** results → toast; view-blocking errors → inline message bar with Retry; long
  operations → status bar.
- **Visible safety:** secrets masked with a key icon; protected environment framed red with a lock; destructive actions
  confirmed; production apply needs the typed name.
- **Keyboard-first:** command palette, quick open, shortcuts for modes and main actions.

### 2.2 Workbench layout
```
┌────┬──────────────────────┬──────────────────────────────────────────────────────────────────────────────────┐
│ ▣  │ EXPLORER             │ [⌂ Welcome] [◆ Orders.Api ●] [⚙ Settings]                                         │
│ ⌕  │ ▾ WORKSPACE · Shop   ├──────────────────────────────────────────────────────────────────────────────────┤
│ ⚙  │  ▾ ◫ Shop.slnx       │ ◆ Orders.Api · orders   (dev ●)(stage)(prod 🔒)   [Browse│Compare│Sync 4]  ⇡2 ⇣1 !1 ⟳ │
│    │   ▾ ◆ Orders.Api dev │ ⌕ filter keys…   ☐ changed ☐ secrets ☐ ignored  scope ▾        [Tree│JSON]  ＋     │
│    │      appsettings.json│ ┌──────────────────────────────────────────────────────┬───────────────────────┐ │
│    │      appsettings.lo… │ │ KEY                    LOCAL          AZURE · dev  ST │ ConnectionStrings:Db  │ │
│    │      user-secrets 🔑 │ │ ▾ ConnectionStrings                                1M │ ● modified locally    │ │
│    │   ▸ ◆ Billing.Worker │ │     Db                 🔑 ••••••      🔑 orders-db  M │ scope service · no lbl│ │
│    │   ▸ ◇ Shop.Contracts │ │ ▾ Logging:LogLevel                                 1⇣ │ LOCAL  🔑 •••••• 👁    │ │
│    │ ▾ ENVIRONMENTS       │ │     Default            Information    Warning      ⇣ │   user-secrets        │ │
│    │  ● dev   connected   │ │ ▸ Features                                       2 ● │ AZURE  🔑 kv-shop-dev  │ │
│    │  ● stage connected   │ │     Payments:Enabled   true           false        ! │   /orders-db  👁       │ │
│    │  🔒 prod  sign in    │ │                                                      │ [Edit] [Set secret]   │ │
│    │ ▾ RESOURCES          │ │                                                      │ [Revert] [Delete]     │ │
│    │  dev  appcs-shop-dev │ └──────────────────────────────────────────────────────┴───────────────────────┘ │
│    │       kv-shop-dev    │ ▌ 3 pending edits to dev        [Discard]  [Review ▸]                              │
├────┴──────────────────────┴──────────────────────────────────────────────────────────────────────────────────┤
│ 👤 dev@contoso.com ● │ Orders.Api · dev ⇡2 ⇣1 !1 │ ⟳ Reading dev…                       │ DEMO │   Ctrl+K   │
└───────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Sizes: activity bar 48 px; sidebar 280 px (resizable 200–480, `Ctrl+B`); inspector 340 px (resizable 260–560,
`Alt+I`); tab strip 32 px; project header 36 px; toolbar 32 px; rows 28 px; status bar 24 px.

### 2.3 Sidebar (one Explorer view with collapsible sections, VS Code style)
- **WORKSPACE** — header: folder name + Open folder, Refresh, Collapse all. Tree Solution → Project → config files;
  loose projects under "Projects". Project row: icon (application ◆, library/test ◇ dimmed), name, on the right the
  active-env pill (bound) or muted "unbound", counters ⇡⇣! when known. Click opens/activates the project tab. Context
  menu: Open, Bind… / Binding settings…, Make ‹env› active ▸, Copy path. Config file rows: the bound values/secrets
  target files are highlighted (accent text + `values`/`secrets` badge) and a click opens the project tab in Browse
  limited to that file (`ProjectSession.SourceFilter`); the `azcfg.json` that applies to the project (project folder up
  to the git root, may be an ancestor) has its own row ("· shared" when shared; informational); context: Copy path.
  0.9.0: every other config file row is clickable too — `appsettings.json` when it is not a target and
  `appsettings.{Env}.json` open Browse with a **Layers** filter (`ProjectSession.LayerFilter`, exclusive with
  `SourceFilter`) and switch the runtime environment to the one that loads the file; an unbound project opens the bind
  wizard first.
- **Filter (0.8.0):** a filter box under the WORKSPACE header (palette "Filter projects"; case-insensitive substring on
  project and solution names; matching projects keep their solution parent; `Esc` clears) and toggle chips **Apps**
  (hide libraries/tests, `ProjectInfo.IsLibrary`) · **Bound** · **Shared**. Saved per workspace root in
  `<UiStatePaths.Root>/ui/layout.json`. No match → "No projects match ‘x’ [Clear]".
- **ENVIRONMENTS** — row per environment: colour dot by kind, name, detail (store host, or label in label mode),
  connection state; protected → lock. Click selects that environment in the active project tab. Context: Check
  connection, Copy endpoint, Make active (for the active project). Header action: Manage → Settings tab.
- **RESOURCES** — per environment: App Configuration store host and the Key Vault for new secrets of the selected
  project ("not set — Choose…"); "Discover in Azure…" lists stores and vaults from Resource Graph with Copy buttons.
- Activity bar: Explorer, Search (opens the palette), Settings; account avatar at the bottom.

### 2.4 Project tab
- **Header:** project name · service; environment pills (all environments; `●` marks the *active* one = reflected in
  local files; the *selected* one is highlighted); mode switch Browse │ Compare │ Sync (Sync shows the number of
  pending items); summary ⇡ local changes ⇣ remote changes ! conflicts (selected env when it is active);
  Refresh (`Alt+R`); lock button for protected envs; overflow: Binding settings, Make ‹env› active.
- **Remote picker (1.0.0, ADR 0014 amendment 3):** when the project has App Service / Function App remotes, a picker
  *App Configuration* · *App settings of ‹app›* (`ProjectSession.SelectedRemote`; remotes not bound for the selected env
  are disabled, an unbound selection falls back to App Configuration). Overflow: "Add App Service / Function App…".
- **Selected ≠ active:** info bar "Viewing stage — remote only. Local files reflect dev. [Make stage active]".
- **Protected env:** 2 px top border `--az-env-prod` around the body; header "PROTECTED · read-only [Unlock editing]";
  after unlock "Editing unlocked [Lock]". Unlock lasts for this browser tab only.
- **Body** = the mode view. Each mode renders its own inspector content in the same right pane (same width, same
  `Alt+I` toggle); the selected key is shared across modes.
- **Draft bar** (bottom; only when the selected env has pending edits): "N pending edits to ‹env› [Discard] [Review ▸]";
  Review switches to Sync › Pending edits. In Compare a second bar shows the edits of the right side when it is another environment; its
  Review also selects that environment (1.6.1).
- **Tab:** title = project name; dirty dot when any environment of the project has pending edits; closing a dirty tab
  asks "Discard N pending edits?".

### 2.5 Browse mode
- **Toolbar:** search (`Ctrl+F`; key and plain values, highlights matches), toggles Changed / Secrets / Ignored, scope
  (All / Service / Global), **Source** (All / each bound target; an active source shows as a removable chip; survives
  mode switches), Tree │ JSON, expand/collapse all, Add key (`+`).
- **Columns:** Key (tree indent, monospace) │ Local (value or mask; source icon user-secrets/appsettings.local; `global`
  badge for `//@global`) │ Azure · ‹env› (value or KV reference `kv-host/secret-name`) │ Status (A/M/D local in diff
  colours, ⇣ remote change, ! conflict, `ignored` muted, accent dot = pending draft edit). Branch rows show aggregate
  counts. Remote-only: Local and Status columns hidden (draft dots stay). Optional **Source** column (file name of the
  local value), off by default.
- **Column layout (0.8.0, also Compare's pairwise grid):** drag the header handle to resize (double-click resets; min
  Key 160 px, others 80 px; wider than the pane → horizontal scroll); right-click the header for a column chooser (Key
  always visible). Widths and visibility are saved per grid (`browse`, `browse-remote`, `compare`) in `ui/layout.json`,
  together with the sidebar/inspector widths. Columns named after an environment are saved under a stable key
  (`Azure`, `Left`, `Right`).
- **Interactions:** click selects (inspector); double-click on the Azure cell or `F2` → inline edit (plain) into the
  draft; `Del` → delete into the draft; context menu: Edit value, Set secret value…, Move to Key Vault, Revert, Delete,
  Copy key, Copy value (plain), Ignore locally / Stop ignoring, Mark as global / service (local marker), Compare across
  environments (→ Compare with this key selected).
- **JSON view:** the draft edit JSON in Monaco (schema + diagnostics; read-only while protected and locked); edits update
  the draft after 250 ms; invalid JSON keeps the last valid draft and shows diagnostics.
- **File view (ADR 0021 D1):** file picker (bound targets + included files), read-only Monaco with glyph marks from the key
  model, click → select the key, Open in IDE, Add to push / Add to pull through `IBasketFlow`.
- **Inspector:** key path (copy), status chip, scope (+ "overrides global: ‹value›"), label, warnings for the key
  (duplicate labels, label override); Local section (value masked + Reveal, source target, global marker toggle,
  Edit / Remove); Azure section (value or KV ref with vault host and secret name, Reveal, Edit / Set secret value /
  Move to Key Vault / Delete); Draft section when pending (before → after, Revert).
- **Layers section (0.9.0, ADR 0017 D6):** the ordered runtime sources of the selected key from
  `IConfigLayersService` — `appsettings.json` → `appsettings.{Runtime}.json` → user-secrets (Development only) → bound
  targets — each value or mask, the winner marked, bound files tagged; Azure (last-pull snapshot, no network) as a
  reference row with its relation (same / differs / missing locally / missing in Azure), never the winner. The runtime
  picker in the section header (`Development` / `Staging` / `Production` + the project's `appsettings.{Env}.json` names;
  `ProjectSession.RuntimeEnvironment`, default `Development`, never from `launchSettings.json`). Secrets only as the mask.
- **Layers filter (0.9.0):** with `LayerFilter` set, rows are limited to that file's keys, keys only the file has (e.g.
  `AllowedHosts`) are added, the file's values show in their own column; a chip clears it.

### 2.5a Environment map (1.6.0, ADR 0023)
The home tab when environments are set up. Columns `local` + every environment, services as expandable groups (`global` first), a multi-select
of services, combinable filters (Differences, Missing, Secrets, text), a cell inspector and the *Unreferenced secrets* view, loaded on demand.
Secrets show their name and "same reference", never a value or "unused". Read-only: *Open project* leads to where a change is made.

### 2.6 Compare mode
- **Toolbar:** Left [Local │ dev │ stage │ prod ▾] ⇄ Right [… ▾], swap; default Local ⇄ selected env when it is
  active, else active env ⇄ selected env; "Differences only" (on); search; Tree │ JSON diff.
- **Grid:** Key │ Left │ Right │ Result (`=` muted, `≠` warning colour, `←` only left, `→` only right). Toolbar counts:
  "12 different · 3 only left · 1 only right".
- **Secrets:** local ↔ Azure by fingerprint ("same secret value" / "different secret value"); Azure ↔ Azure by
  reference name ("values not compared"). Ignored keys are excluded (count shown as a hint).
- **JSON diff:** read-only Monaco diff editor of `LeftJson` / `RightJson`.
- **Inspector:** both values side by side with scope/label/vault; Open in Browse; [S] Copy to ‹right env›.
- **Pending edits (1.6.1):** the Right column and the inspector show the pending value of the right environment's draft next to the Azure value
  (a secret as the mask). The Result column still compares what is in Azure.
- **Promote / Transfer (1.6.1):** palette command `compare.promote` for the project of the active tab, else the selected one. Asks for source and
  target (default: active env → selected env, else the next one), or reuses the pair the project already compares when run outside Compare;
  then opens Compare on them. Without a bound project a toast says how to open one.
- **Link existing (1.5.0):** a missing or different secret (inspector) can be linked to a secret of the target vault; names only,
  the source's name is preselected when the target vault has it. A name the vault does not list is refused in the panel; when the
  vault cannot be listed, any name can be typed and Core checks it in the plan. The link is a pending edit.
- Loading local ↔ Azure fingerprints remote secrets: indeterminate progress "Reading secrets…".
- **Remotes (1.0.0):** side pickers also list `env@remote` for every remote bound for that env (name = `DisplayName`);
  "Copy to ‹right›" is disabled when the right side is an app. Preset `CompareLeft/Right` (from Migrate or Problems) win
  over the defaults. Browse on an app is remote-only and read-only (no edit, draft or JSON edit).

### 2.7 Sync mode
- **Sub-views:** Push (Local → ‹active›) · Pull (‹active› → Local) · Pending edits (→ ‹selected›, only when a draft
  exists). When the selected env is not active, Push/Pull are disabled with "Make ‹env› active to sync local files".
- **Groups:** Conflicts first (not selectable; base / local / remote mini-table; [Keep local] [Keep remote]); Changes
  (checkbox per row + select all; Kind Add/Update/Delete/Secret, Key, before → after (plain), scope badge); Warnings
  (DeleteSkipped, LabelOverride, DuplicateLabels).
- **Push:** "Include deletions" toggle (off). **Pull:** incoming remote changes (selectable) + "local changes Pull all
  would overwrite" (info).
- **Inspector:** the selected row; small Monaco diff for plain before/after; secret rows show only "secret value will be
  set/changed".
- **Footer (sticky):** "3 of 5 changes · 1 secret · touches global" + primary action: Apply to ‹env› (`Ctrl+Enter`) /
  Pull selected (+ secondary Pull all…) / Apply edits to ‹env›. When disabled, a tooltip lists the reasons (nothing
  selected, vault required → "Choose vault…", confirmation needed). When the plan `RequiresVaultChoice`, the vault picker
  is shown above the list first.
- **Apply dialog (1.5.0: up to 960 px):** one row per change with scope, value and secret action (`vault/secret`); ✕ removes a row from
  this apply, Restore brings it back; removed rows stay pending. A partial apply of a draft keeps the rest of the draft. Protected → "Type ‘prod’ to confirm" (button enabled only on a case-insensitive
  match, Enter does not submit); touches global → checkbox "I understand this changes global keys shared by all
  services". Result: toast "Applied 3 changes to dev" or message bar "1 change failed: ‹key› changed in Azure (412)
  [Refresh plan]".
- After any write: the project's views are invalidated and the current sub-view re-previews.
- **Migrate (1.0.0, ADR 0014 amendment 3):** sub-view "Migrate (App Settings → ‹env›)", only when the project has remotes;
  any selected env. `IMigrationWorkflowService.LoadAsync` over the workspace's bindings, rows of this project's remotes in
  groups Move to ‹service› · Global candidates · Keep · Already in App Configuration · Drift, the fixed Keep hint on top.
  Checkboxes on Move/Global rows → "Copy to App Configuration" (one preview per remote and scope, global with the global
  confirmation); row actions Mark Keep (Move/Global/Drift) and Compare (Drift). Secondary "Remove migrated from App
  Settings…" (enabled with Already-there rows) → step 2 preview, apply dialog titled "App Settings of ‹remote› (‹env›)"
  with the restart warning; protected → typed name. Secrets only by secret name. Problems: MigrationCandidate → Review
  migration, RemoteDrift → Compare.

### 2.8 Key flows
1. **First run (no profile):** Welcome tab shows a 3-step checklist (rows, not cards): ① Azure sign-in (state; "Click Retry
   to sign in") ② Set up environments [Set up…] ③ Open a folder [Open…]. Environment wizard
   (`FluentWizard`): mode → discovered stores table (name guessed, protected guessed, label options in label mode, Add
   manually) → review → Save.
2. **Open folder:** dialog with path input (completion), folder list (".NET" marker on folders with
   `.sln/.slnx/.csproj`), recent and pinned → background scan → tree.
3. **Bind:** click an unbound project → Bind wizard → after Bind "Pull ‹env› now?" → Make active flow.
4. **Make active** (= `azcfg use`): no active env and local targets have keys → confirm "N local keys will be replaced
   by ‹env›"; protected → warning "Secrets of ‹env› will be written to local files"; pull → blocked → dialog listing the
   local changes: [Push first] (opens Sync › Push) / [Discard local changes] (danger, force) / [Cancel].
5. **Edit in Azure:** Browse → edit (draft bar counts) → Review → resolve conflicts if Azure changed meanwhile → Apply.
6. **Push local changes:** edit files in the IDE or via the inspector → Sync › Push → select → Apply.
7. **Pull:** Sync › Pull → select → Pull selected.
8. **Conflict:** Keep remote (pulls that key) / Keep local (accepts Azure as the base; the key becomes an Update).
9. **Protected:** Unlock editing (confirm) → edit → Apply → typed confirmation.
10. **Compare dev ↔ stage:** Compare → pick sides → differences only → inspect.

### 2.9 Notifications, status, errors, states
- **Toasts** (`INotificationService`): success/info 5 s, warning 8 s, error until closed; at most 3 visible.
- **Message bars** (`FluentMessageBar`) inline for view-blocking errors with [Retry] and [Copy details] (exception type
  + message — Core never puts values into messages). Auth required → workbench-level bar "Azure sign-in required: click Retry and sign in
  in the browser window that opens".
- **Status bar:** account (state dot) │ selected project sync summary (click → Sync) │ running operation (spinner +
  title; click → popover with the last 20 outcomes) │ DEMO badge │ `Ctrl+K` hint.
- **Loading:** skeleton rows in grids, spinner inside buttons, indeterminate progress bar under the project header.
- **Empty (one line + one action):** "Open a folder to start", "Set up environments", "Bind this project to a
  service", "No keys for ‘orders’ in dev", "No differences", "Nothing to push", "Nothing to pull".

### 2.10 Keyboard
Never bind browser-reserved combinations (`Ctrl+W/T/N/Tab`, `Ctrl+Shift+T/N/W`, `F5`, `Ctrl+R`, `Ctrl+L`, `Alt+F4`) — G31.

| Keys | Command id | Action |
| --- | --- | --- |
| `Ctrl+K`, `Ctrl+Shift+P` | `workbench.palette` | Command palette (`>` commands, `#` projects, `@` keys, `env:` environments) |
| `Ctrl+P` | `workbench.quickOpen` | Go to project / key |
| `Ctrl+B` / `Alt+I` | `workbench.toggleSidebar` / `workbench.toggleInspector` | Toggle panes |
| `Alt+W` / `Alt+PageDown` / `Alt+PageUp` | `workbench.closeTab` / `workbench.nextTab` / `workbench.prevTab` | Tabs |
| `Alt+1` / `Alt+2` / `Alt+3` | `project.mode.browse` / `.compare` / `.sync` | Modes (Linux browsers that keep `Alt+1…8` for tab switching: use the mode switch or the palette) |
| `Alt+R` | `project.refresh` | Reload the current mode |
| `Ctrl+F` | `browse.find` | Focus search |
| `F2` / `Del` / `Alt+N` | `browse.edit` / `browse.delete` / `browse.addKey` | Edit selected / delete / add key |
| `Ctrl+S` | `draft.review` | Review pending edits (Sync › Pending edits) |
| `Ctrl+Enter` | `sync.apply` | Open the apply dialog / pull selected |
| `Shift+Alt+F` | `editor.format` | Format JSON in Monaco |
| `Esc` | — | Close overlay / clear search |

### 2.11 Responsive (desktop-first)
≥ 1280 px: full layout. 1024–1279: inspector becomes an overlay drawer (`Alt+I`). 768–1023: sidebar hidden by
default (activity bar + `Ctrl+B` overlay), JSON diff in inline mode. < 768: best effort — single column, tab strip
scrolls, header wraps. Never a horizontal page scroll.

### 2.12 Visual language
Fluent v5 dark theme + brand colour `#5B9DFF` (`IThemeService`); Fluent design tokens for everything Fluent styles.
Own tokens only where Fluent has none (`wwwroot/css/app.css`, names fixed):
```css
:root {
  --az-env-dev: #3fb68b; --az-env-stage: #e5a43b; --az-env-prod: #f0605d; --az-env-custom: #a78bfa;
  --az-diff-added: #3fb68b; --az-diff-modified: #e5a43b; --az-diff-deleted: #f0605d;
  --az-diff-conflict: #f472b6; --az-diff-remote: #5aa9e6; --az-draft: #5b9dff;
  --az-font-mono: "Cascadia Code", "JetBrains Mono", "SF Mono", Consolas, monospace;
  --az-row-h: 28px; --az-header-h: 36px; --az-tab-h: 32px; --az-statusbar-h: 24px;
  --az-activitybar-w: 48px; --az-sidebar-w: 280px; --az-inspector-w: 340px;
}
```
| State | Visual |
| --- | --- |
| LocalAdded / LocalModified / LocalDeleted | `A`/`M`/`D` in `--az-diff-added/modified/deleted` |
| RemoteAdded / RemoteModified / RemoteDeleted | ⇣ in `--az-diff-remote` |
| Conflict | `!` in `--az-diff-conflict`; always first in Sync |
| Pending draft edit | dot in `--az-draft` |
| Secret | key icon + `••••••` + eye (Reveal) |
| Global scope / label | badge `global` (informative) / neutral label badge |
| Connection | green Connected, amber Checking, red AuthRequired/Forbidden/Unreachable |
| Environment kind | pill colour `--az-env-dev/stage/prod/custom`; protected adds a lock |

Icons: Fluent UI System Icons (`Microsoft.FluentUI.AspNetCore.Components.Icons`), Regular Size16 in content, Size20
in the activity bar.

---

## 4. Gaps and decisions

| # | Gap | Decision | Task |
| --- | --- | --- | --- |
| G1 | No `.sln`/`.slnx` parsing, no config-file discovery | Port `IWorkspaceScanner` (Core) + `WorkspaceScanner` (`SolutionPersistence`) | F1, I1 |
| G2 | `CsprojDetector` descends into `.git`, `node_modules`, … | Skip `.git`, `.vs`, `.idea`, `node_modules`, `bin`, `obj`, dot-folders | I1 |
| G3 | No list of opened folders | `<state-root>/ui/workspaces.json` | S1 |
| G4 | Binding keyed by `RepoPath`; a workspace has many projects | New binding: `RepoPath` = folder of the `.csproj`. Lookup: that folder, then ancestors up to the workspace root; an ancestor binding is accepted only if its `ValuesTarget.ProjectPath` or `SecretsTarget.ProjectPath` equals this `.csproj`; an accepted binding is used as is (its `RepoPath` keys the snapshots shared with the CLI) | S1 |
| G5 | `BindAsync` resets vaults/active/ignore | Re-bind goes through `IProjectSettingsService` (M1): vaults and ignore kept, a new service clears the active env | S1, M1 |
| G6 | Pull is all-or-nothing | Core `ISyncService.PullSelectedAsync` | C2 |
| G7 | Selecting part of a push plan | Core `PlanSelection.Select` | C1 |
| G8 | `PushSource.EditedJson/Promote.ToString()` prints JSON that may hold secret values | `PrintMembers` → `Json = ***` | C2 |
| G9 | Azure error texts live in the CLI | `AzureErrors.Describe/Classify` in Infrastructure; `CliErrors` delegates | F1 |
| G10 | Three `DefaultAzureCredential`s; no sign-in check | One `TokenCredential` singleton; `AzureStatusService` probes a token | I1, S1 |
| G11 | `SaveBindingAsync` read-modify-write without a lock | `SemaphoreSlim(1,1)` in `JsonUserStateStore` (cross-process — R7) | I1 |
| G12 | `SyncProgress` never reported | Indeterminate progress | — |
| G13 | `DiffAsync` resolves secrets sequentially | View caches per project session + explicit Refresh; measure in Q2 (R3) | S2, Q2 |
| G14 | `EditedJson` uses the current remote as base → a long-open edit silently reverts others' changes | `EditedJson.BaseJson`: 3-way against the export the edit started from; drafts always carry it | C2, S3 |
| G15 | Snapshots/active/vault keyed by environment name | Rename not offered (remove + add) | U1 |
| G16 | Vault ranking not implemented | Searchable list (parity with the CLI) | U4 |
| G17 | `LocalSettingsTarget` not implemented | `local.settings.json` listed read-only until CLI 0.6.0 (LS1); then a target | I1, U1, UX3 |
| G18 | Default-environment rule lives in the CLI | `EnvironmentRules.SelectDefault` (same rule) | S1 |
| G19 | `ResolveAsync` of a bound project gives no candidates/targets → re-bind impossible | `ProposeSetupAsync` builds `TargetOptions` (`CanHandle` + `InspectAsync`, format `LocalSettings` → `FlatDictionary`, else `NestedJson`) and `Candidates` (`ListServicePrefixesAsync` of the default env, current service first), `IsConfident = false`, keeps `Existing` | S1 |
| G20 | First pull (no active env) silently overwrites existing local files | Core blocks the pull with `PullBlockReason.UnmanagedLocalKeys` → confirm (ADR 0013 amendment 2, 1.4.2) | S3, U4 |
| G21 | ASP.NET Core logs request URLs (with `?t=`) | `Logging:LogLevel:Microsoft.AspNetCore = Warning`; own code never logs the token | F1, P2 |
| G22 | Dynamic port known only after start | URL from `IServerAddressesFeature` on `ApplicationStarted` | P2 |
| G23 | Static registries = global state, break parallel tests | DI registrations (`TabRegistration`, …) | F1 |
| G24 | `ThreeWayDiff.SecretName` is internal | `KeyMapper.SecretNameOf` public | C1 |
| G25 | No Core operation to resolve a local-files conflict | `ISyncService.ResolveConflictAsync` | C2 |
| G26 | Saving resolved environments back would corrupt the profile | `IEnvironmentService` works on `UserProfile` | S1 |
| G27 | Remote-only browse and env ↔ env compare need entries without resolving secrets | `ISyncService.ReadRemoteConfigAsync` + `EnvironmentComparer` | C1, C2 |
| G28 | A UI apply gate would duplicate Core rules | `ApplyGuard` used by `ApplyAsync` and the UI | C2 |
| G29 | Singleton events arrive off the render thread and from other circuits | Rule: handlers → `InvokeAsync(StateHasChanged)`, unsubscribe in `Dispose` (§9) | all UI |
| G30 | A deleted environment may remain `binding.ActiveEnvironment` | `SelectDefault` ignores it; Settings warns when deleting an env active in open projects | S1, U1 |
| G31 | `Ctrl+W`, `F5`, … are browser-reserved | Keymap §2.10 | P1 |
| G32 | `dev` is 35 commits behind `master` | F0 fast-forward | F0 |
| G33 | `/feature` used to run `git switch dev`, failing inside a worktree | `/feature` and brief 0.3 branch from `origin/master` | — |
| G34 | ADR numbers 0008/0009 are taken | UI ADRs are 0010/0011 | D1 |
| G35 | Agents' knowledge of Fluent UI v5 is unreliable (GA 2026-09-28) | P1 writes `docs/ui-components.md` from the package XML docs; features copy its patterns | P1 |
| G36 | The UI cannot be seen without Azure | In-memory adapters in Infrastructure + `--demo` | T1, DH |

**Unchanged:** Core model, ports and existing services — Core changes are additive only (C1, C2, scanner types) and
TDD. CLI behaviour does not change (CLI tests are only touched for `ISyncService` stubs and the moved fakes).

---

## 5. Architecture

### 5.1 Diagram
```mermaid
graph TD
  Browser["Browser (127.0.0.1)"] -- "SignalR + auth cookie" --> UI
  subgraph Host["AzCfg.Ui (Blazor Web App, Interactive Server)"]
    UI["Components / Features (Fluent UI v5, Monaco)"] --> State["Scoped state (AzCfg.Ui.Application.State)"]
    UI --> Runner["IOperationRunner (singleton)"]
    Runner --> App["AzCfg.Ui.Application services"]
  end
  App --> Core["AzCfg.Core use cases + pure rules"]
  App --> Ports["Ports: IConfigStore, ISecretStore, IResourceDiscovery, ILocalTarget, IUserStateStore, IWorkspaceScanner"]
  Core --> Infra["AzCfg.Infrastructure (AddAzCfg) / InMemory (tests, --demo)"]
  Ports --> Infra
```

### 5.2 Projects and layer rules
```
src/AzCfg.Ui.Application   classlib → Core, Infrastructure; pkg Microsoft.Extensions.Hosting.Abstractions.
                           NO Microsoft.AspNetCore.*, Microsoft.JSInterop, Fluent UI (architecture test, F1).
src/AzCfg.Ui               Microsoft.NET.Sdk.Web → Ui.Application; pkgs Fluent UI, Fluent Icons, BlazorMonaco.
tests/AzCfg.Ui.Tests       Microsoft.NET.Sdk.Razor → AzCfg.Ui; xunit, bunit, Mvc.Testing, TimeProvider.Testing.
```
- **Components/Features** render and interact. They inject only Application interfaces, State, `IOperationRunner`,
  `ICommandRegistry`, Fluent `IDialogService`/`INotificationService`/`IKeyCodeService`/`IThemeService` and the
  cross-feature flows (§7.5). Every IO call goes through `IOperationRunner.RunAsync`.
- **Application** orchestrates Core use cases and ports (the counterpart of CLI `*CommandBase`): view models, masking,
  UI safety rules (AD-6…AD-8). Plain classes, tested with xunit on **real** Core services + in-memory adapters.
  Exceptions: `ArgumentException` (bad input), `InvalidOperationException` (forbidden state); messages name keys,
  never values.
- **Application never re-implements a Core rule.** Anything that decides sync/apply semantics lives in Core (C1/C2).
- **State** — scoped (per circuit) observable containers with `event Action? Changed`.
- Core/Infrastructure rules of `CLAUDE.md` are unchanged.

### 5.3 Decisions
| ID | Topic | Decision |
| --- | --- | --- |
| AD-1 | Hosting | [new] Blazor Web App, global `InteractiveServer` with `prerender: false`. Kestrel only on `127.0.0.1:<--port or 0>`; `AllowedHosts=localhost;127.0.0.1`. Per run a 32-byte base64url token; the console prints `http://127.0.0.1:<port>/login?t=<token>` and the browser is opened with it. `GET /login?t=` validates with `CryptographicOperations.FixedTimeEquals`, signs in with ASP.NET Core **cookie authentication** (cookie `azcfg_ui`, HttpOnly, SameSite=Strict, session, Path=/) and redirects to `/`. A **fallback authorization policy** requires an authenticated user for every endpoint incl. `/_blazor`; static assets are anonymous; unauthenticated → 401 (no redirect). Headers: CSP `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; worker-src 'self' blob:; connect-src 'self' ws://127.0.0.1:*; frame-ancestors 'none'`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer` (relaxations needed by Monaco/Fluent are documented in ADR 0010). `HubOptions.MaximumReceiveMessageSize = 2 MB`, `DetailedErrors = false`, `Microsoft.AspNetCore` logs ≥ Warning (G21). Real URL from `IServerAddressesFeature` (G22). Options `--port N`, `--no-browser`, `--demo[=empty]`, `--state-root <dir>`. Pattern of the .NET Aspire dashboard. |
| AD-2 | Projects | [new] §5.2. `AzCfgUiApp.Build(args, overrides)` composes the app; `Program.cs` is one line, tests use `WebApplicationFactory<Program>`. |
| AD-3 | Components | [new] Fluent UI Blazor **v5** + Fluent icons. Custom components only where Fluent has no equivalent: workbench shell, tab strip, `KeyTreeGrid`, command palette, `EnvPill`/`EnvironmentSwitcher`, `SecretValue`, Monaco wrappers. No other UI library, no own JS except what BlazorMonaco needs. |
| AD-4 | State | [new] Scoped observable state (`WorkspaceState`, `TabsState`, `ProjectSessions`/`ProjectSession`, `ProtectedUnlockState`), no Fluxor. `ProjectSession` caches the Browse view, the comparison and the drafts of one project tab; caches are invalidated after pull/apply/local edit/profile change; drafts survive invalidation. Several browser tabs = independent circuits. |
| AD-5 | Edit model | [new] **Azure edits** (tree, inspector, JSON) → `RemoteDraft` per (project, env): `BaseJson` = export when the draft started, `Json` = edited edit JSON without secret values, `Secrets` = typed secret values (`SecretString`). Review = `PlanPushAsync(EditedJson(Json + injected secrets, BaseJson))` — Core does a 3-way merge, so concurrent Azure changes of untouched keys are never reverted and same-key edits become conflicts (G14). **Local edits** (inspector) are immediate writes through `ILocalTarget` (`ILocalValuesService`), then normal Push. |
| AD-6 | Secrets | [exists] `SecretString`, fingerprints, plans/snapshots without values. [new] (1) a secret value is never rendered before Reveal; (2) Reveal remote = `ISecretStore.GetAsync`, value only in a `SecretValue` component field, hidden after 30 s, on tab change and on `Dispose`; (3) a key is secret when its remote/base side is a secret **or** its local value comes from `SecretsTarget` while that differs from `ValuesTarget` (`SecretPolicy.IsSecret`) — local values from Core are plain strings, so this rule is mandatory everywhere a local value is shown; (4) search, palette and filters never index secret values; (5) logs contain only keys and operation titles; (6) a typed secret value goes straight into `SecretString`, reaches Core only via `"value"` of edit JSON built in `DraftService.ToPushSource`, and is dropped after apply/discard; (7) JSON shown in Monaco never contains secret values (`{"@kv": name}` or `***`). |
| AD-7 | Protected env | [exists] `IsProtected`, `ConfirmedEnvironment`, `ConfirmGlobal` in Core. [new] red frame + PROTECTED badge + lock; **read-only by default** — edit actions disabled until "Unlock editing" (`ProtectedUnlockState`, per circuit and env); apply → typed confirmation (button disabled until a case-insensitive match, no default Enter); pull from a protected env → separate warning. UI checks are an extra layer; Core makes the final check. |
| AD-8 | Active env | [new] Push of local files and Pull preview only for the **active** env (`InvalidOperationException` in Application otherwise); Browse of a non-active env is remote-only; Make active = the `use` flow (FR-S6). Drafts and Compare work for any env. |
| AD-9 | Long operations | [new] `IOperationRunner` (singleton): `Running`, `Recent` (last 20), exceptions mapped via `AzureErrors`. **Read** is cancelled by the component's token. **Write** (apply, pull, local edit, bind, save profile) ignores the UI token and runs with `ApplicationStopping` — closing a tab cannot cause a partial apply; action buttons are disabled while it runs; the outcome stays in `Recent` even if the circuit is gone. |
| AD-10 | Extensibility | [new] Feature modules register themselves via DI records (G23): `TabRegistration`, `ProjectModeRegistration`, `SidebarSectionRegistration`, `StatusBarItemRegistration`, `ICommandContributor`. Each feature has `Features/<X>/<X>Feature.cs`. Cross-feature calls go through small interfaces (`IActivationFlow`, `IBindingFlow`) with no-op defaults (`TryAdd`) replaced by the owning feature. Workbench renders via `DynamicComponent`. |
| AD-11 | Monaco | [new] `BlazorMonaco` (assets from the package, no CDN) wrapped by `CodeEditor`/`DiffEditor` — a switch to own interop touches only them (R5). Theme `azcfg-dark` matches §2.12. Schema `wwwroot/schemas/edit-json.schema.json`. Document limit 1 MB. |
| AD-12 | Demo and test seams | [new] In-memory adapters live in `AzCfg.Infrastructure.InMemory` (T1) with `AddAzCfgInMemory(world)`; `--demo` seeds a temp sample workspace and an in-memory Azure (DH); `UiHostOptions.StateRoot` keeps UI files out of the real state in demo/tests. |
| AD-13 | Errors | [new] `AzureErrors.Classify/Describe` (Infrastructure) → `OperationErrorKind` + message (Application) → message bar/toast (UI). Auth errors raise the workbench "sign in" bar. |

### 5.4 Alternatives considered
| Topic | Chosen | Rejected (why) |
| --- | --- | --- |
| Hosting | Blazor Server on loopback (one .NET stack, secrets stay server-side, runs anywhere, Aspire precedent) | MAUI Blazor Hybrid (no Linux, workload install); Photino.Blazor (small community — can wrap the same components later); Avalonia (full rewrite, no Monaco); SPA + API (two stacks, secrets cross an API) |
| Components | Fluent UI Blazor v5 (Microsoft, VS Code/Azure look, dialogs/toasts/grid/splitters/icons/keys/theme) | Hand-made kit (previous revision: ~25 components to build and test); MudBlazor (Material look, less IDE-like); Radzen (heavier, not the target look) |
| State | Scoped observable containers | Fluxor (boilerplate for a single-user local app) |
| Editor | BlazorMonaco | Own Monaco interop (fallback only); CodeMirror (no equivalent diff editor) |
| Stale edits | Core 3-way with `BaseJson` | UI re-export comparison (previous revision: detects but cannot merge) |
| Tests | xunit + bUnit + `WebApplicationFactory` + demo world | Playwright (browser install, slow — next iteration, cheap thanks to `--demo`) |

---

## 6. Libraries

| Package | Version | Project | Why |
| --- | --- | --- | --- |
| `Microsoft.FluentUI.AspNetCore.Components` | 5.1.0 (GA 5.0.0 on 2026-09-28) | AzCfg.Ui | Component library, theme, dialogs, toasts, keys |
| `Microsoft.FluentUI.AspNetCore.Components.Icons` | 5.1.0 | AzCfg.Ui | Fluent UI System Icons |
| `BlazorMonaco` | 3.5.0 (has `net10.0`) | AzCfg.Ui | Monaco editor + diff editor, local assets |
| `Microsoft.VisualStudio.SolutionPersistence` | 1.0.52 | AzCfg.Infrastructure | Official `.sln`/`.slnx` parser (used by the dotnet CLI) |
| `Microsoft.Extensions.Hosting.Abstractions` | 10.0.10 | AzCfg.Ui.Application | `IHostApplicationLifetime` for `OperationRunner` |
| `bunit` | 2.15.2 | AzCfg.Ui.Tests | Component tests |
| `Microsoft.AspNetCore.Mvc.Testing` | 10.0.10 | AzCfg.Ui.Tests | `WebApplicationFactory<Program>` host tests |
| `Microsoft.Extensions.TimeProvider.Testing` | 10.10.0 | AzCfg.Ui.Tests | `FakeTimeProvider` (30 s auto-hide, cache ages) |

**Fluent UI v5 facts verified in the 5.1.0 package XML docs** (P1 extends them in `docs/ui-components.md`):
- Setup: `builder.Services.AddFluentUIComponents()`; `<FluentProviders />` in the layout; stylesheet
  `_content/Microsoft.FluentUI.AspNetCore.Components/Microsoft.FluentUI.AspNetCore.Components.bundle.scp.css`; the
  package's `*.lib.module.js` loads automatically as a Blazor JS initializer; `@using Microsoft.FluentUI.AspNetCore.Components`
  and `@using Icons = Microsoft.FluentUI.AspNetCore.Components.Icons` in `_Imports.razor`.
- Services: `IDialogService` (`ShowConfirmationAsync`, `ShowDialogAsync<TDialog>(Action<DialogOptions>)`,
  `ShowDrawerAsync<T>`, `ShowMessageBoxAsync`, `CloseAsync(IDialogInstance, DialogResult)`); `INotificationService`
  (`ShowToastAsync(Action<ToastOptions>)`, `CloseAllToastsAsync`); `IKeyCodeService`
  (`RegisterListener(Func<FluentKeyCodeEventArgs, Task>)`, needs `FluentKeyCodeProvider`); `IThemeService`
  (`SetThemeAsync(ThemeMode.Dark)`, `SetThemeAsync(ThemeSettings{ Color, Mode })`).
- Components used: `FluentLayout`, `FluentMultiSplitter`(+`Pane`), `FluentAppBar`/`FluentAppBarItem` (activity bar),
  `FluentTabs`/`FluentTab`, `FluentTreeView`/`FluentTreeItem` (workspace tree, `LazyLoadItems`), `FluentDataGrid<T>`
  (`Virtualize`, `ItemSize`, `RowSize`, `OnRowClick`, `ItemKey`), `FluentMenu`/`FluentMenuButton`/`FluentMenuItem`,
  `FluentMessageBar`, `FluentToast`, `FluentDialog`/`FluentDialogBody`, `FluentWizard`/`FluentWizardStep`, `FluentButton`,
  `FluentSplitButton`, `FluentToggleButton`, `FluentTextInput`, `FluentCombobox`/`FluentSelect`/`FluentAutocomplete`,
  `FluentCheckbox`, `FluentSwitch`, `FluentBadge`/`FluentCounterBadge`, `FluentTooltip`, `FluentSpinner`,
  `FluentProgressBar`, `FluentSkeleton`, `FluentHighlighter`, `FluentStack`, `FluentText`, `FluentIcon<T>`,
  `FluentErrorBoundary`, `FluentPopover`, `FluentOverlay`.
- **Do not** use v4 names from memory (`FluentDesignTheme`, `IToastService`, `FluentDesignSystemProvider`, …).

---

## 7. Contracts

Binding 1:1 (change only via 0.6). XML `<summary>` in code carries the comments of these blocks. One type per file.

### 7.1 Core (additive)
```csharp
// ---- F1: AzCfg.Core.Abstractions / AzCfg.Core.Model (types only; implementation I1) ----
public interface IWorkspaceScanner
{
    /// Solutions (only .csproj entries, absolute paths), projects (via IProjectDetector) and well-known config files in
    /// each project folder. A broken solution file is skipped with a logged warning and never fails the scan.
    Task<WorkspaceScan> ScanAsync(string rootPath, CancellationToken ct);
}
public enum SolutionFormat { Sln, Slnx }
public sealed record SolutionInfo(string Path, string Name, SolutionFormat Format, IReadOnlyList<string> ProjectPaths);
public enum ConfigFileKind { AppSettings, AppSettingsEnvironment, AppSettingsLocal, LocalSettings, UserSecrets }
/// EnvironmentName only for AppSettingsEnvironment (appsettings.{Env}.json); UserSecrets: Exists = false when the file does not exist yet.
public sealed record ConfigFileInfo(string Path, ConfigFileKind Kind, string? EnvironmentName, bool Exists);
public sealed record WorkspaceProject(ProjectInfo Project, IReadOnlyList<ConfigFileInfo> ConfigFiles);
public sealed record WorkspaceScan(string RootPath, IReadOnlyList<SolutionInfo> Solutions, IReadOnlyList<WorkspaceProject> Projects);

// ---- C1: AzCfg.Core.Mapping ----
// KeyMapper — add:
/// Secret name of a Key Vault secret URI: the segment after "secrets/" (a version segment is ignored).
/// ArgumentException when the URI has no "secrets/<name>" segment. ThreeWayDiff.SecretName(Uri) delegates to it.
public static string SecretNameOf(Uri secretUri);

public sealed record ScopedKey(ConfigScope Scope, string Key);

/// Pure edits of edit-JSON text (format of JsonProjection.ToEditJson: nesting by ':', Global under "@global"; an object
/// with "@kv" is a leaf). Returns indented JSON (2 spaces); existing properties keep their order, new ones are appended.
/// Invalid JSON → JsonException; a path through a leaf, or a leaf where an object is (and vice versa) → ArgumentException
/// naming the key. Messages never contain values.
public static class EditJsonPatch
{
    public static string SetPlain(string editJson, ScopedKey key, string value);
    public static string SetSecretReference(string editJson, ScopedKey key, string secretName);          // {"@kv": name}
    /// {"@kv": name, "value": value}. The result contains the secret: pass it straight to Core; never store, log or render it.
    public static string SetSecretValue(string editJson, ScopedKey key, string secretName, SecretString value);
    /// No-op when missing; removes parents that become empty and an empty "@global".
    public static string Remove(string editJson, ScopedKey key);
    /// `target` with the node of `key` taken from `source` (removed from target when `source` has none).
    public static string CopyKey(string source, string target, ScopedKey key);
    /// Deep clone of the node of `key`, or null.
    public static JsonNode? Get(string editJson, ScopedKey key);
    /// Leaves that differ between two texts (added, removed or changed; a secret reference compares as its JSON),
    /// ordered by scope (Global first) then key, ordinal.
    public static IReadOnlyList<ScopedKey> ChangedKeys(string before, string after);
}

// ---- C1: AzCfg.Core.Sync ----
public static class PlanSelection
{
    /// Restricts `plan` to `keys` (ordinal): Changes whose (After ?? Before).Key is in keys, Conflicts and Warnings whose
    /// Key is in keys. A CreateSecret with Before == null and After == null (awaiting a vault, its key is unknown) is kept
    /// regardless of keys. Recomputes TouchesGlobal (a selected change other than Delete whose After or Before has Scope
    /// Global) and RequiresVaultChoice (a selected CreateSecret with After == null). Binding, Environment unchanged.
    /// Applying the result updates the snapshot only for the selected keys (existing ApplyAsync rule).
    public static SyncPlan Select(SyncPlan plan, IReadOnlySet<string> keys);
}
public enum ComparisonKind { Same, Different, OnlyLeft, OnlyRight }
/// One key of two effective configurations (after ScopeMerger). Secret values are never involved.
public sealed record ComparisonItem(string Key, ComparisonKind Kind, ConfigEntry? Left, ConfigEntry? Right);
public static class EnvironmentComparer
{
    /// Matches by Key (ordinal), ordered by Key. Plain↔Plain: ordinal value equality. KeyVaultRef↔KeyVaultRef (or
    /// ResolvedSecret, value ignored): equal KeyMapper.SecretNameOf (vault hosts may differ). Plain↔reference: Different.
    /// Scope and label do not affect Kind. A duplicate key within one side → ArgumentException naming the key.
    public static IReadOnlyList<ComparisonItem> Compare(IReadOnlyList<ConfigEntry> left, IReadOnlyList<ConfigEntry> right);
}

// ---- C2: AzCfg.Core.Sync ----
// PushSource — change:
/// Push from developer-edited JSON (azcfg edit, UI drafts). BaseJson = the edit JSON the edit started from. With BaseJson,
/// PlanPushAsync uses it (parsed with FromEditJson and the known secrets) as the 3-way base instead of the current remote:
/// Azure changes made after the export are not reverted, keys changed on both sides become Conflicts. Without BaseJson
/// the behaviour is unchanged (base = current remote).
public sealed record EditedJson(string Json, string? BaseJson = null) : PushSource;
// EditedJson and Promote get PrintMembers: "Json = ***" (+ "BaseJson = ***" or "BaseJson = null"; Promote keeps
// "FromEnvironment = <name>").

/// Effective remote configuration of a service in one environment, without secret values: Entries = after LabelSelector
/// (ADR 0008) and ScopeMerger (one entry per key, service overrides global), labels and ETags kept; Shadowed = global
/// entries hidden by a service override.
public sealed record RemoteConfig(ConfigEnvironment Environment, IReadOnlyList<ConfigEntry> Entries, IReadOnlyList<ConfigEntry> Shadowed)
{
    public IReadOnlyList<SyncWarning> Warnings { get; init; } = [];
}
public enum ConflictResolution { KeepLocal, KeepRemote }
public enum ApplyBlocker { Conflicts, VaultChoiceRequired, EnvironmentNotConfirmed, GlobalNotConfirmed }
public static class ApplyGuard
{
    /// Every reason ApplyAsync refuses `plan` with `options`, in this order; empty → ApplyAsync proceeds.
    /// SyncService.ApplyAsync calls it and throws InvalidOperationException with today's message of the first blocker.
    public static IReadOnlyList<ApplyBlocker> Check(SyncPlan plan, ApplyOptions options);
}

// ---- C2: AzCfg.Core.UseCases.ISyncService — add (CLI test stubs: => throw new NotSupportedException()) ----
/// Reads the remote configuration of binding.Service in env. Never calls ISecretStore.
Task<RemoteConfig> ReadRemoteConfigAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
/// Pulls only `keys` of `env`, keeping every other local value. `env` must equal binding.ActiveEnvironment
/// (OrdinalIgnoreCase), else InvalidOperationException (also when there is no active environment). Before any write: the
/// same gitignore and secrets-target safety steps as PullAsync. A selected key: remote plain → ValuesTarget (removed from
/// SecretsTarget); KV reference → secret value to SecretsTarget (removed from ValuesTarget); missing remotely → removed
/// locally; the scope marker follows the remote entry. Ignored keys are skipped (listed in Ignored). The snapshot is
/// updated only for `keys` (secrets as fingerprint). Returns counts; Blocked = false, LocalChanges = [].
Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct);
/// Resolves a local-files conflict of `key` (active env only, same rule as PullSelectedAsync).
/// KeepRemote = PullSelectedAsync([key]). KeepLocal = the snapshot item of `key` becomes the current remote item (removed
/// when missing remotely); local files are untouched, so the next PlanPushAsync(LocalFiles) plans the local value
/// (Add/Update; a local deletion is a Delete only with LocalFiles.Delete, else DeleteSkipped).
Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictResolution resolution, CancellationToken ct);
```

### 7.2 Infrastructure
```csharp
// ---- F1: AzCfg.Infrastructure.Azure ----
public enum AzureErrorKind { Auth, Forbidden, NotFound, PreconditionFailed, Network, Validation, Other }
public static class AzureErrors
{
    /// Today's CliErrors.Describe texts unchanged, plus 404, 412 and network texts.
    public static string Describe(Exception ex);
    /// AuthenticationFailedException, CredentialUnavailableException, 401 → Auth; 403 → Forbidden; 404 → NotFound;
    /// 412 → PreconditionFailed; HttpRequestException, TaskCanceledException not caused by the token,
    /// RequestFailedException{Status: 0} → Network; ArgumentException, JsonException, InvalidOperationException → Validation;
    /// anything else → Other.
    public static AzureErrorKind Classify(Exception ex);
}
// CliErrors.Describe(ex) => AzureErrors.Describe(ex).

// ---- I1 ----
// DependencyInjection.AddAzCfg: services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
// AppConfigStore, the SecretClient factory of KeyVaultSecretStore and ArmClient take it from the IServiceProvider;
// services.AddSingleton<IWorkspaceScanner, WorkspaceScanner>().
// JsonUserStateStore: private SemaphoreSlim(1,1) around every write and the read-modify-write of SaveBindingAsync.

// ---- T1: AzCfg.Infrastructure.InMemory (moved from tests/AzCfg.Cli.Tests/Scenario, behaviour unchanged, public) ----
// InMemoryAppConfig, RemoteSetting, InMemorySecretStore, InMemoryUserStateStore, InMemoryLocalTarget (Kind = UserSecrets;
// its xunit Assert helpers become LINQ Single(...) / InvalidOperationException), FixedProjectDetector, FixedResourceDiscovery.
/// Unsigned JWT access token with "upn"/"preferred_username" and "tid" claims, valid for 1 hour; for tests and --demo.
public sealed class StaticTokenCredential(string account = "demo@azcfg.local", string tenantId = "00000000-0000-0000-0000-000000000000") : TokenCredential;
/// The in-memory Azure + user state of one test or demo session.
public sealed class InMemoryWorld
{
    public InMemoryAppConfig AppConfig { get; } = new();
    public InMemorySecretStore Secrets { get; } = new();
    public InMemoryUserStateStore State { get; } = new();
    public InMemoryLocalTarget UserSecrets { get; } = new();
    public FixedResourceDiscovery Discovery { get; } = new();
    public StaticTokenCredential Credential { get; init; } = new();
    /// null keeps the real CsprojDetector (scans real folders).
    public FixedProjectDetector? Detector { get; init; }
}
public static class InMemoryServiceCollectionExtensions
{
    /// Call after AddAzCfg(): replaces IConfigStore, ISecretStore, IUserStateStore, IResourceDiscovery and TokenCredential
    /// with the world's instances, IProjectDetector when world.Detector is set, and the UserSecretsTarget registration of
    /// ILocalTarget with world.UserSecrets (AppSettingsLocalTarget stays real).
    public static IServiceCollection AddAzCfgInMemory(this IServiceCollection services, InMemoryWorld world);
}
```

### 7.3 Application (`AzCfg.Ui.Application`, F1; one type per file, folder = namespace suffix)
```csharp
// ---- Operations ----
public enum OperationKind { Read, Write }
public enum OperationErrorKind { Auth, Forbidden, NotFound, PreconditionFailed, Network, Validation, Other }
public sealed record OperationInfo(Guid Id, string Title, OperationKind Kind, DateTimeOffset StartedAt);
public sealed record OperationOutcome(OperationInfo Info, bool Succeeded, string? Message, DateTimeOffset FinishedAt);
public abstract record OperationResult<T>
{
    public sealed record Success(T Value) : OperationResult<T>;
    public sealed record Failed(string Message, OperationErrorKind Kind) : OperationResult<T>;
    public sealed record Cancelled : OperationResult<T>;
}
public interface IOperationRunner                                          // singleton
{
    IReadOnlyList<OperationInfo> Running { get; }
    IReadOnlyList<OperationOutcome> Recent { get; }                        // last 20, newest first
    event Action? Changed;
    /// Read: cancelled by uiToken. Write: ignores uiToken, runs with ApplicationStopping (AD-9). Never throws.
    Task<OperationResult<T>> RunAsync<T>(string title, OperationKind kind, Func<CancellationToken, Task<T>> work, CancellationToken uiToken);
    Task<OperationResult<bool>> RunAsync(string title, OperationKind kind, Func<CancellationToken, Task> work, CancellationToken uiToken);
}

// ---- Security ----
public static class SecretPolicy                                           // implemented by F1
{
    public const string Mask = "••••••";
    /// AD-6 (3): true when the diff's Remote/Base value is StateValue.Secret, or `remote` is a KeyVaultRef/ResolvedSecret,
    /// or `localSource` == binding.SecretsTarget while binding.SecretsTarget != binding.ValuesTarget.
    public static bool IsSecret(DiffItem? diff, ConfigEntry? remote, LocalTargetBinding? localSource, ProjectBinding binding);
}

// ---- Workspace ----
/// Root of the UI's own files. AzCfgUiApp registers new UiStatePaths(UiHostOptions.StateRoot); --demo re-registers it
/// with the demo folder (last registration wins).
public sealed record UiStatePaths(string Root);
public sealed record WorkspaceEntry(string RootPath, string DisplayName, DateTimeOffset LastOpened, bool Pinned);
public interface IWorkspaceRegistry                                        // <UiStatePaths.Root>/ui/workspaces.json
{
    Task<IReadOnlyList<WorkspaceEntry>> ListAsync(CancellationToken ct);  // pinned first, then LastOpened desc
    Task AddOrTouchAsync(string rootPath, CancellationToken ct);
    Task RemoveAsync(string rootPath, CancellationToken ct);              // never touches projects.json
    Task SetPinnedAsync(string rootPath, bool pinned, CancellationToken ct);
}
public sealed record ProjectNode(WorkspaceProject Project, ProjectBinding? Binding) { public string Id => Project.Project.CsprojPath; }
public sealed record SolutionNode(SolutionInfo Solution, IReadOnlyList<ProjectNode> Projects);
public sealed record WorkspaceTree(string RootPath, IReadOnlyList<SolutionNode> Solutions, IReadOnlyList<ProjectNode> LooseProjects);
public sealed record ProjectSetupProposal(ProjectInfo Project, ProjectResolution Resolution);
public interface IWorkspaceService
{
    /// Scan + binding lookup (G4) + registry touch.
    Task<WorkspaceTree> OpenAsync(string rootPath, CancellationToken ct);
    /// IProjectService.ResolveAsync(folder of the .csproj) + G19 for a bound project.
    Task<ProjectSetupProposal> ProposeSetupAsync(ProjectNode project, CancellationToken ct);
    /// New binding: RepoPath = folder of the .csproj. Existing (project.Binding): its RepoPath, changed keys go through
    /// IProjectSettingsService (vaults and ignore kept; a new service clears ActiveEnvironment and snapshots — G5, M1).
    Task<ProjectBinding> BindAsync(ProjectNode project, string service, LocalTargetBinding values, LocalTargetBinding secrets, CancellationToken ct);
    Task<ProjectBinding> SetVaultAsync(ProjectBinding binding, string environment, Uri? vault, CancellationToken ct); // null removes
    Task<ProjectBinding> AddIgnoreAsync(ProjectBinding binding, string pattern, CancellationToken ct);              // IProjectService
    Task<ProjectBinding> RemoveIgnoreAsync(ProjectBinding binding, string pattern, CancellationToken ct);
}
public sealed record DirectoryItem(string Name, string FullPath, bool HasDotNetProjects);
public sealed record DirectoryListing(string? Path, string? Parent, IReadOnlyList<DirectoryItem> Items); // Path null → roots
public interface IDirectoryBrowser
{
    Task<DirectoryListing> ListAsync(string? path, CancellationToken ct); // folders only, no hidden; no access → empty
    IReadOnlyList<string> Complete(string partialPath, int max = 20);
}

// ---- Environments ----
public enum EnvironmentKind { Development, Staging, Production, Custom }
// EnvironmentRules — static class created by S1 (not F1):
//   bool IsActive(ProjectBinding binding, ConfigEnvironment env)              ActiveEnvironment == Name, OrdinalIgnoreCase
//   ConfigEnvironment? SelectDefault(IReadOnlyList<ConfigEnvironment> envs, ProjectBinding? binding)   active (if listed) → "dev" → first → null
//   EnvironmentKind KindOf(ConfigEnvironment env)     IsProtected → Production; dev|development → Development;
//                                                     stage|stg|staging|test|qa|uat → Staging; else Custom
/// Profile as saved plus the environments resolved for operations; Environments is empty when Profile is null.
public sealed record EnvironmentsSnapshot(UserProfile? Profile, IReadOnlyList<ConfigEnvironment> Environments);
public interface IEnvironmentService
{
    Task<EnvironmentsSnapshot> LoadAsync(CancellationToken ct);
    Task<IReadOnlyList<EnvironmentCandidate>> DiscoverAsync(CancellationToken ct);
    Task<IReadOnlyList<string>> ListLabelsAsync(Uri store, CancellationToken ct);
    /// Saves the whole profile as given (Mode, DefaultLabel, GitIgnoreLocalFiles included) and returns the new snapshot.
    /// ArgumentException: empty or duplicate name (OrdinalIgnoreCase), endpoint not an absolute https URI.
    Task<EnvironmentsSnapshot> SaveAsync(UserProfile profile, CancellationToken ct);
}
public enum ConnectionState { Unknown, Checking, Connected, AuthRequired, Forbidden, Unreachable }
public sealed record AzureAccountStatus(ConnectionState State, string? Account, string? TenantId, string? Message);
public sealed record EnvironmentHealth(string Environment, ConnectionState State, string? Message, DateTimeOffset CheckedAt);
public interface IAzureStatusService                                       // singleton; results cached 5 min
{
    AzureAccountStatus Account { get; }
    IReadOnlyDictionary<string, EnvironmentHealth> Environments { get; }  // by name, OrdinalIgnoreCase
    event Action? Changed;
    /// Token for https://management.azure.com/.default; account/tenant from JWT claims (upn | unique_name |
    /// preferred_username, tid; base64url decode without validation, display only). Token never stored or logged.
    Task<AzureAccountStatus> CheckAccountAsync(CancellationToken ct);
    /// Probe: first item of IConfigStore.ReadAsync(env, service), or of ListServicePrefixesAsync when service is null.
    Task<EnvironmentHealth> CheckEnvironmentAsync(ConfigEnvironment env, string? service, CancellationToken ct);
}

// ---- Configuration (Browse, Compare, local values, reveal) ----
public enum ConfigSide { Local, Remote }
/// Value is null when Masked.
public sealed record LocalCell(string? Value, bool Masked, LocalTargetBinding Source, ConfigScope Scope);
/// Value and ShadowedGlobalValue only for plain values.
public sealed record RemoteCell(string? Value, bool IsSecret, Uri? SecretUri, string? SecretName, string? VaultHost,
    ConfigScope Scope, string? Label, string? ShadowedGlobalValue);
/// Status null in remote-only views and for ignored keys.
public sealed record ConfigRow(string Key, DiffKind? Status, bool IsSecret, bool IsIgnored, LocalCell? Local, RemoteCell? Remote);
public sealed record ConfigurationView(ProjectBinding Binding, ConfigEnvironment Environment, bool IsRemoteOnly,
    IReadOnlyList<ConfigRow> Rows, IReadOnlyList<SyncWarning> Warnings, DateTimeOffset LoadedAt);
public sealed record ConfigFilter(string? Text = null, bool ChangedOnly = false, bool SecretsOnly = false, bool IgnoredOnly = false, ConfigScope? Scope = null);
// ConfigFilters — static class created by S2: IReadOnlyList<ConfigRow> Apply(IReadOnlyList<ConfigRow> rows, ConfigFilter filter)
//   text matches the key (ignore case) and plain unmasked values; never secret values.
public interface IConfigurationService
{
    /// Active env: DiffAsync + ReadRemoteConfigAsync + ReadAsync of each target (Source, Scope, ignored keys). Other env:
    /// ReadRemoteConfigAsync only — IsRemoteOnly, no ISecretStore call. Masking per SecretPolicy. Ignored keys are rows
    /// with IsIgnored = true and Status = null. Rows ordered by key (ordinal).
    Task<ConfigurationView> LoadAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
    /// Remote: ToEditJson of the remote entries ({"@kv": name}, "@global"). Local: nested JSON of local values with
    /// secret values replaced by "***".
    string ToJson(ConfigurationView view, ConfigSide side);
}
// CompareSide is Core's AzCfg.Core.Sync.CompareSide { Local, Environment(ConfigEnvironment Env) } (M1: no UI copy).
public enum CompareResult { Same, Different, OnlyLeft, OnlyRight }
/// Value only for plain values.
public sealed record CompareCell(string? Value, bool IsSecret, string? SecretName, ConfigScope Scope, string? Label);
public sealed record CompareRow(string Key, CompareResult Result, CompareCell? Left, CompareCell? Right);
public sealed record ComparisonView(ProjectBinding Binding, CompareSide Left, CompareSide Right, IReadOnlyList<CompareRow> Rows,
    int IgnoredCount, string LeftJson, string RightJson, DateTimeOffset LoadedAt);
public interface ICompareService
{
    /// Remote↔Remote: two ReadRemoteConfigAsync + EnvironmentComparer (secrets by name). Local↔Remote (either order):
    /// DiffAsync(binding, env), Local vs Remote ignoring Base; a local secret equals a remote one when
    /// ISecretFingerprinter.Fingerprint(local) == remote fingerprint; ignored keys excluded (IgnoredCount).
    /// Local↔Local → ArgumentException. JSON per IConfigurationService.ToJson rules.
    Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct);
}
public interface ILocalValuesService
{
    /// Writes through ILocalTarget.ReadAsync/WriteAsync (full rewrite, ADR 0009 formatting) and keeps the key's scope
    /// marker. Plain → ValuesTarget (removed from SecretsTarget); secret → SecretsTarget (removed from ValuesTarget).
    /// Writing a secret re-checks InspectAsync(SecretsTarget).IsSafeForSecrets → InvalidOperationException, nothing written.
    Task SetPlainAsync(ProjectBinding binding, string key, string value, CancellationToken ct);
    Task SetSecretAsync(ProjectBinding binding, string key, SecretString value, CancellationToken ct);
    Task RemoveAsync(ProjectBinding binding, string key, CancellationToken ct);              // no-op when missing
    Task SetScopeAsync(ProjectBinding binding, string key, ConfigScope scope, CancellationToken ct); // //@global marker
}
public interface ISecretRevealService
{
    Task<SecretString> RevealRemoteAsync(Uri secretUri, CancellationToken ct);
    Task<SecretString?> RevealLocalAsync(ProjectBinding binding, string key, CancellationToken ct);
}

// ---- Health (problems panel, UX1) ----
public sealed record ProblemRow(HealthSeverity Severity, HealthCheckKind Kind, string Message, string? Environment, string? Key, string? Fix);
public sealed record ProblemsReport(IReadOnlyList<ProblemRow> Rows) { int Errors; int Warnings; }   // errors first
public interface IProblemsService                                          // singleton; adapter over Core IHealthService, no rules of its own
{
    Task<ProblemsReport> CheckAsync(string repoPath, CancellationToken ct);
}

// ---- Sync (push/pull previews, drafts) ----
public enum ConflictChoice { KeepLocal, KeepRemote }
public enum PushOrigin { LocalFiles, Draft }
/// Key = (After ?? Before)?.Key, or the SecretName for a CreateSecret awaiting a vault (AwaitsVault). Before/After only plain.
public sealed record ChangeRow(string Key, ChangeKind Kind, ConfigScope Scope, bool IsSecret, string? Before, string? After, string? SecretName, bool AwaitsVault);
/// Base/Local/Remote only plain, else null.
public sealed record ConflictRow(string Key, ConfigScope Scope, bool IsSecret, string? Base, string? Local, string? Remote);
public sealed record PushPreview(ProjectBinding Binding, ConfigEnvironment Environment, PushOrigin Origin, SyncPlan Plan,
    IReadOnlyList<ChangeRow> Changes, IReadOnlyList<ConflictRow> Conflicts, IReadOnlyList<SyncWarning> Warnings);
/// Local/Remote only plain, else null.
public sealed record PullRow(string Key, DiffKind Kind, bool IsSecret, string? Local, string? Remote);
/// Incoming = Remote{Added,Modified,Deleted}; Conflicts = Conflict; LocalChanges = keys Local{Added,Modified,Deleted}.
public sealed record PullPreview(ProjectBinding Binding, ConfigEnvironment Environment, IReadOnlyList<PullRow> Incoming,
    IReadOnlyList<PullRow> Conflicts, IReadOnlyList<string> LocalChanges);
public sealed record ApplyConfirmation(string? TypedEnvironmentName, bool GlobalConfirmed);
public enum ApplyBlock { NothingSelected, Conflicts, VaultChoiceRequired, EnvironmentNotConfirmed, GlobalNotConfirmed }
public interface ISyncWorkflowService
{
    /// Active env only (AD-8), else InvalidOperationException. PlanPushAsync(LocalFiles(includeDeletes)).
    Task<PushPreview> PreviewPushAsync(ProjectBinding binding, ConfigEnvironment env, bool includeDeletes, CancellationToken ct);
    /// PlanPushAsync(IDraftService.ToPushSource(draft)); any env.
    Task<PushPreview> PreviewDraftAsync(RemoteDraft draft, CancellationToken ct);
    /// Core PlanSelection.Select; rows filtered accordingly.
    PushPreview Select(PushPreview preview, IReadOnlySet<string> keys);
    /// NothingSelected (no changes) + Core ApplyGuard mapped 1:1.
    IReadOnlyList<ApplyBlock> Check(PushPreview selected, ApplyConfirmation confirmation);
    Task<ApplyResult> ApplyAsync(PushPreview selected, ApplyConfirmation confirmation, CancellationToken ct);
    Task<IReadOnlyList<AzureResource>> ListVaultsAsync(CancellationToken ct);              // ordered by name
    /// Active env only. From DiffAsync.
    Task<PullPreview> PreviewPullAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct);
    Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, bool force, CancellationToken ct);
    Task<PullResult> PullSelectedAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyCollection<string> keys, CancellationToken ct);
    Task ResolveConflictAsync(ProjectBinding binding, ConfigEnvironment env, string key, ConflictChoice choice, CancellationToken ct);
}
public sealed record DraftKey(ConfigScope Scope, string Key);
public sealed record DraftSecret(string SecretName, SecretString Value);
/// Pending Azure edits of one environment (AD-5). Json/BaseJson never contain secret values. PrintMembers prints only
/// the environment name and counts.
public sealed record RemoteDraft(ProjectBinding Binding, ConfigEnvironment Environment, string BaseJson, string Json,
    IReadOnlyDictionary<DraftKey, DraftSecret> Secrets);
public sealed record JsonDiagnostic(string Message, string? Key, int? Line, int? Column);
public interface IDraftService
{
    Task<RemoteDraft> StartAsync(ProjectBinding binding, ConfigEnvironment env, CancellationToken ct); // export; Base == Json
    RemoteDraft SetValue(RemoteDraft draft, DraftKey key, string value);
    /// Secret name: the existing reference's name (Json, else BaseJson), else
    /// KeyMapper.ToKeyVaultSecretName(KeyMapper.ToStoreKey(scope, service, key)). Json gets {"@kv": name}.
    RemoteDraft SetSecretValue(RemoteDraft draft, DraftKey key, SecretString value);
    RemoteDraft MoveToKeyVault(RemoteDraft draft, DraftKey key);       // the plain value becomes the secret value
    RemoteDraft Remove(RemoteDraft draft, DraftKey key);
    RemoteDraft Revert(RemoteDraft draft, DraftKey key);               // CopyKey(Base → Json), drops its pending secret
    /// Monaco edits; keeps Secrets whose key still holds {"@kv"} with the same name.
    RemoteDraft ReplaceJson(RemoteDraft draft, string json);
    /// FromEditJson on the injected text; no network; messages and keys only, never values.
    IReadOnlyList<JsonDiagnostic> Validate(RemoteDraft draft);
    /// EditJsonPatch.ChangedKeys(BaseJson, Json) ∪ Secrets keys.
    IReadOnlyList<DraftKey> PendingKeys(RemoteDraft draft);
    /// EditedJson(Json with secret values injected via EditJsonPatch.SetSecretValue, BaseJson).
    PushSource ToPushSource(RemoteDraft draft);
    /// Fresh export; KeepRemote: CopyKey(fresh → Json) and CopyKey(fresh → BaseJson) (key no longer pending); KeepLocal: CopyKey(fresh → BaseJson).
    Task<RemoteDraft> ResolveConflictAsync(RemoteDraft draft, string key, ConflictChoice choice, CancellationToken ct);
}
```

### 7.4 State (`AzCfg.Ui.Application.State`, F1 — working implementation, scoped)
```csharp
public sealed class WorkspaceState
{
    public WorkspaceTree? Tree { get; }
    public EnvironmentsSnapshot? Environments { get; }          // null until loaded; Profile null → first run
    public string? SelectedProjectId { get; }
    public event Action? Changed;
    public void SetTree(WorkspaceTree? tree);
    public void SetEnvironments(EnvironmentsSnapshot? environments);
    public void SelectProject(string? projectId);
    public ProjectNode? FindProject(string projectId);
    public void UpdateBinding(string projectId, ProjectBinding binding);   // replaces the node in Tree
}
public enum ProjectMode { Browse, Compare, Sync }
public enum SyncView { Push, Pull, Draft }
public sealed class ProjectSession                               // one per open project tab
{
    public ProjectSession(string projectId);
    public string ProjectId { get; }
    public string? EnvironmentName { get; }                      // selected env
    public ProjectMode Mode { get; }                             // default Browse
    public SyncView SyncView { get; }                            // default Push
    public ConfigFilter Filter { get; }
    public string? SelectedKey { get; }
    public bool JsonView { get; }
    public ConfigurationView? View { get; }
    public CompareSide? CompareLeft { get; }
    public CompareSide? CompareRight { get; }
    public ComparisonView? Comparison { get; }
    public SyncSummary? Summary { get; }                         // cached StatusAsync of the active env (header, sidebar counters)
    public IReadOnlyDictionary<string, RemoteDraft> Drafts { get; } // by env name, OrdinalIgnoreCase
    public event Action? Changed;
    public void SetEnvironment(string name);                     // a different name clears View and Comparison
    public void SetMode(ProjectMode mode);
    public void SetSyncView(SyncView view);
    public void SetFilter(ConfigFilter filter);
    public void Select(string? key);
    public void SetJsonView(bool on);
    public void SetView(ConfigurationView? view);
    public void SetComparison(CompareSide left, CompareSide right, ComparisonView? view);
    public void SetSummary(SyncSummary? summary);
    public void SetDraft(string environment, RemoteDraft? draft, int pendingCount); // null removes
    public RemoteDraft? DraftFor(string environment);
    public int PendingCount(string environment);
    public int TotalPending { get; }
    public void Invalidate();                                    // View = Comparison = Summary = null; drafts kept
}
public sealed class ProjectSessions
{
    public ProjectSession GetOrCreate(string projectId);
    public bool TryGet(string projectId, out ProjectSession session);
    public void Close(string projectId);
    public void InvalidateAll();
    public event Action? Changed;
}
public sealed class ProtectedUnlockState                         // key: env name, OrdinalIgnoreCase
{
    public bool IsUnlocked(string environment);
    public void Unlock(string environment);
    public void Lock(string environment);
    public event Action? Changed;
}
public enum TabKind { Welcome, Project, Settings, Map }
public sealed record TabDescriptor(TabKind Kind, string? ProjectId = null);   // dedupe key
public sealed record WorkbenchTab(Guid Id, TabDescriptor Descriptor, string Title, bool IsDirty, bool IsLoaded);
public sealed class TabsState
{
    public const int MaxLoaded = 8;
    public IReadOnlyList<WorkbenchTab> Tabs { get; }
    public Guid? ActiveId { get; }
    public event Action? Changed;
    public Guid Open(TabDescriptor descriptor, string title);    // existing → activate (title updated)
    public bool RequestClose(Guid id);                           // false → dirty, needs confirmation
    public void ForceClose(Guid id);
    public void SetDirty(Guid id, bool dirty);
    public void Activate(Guid id);                               // loads it; > MaxLoaded → unload the oldest inactive non-dirty
}
public sealed class WorkbenchNavigator(TabsState tabs, ProjectSessions sessions, WorkspaceState workspace)
{
    /// Opens/activates the project tab and applies the optional env, mode and selected key to its session.
    public void OpenProject(string projectId, string? environment = null, ProjectMode? mode = null, string? key = null);
    public void OpenSettings();
    public void OpenWelcome();
}
```

### 7.5 UI shared contracts (`AzCfg.Ui.Shared`, F1)
```csharp
public sealed record TabRegistration(TabKind Kind, Type Component);               // [Parameter, EditorRequired] WorkbenchTab Tab
public sealed record ProjectModeRegistration(ProjectMode Mode, Type Component);   // [Parameter, EditorRequired] ProjectSession Session
public sealed record SidebarSectionRegistration(string Id, string Title, Type Component, int Order);
public enum StatusBarAlignment { Left, Right }
public sealed record StatusBarItemRegistration(Type Component, StatusBarAlignment Alignment, int Order);
public static class UiRegistrationExtensions                                       // duplicate Kind/Mode/Id → InvalidOperationException at registration
{
    public static IServiceCollection AddTab(this IServiceCollection services, TabKind kind, Type component);
    public static IServiceCollection AddProjectMode(this IServiceCollection services, ProjectMode mode, Type component);
    public static IServiceCollection AddSidebarSection(this IServiceCollection services, string id, string title, Type component, int order);
    public static IServiceCollection AddStatusBarItem(this IServiceCollection services, Type component, StatusBarAlignment alignment, int order);
    public static IServiceCollection AddCommands<TContributor>(this IServiceCollection services) where TContributor : class, ICommandContributor; // scoped
}
public sealed record UiCommand(string Id, string Title, string Category, string? Shortcut, Func<Task> Execute, Func<bool>? IsEnabled = null);
public interface ICommandContributor { IEnumerable<UiCommand> Commands { get; } }
public interface ICommandRegistry                                                 // scoped; implemented by P1
{
    IReadOnlyList<UiCommand> All { get; }                                         // contributors + dynamic
    IDisposable Register(UiCommand command);
    Task<bool> ExecuteAsync(string id);                                           // false: unknown or disabled
    event Action? Changed;
}
public static class CommandIds { /* every id of §2.10 + workspace.openFolder, workspace.refresh, project.bind,
    project.settings, env.setup, env.manage, env.makeActive, project.unlock, project.lock, draft.discard,
    sync.pullSelected — const string each */ }
/// Make `environment` active for the project (FR-S6). Implemented by U4; default (F1) shows "not available yet".
public interface IActivationFlow { Task<bool> MakeActiveAsync(string projectId, ConfigEnvironment environment); }
/// Bind / re-bind wizard (FR-W5). Implemented by U1; default (F1) shows "not available yet".
public interface IBindingFlow { Task<bool> BindAsync(string projectId); }
```

---

## 9. Coding rules

General (as in the existing Core/Infrastructure code):
- C# latest: file-scoped namespaces, primary constructors, collection expressions, expression-bodied members,
  pattern matching, `var`. Short methods are one expression; no blank lines inside short methods.
- One type per file (nested record variants such as `ConfigValue.Plain` allowed). Models are immutable `sealed record`s.
- Comments only as XML `<summary>` on public contracts/services with behaviour and error rules.
- Async: `CancellationToken ct` last; no `ConfigureAwait`.
- No abstractions beyond §7; no `static` mutable state; no mock libraries; no packages beyond §6.
- Logs: `ILogger<T>`, only keys, operation titles, exception types. Never values, `PushSource`, `SyncPlan`,
  `RemoteDraft`, tokens.

Application (`AzCfg.Ui.Application`):
- No reference to ASP.NET Core, JSInterop or Fluent (architecture test).
- Calls Core use cases and pure rules; never re-implements them (§5.2). Masks with `SecretPolicy` wherever a local value
  becomes a view model.
- Registrations only in its own area file `<Area>/<Area>Services.cs`.

Razor (`AzCfg.Ui`):
- `.razor` with a short `@code`; `.razor.cs` partial when code > ~80 lines; styles in `.razor.css`, colours/spacing only
  via Fluent tokens or `--az-*` (§2.12). Fluent components per `docs/ui-components.md`; `Size` small where available.
- `[Parameter, EditorRequired]` for required parameters; events `EventCallback<T>`.
- No business logic: IO via `IOperationRunner.RunAsync`, then `switch` on `Success` / `Failed` / `Cancelled`
  (`Failed` → message bar for view-blocking errors, toast otherwise, §2.9).
- Subscribe to state/singleton events in `OnInitialized`, handler `() => InvokeAsync(StateHasChanged)`, unsubscribe in
  `Dispose` (G29). Read operations use a `CancellationTokenSource` cancelled in `Dispose`.
- Secrets: a component keeps only `SecretString?`; `Reveal()` only inside `SecretValue`'s markup; cleared on hide,
  tab change, 30 s (`TimeProvider`) and `Dispose`. A secret typed into a password input lives in a string field only
  while the input is open; on submit it is wrapped into `SecretString` and the field is cleared.
- Commands, tabs, modes, sidebar sections, status items — only via registrations in the feature's `<X>Feature.cs`.

Tests:
- xunit, names `Method_Condition_Result`. Application: real `SyncService`/`ProjectService`/`SetupService`/
  `UserSettingsService` via `AddAzCfg().AddAzCfgInMemory(world)` + temp folders. Components: bUnit 2
  (`BunitContext`, `Render<T>`), `Services.AddFluentUIComponents()`, `JSInterop.Mode = JSRuntimeMode.Loose`,
  `FakeTimeProvider` for timers. Host: `WebApplicationFactory<Program>`.
- Every "Acceptance" item has at least one test, except items marked *manual*.
- Secret sentinel for leak tests: `AZCFG-TEST-SECRET-7f3a`.

---

## 12. Testing

### 12.3 Security invariants (mandatory)
1. A secret value is absent from markup, view models (`ConfigurationView`, `ComparisonView`, previews, rows) and logs
   — before an explicit Reveal and after hide.
2. `PushSource.*`, `SyncPlan`, `RemoteDraft`: `ToString()` and JSON without values.
3. Apply to a protected env without the typed name is impossible in the UI and fails in Core when the gate is bypassed.
4. A conflicting key is never applied; conflicts are removed only by resolution or by deselecting the key (Core
   `PlanSelection`), never by UI code.
5. Without the access token → 401; foreign `Host` → 400; the token is never logged.
6. `--demo` never touches real Azure, `%APPDATA%/azcfg` or real user-secrets.

## 13. Decided questions

| # | Question | MVP decision |
| --- | --- | --- |
| Q1 | Packaging | `azcfg ui` in the dotnet tool (ADR 0016); `dotnet run --project src/AzCfg.Ui` for development |
| Q2 | Per-project environment sets | No: the profile is global, all environments shown |
| Q3 | Binding key | `.csproj` folder for new bindings; an ancestor binding is adopted as is (G4) |
| Q4 | Pull from a protected env into local files | Allowed with a separate warning |
| Q5 | Raw editing of local files | Next iteration; MVP edits values through the inspector |
| Q6 | Cross-process lock CLI ↔ UI | Out of MVP |
| Q7 | Promote | Next iteration; Compare "Copy to right" [S] is the precursor |
| Q8 | Environment rename | Next iteration (with snapshot and binding migration) |
| Q9 | Vault ranking (ADR 0005 step 4) | Next iteration, in Core for CLI and UI |
| Q10 | Light theme | Next iteration (Fluent supports it; tokens already separated) |
| Q11 | Browser E2E (Playwright) | Not planned; the pack smoke checks the JS initializers and the circuit instead (ADR 0016) |
