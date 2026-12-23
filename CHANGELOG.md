# Changelog

All notable changes to the `AzCfg` CLI (dotnet tool `azcfg`). Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
versions follow [SemVer](https://semver.org/). Update this file in the same PR as every user-visible change and when
bumping `<Version>` in `src/AzCfg.Cli/AzCfg.Cli.csproj`; the NuGet release notes are taken from the same entry.

## [Unreleased]

### Fixed
- UI Sync: after a partial apply (412) the failed key stays in the basket, marked as failed. It used to leave the basket like an applied key. A
  conflict in App Settings, where nothing is written, now keeps every key in the basket.
- App Settings that changed during an apply: the error, and `failed` in `push --json`, name only the planned keys (`A:B`), not every setting of
  the app.

## [1.7.0]

### Added
- **Plan file** (ADR 0024): an agent, or you, prepares a change, a person completes and approves it, azcfg checks it again and applies it.
  - `promote FROM TO --plan [FILE]` and `edit --set/--unset/--secret … --plan [FILE]` write a plan instead of applying. It never holds a secret
    value; a value that is not known yet stays empty (`edit --set KEY --plan`).
  - `plan --in FILE [--json]` compares the plan with Azure now and writes nothing. Exit code 1 unless every row can be applied.
  - `push --in FILE [--key …]` applies it. It asks for missing values, secrets hidden; `--yes` and `--json` refuse instead. `--plain KEY` keeps a
    value whose key only looks like a secret as a plain setting.
  - `ui --review FILE` opens the new *Review plan* tab, also in a UI that is already running.
- **A stale plan is refused.** If a key or a secret of the plan changed in Azure after the plan was made, nothing is written, neither to
  App Configuration nor to Key Vault. Applying the same plan twice never writes a second version of a secret.
- UI Compare: **Prepare transfer** opens the missing and changed keys as a plan in the *Review plan* tab. Changed keys are not preselected.
- **Compare secret values** of two environments: `diff A B --secret-values` and a button in Compare. It reads the secrets, only on request, and
  answers *same*, *different* or *unreadable*; no value is shown.
- `diff`, Compare and the map mark environments that reference the same secret in the same vault.
- Every plan, also `push`, warns when a plain value is replaced with a Key Vault reference (`plainValueReplaced`).
- Agent skill: a recipe to prepare a plan and hand it to a person.

### Changed
- `promote --in` with `--changed` or `--with-global` warns that it does not see changes made in the target since the export, and points to `--plan`.

## [1.6.1]

### Added
- UI: **Promote / Transfer** in the command palette (`Ctrl+K`, found by either word). It asks for the source and the target environment, unless
  the project already compares two, and opens Compare on them. Nothing changes until you copy a key, review and apply.

### Fixed
- UI Compare: a filter that matches only equal keys no longer says "No keys match". With *Differences only* on, it offers to show the equal keys.
- UI Compare: after *Copy to ‹env›* the pending edits of the right side are visible: the row and the inspector show the pending value, and the
  bar with *Review* appears also when another environment is selected in the header. *Review* opens the edits of that environment.
- Agent skill: `promote --changed --in` does not detect keys changed in the target since the export; the skill now says to export again
  right before applying.

## [1.6.0]

### Added
- **Environment map**, the new home screen of `azcfg ui`: every service in the App Configuration stores × `local` and all environments, also
  services that are not cloned or bound here. Choose one, several or all services, filter by differences, missing keys, secrets or
  text, inspect a cell, open the project of a bound service. The map is read-only and never reads a secret value: secrets are compared by
  name ("same reference"). A store without access shows as an unavailable column; the rest still works.
- *Unreferenced secrets* on the map: per vault, the names not referenced by App Configuration or bound apps.
- `azcfg diff --services [NAMES]`: the same map in the CLI, with `--json`; needs no bound project. `--same` lists equal keys too.
- `azcfg ui --install-shortcut` / `--remove-shortcut`: a per-user launch shortcut (Start menu and desktop on Windows, application menu on
  Linux, `~/Applications` on macOS).
- Agent skill: a recipe for checking keys across several services at once.

### Changed
- `azcfg ui` starts on the map when environments are set up; Welcome opens from the command palette.

### Removed
- UI: Compare › Matrix, replaced by the map. Copying, linking and setting a missing key stays in the pairwise Compare.

### Fixed
- UI: closing a project tab while its key grid was still loading no longer logs an error or fails the tab.

## [1.5.0]

### Added
- `promote --changed` also takes keys whose value differs in the target; `promote --with-global` also takes the source's `global`
  keys (the global confirmation applies). A key removed in the editor is left alone in the target, never deleted.
- Every secret change of a push plan names its action (*new secret*, *new version*, *link to existing secret*) with the vault and secret
  name. `--json` gets the optional fields `secretAction`, `vault`, `renamedFrom`, `pendingKey` and `pendingScope`; `secretName` is
  also filled for references.
- Warning `secretShared`: a new version of a secret that other keys reference names those keys.
- UI, Compare: *Link existing* points a missing or different secret at a secret of the target vault, with name suggestions
  ([#110](https://github.com/lordoleksiy/AzCfg/issues/110)).
- UI, Apply review: larger, shows key, scope, value and secret action, and single changes can be removed from this apply and restored
  ([#94](https://github.com/lordoleksiy/AzCfg/issues/94)). A new secret in the push review can be switched between a new secret and a link.

### Changed
- **Behaviour change:** a new local secret whose value equals a secret that this service or `global` already references in the environment
  is pushed as a link to that secret, so renaming a key no longer creates a duplicate secret. The plan shows it; `azcfg edit` or
  the UI creates a separate secret instead.
- **Behaviour change:** a disabled Key Vault secret is no longer treated as missing: writing to its name is a new version and needs
  `--overwrite-secrets`; the error for a reference to it says that it is disabled.

### Fixed
- Two keys referencing one secret: a push could attribute the change to the wrong key.
- UI: applying a part of the pending edits no longer drops the rest of them.

## [1.4.2]

### Changed
- **Behaviour change:** a pull without a snapshot (first pull, after `config set project.service`, lost state) no longer
  removes or changes local keys silently. `azcfg pull` lists them and asks; `pull --json` returns a blocked result
  (`blockReason: "unmanagedLocalKeys"`, names in `localChanges`) with exit 1. `--yes` or `--force` continues. The UI asks the same.
- **Behaviour change:** a new secret-like key (`...:Password`, `...:ConnectionString`) of a shared `local.settings.json` is pushed as
  a new Key Vault secret plus a reference, not as a plain value. `push|plan --plain <KEY>` (UI: *Keep as plain value*) keeps it plain.
- `config get|set|list`, `ignore *` and `status --check` find the project's binding like `pull`: also from the repository root and
  for a binding the UI made.

### Added
- `push|edit|promote --overwrite-secrets`: a push that would write a Key Vault secret whose name already exists (or cannot be
  checked) warns (`secretExists`) with the vault and secret name and needs this flag, or a separate answer to the prompt; `--yes`
  alone is refused. The UI has its own checkbox in the apply dialog.
- `--json` entries carry `contentType` and `tags` when the setting has them.
- Agent skill: recipes for repositories with several services and for a blocked pull, more search words; README *Use it with an
  AI agent* with permissions, limits and troubleshooting. A test keeps the skill's commands in step with the CLI.

### Fixed
- Updating a setting keeps its App Configuration tags and content type.

### Security
- Plain values under secret-like keys are `"***"` in plan and diff output, including `--json`.
- On Linux and macOS the files of the user state (fingerprint key, snapshots, `ui/host.json`) are readable only by the user.
- The publish workflow pins its GitHub Actions to commit SHAs.

## [1.4.1]

### Added
- `azcfg ui [PATH]`: opens `PATH` (default: the current directory) as the workspace and selects its project; from inside a
  project's subfolder it opens that project; outside any .NET folder it reopens the last workspace.
- UI: after a folder opens, the project of the launch path, else the last project selected in that folder, else the only
  application project is opened (Browse on its active environment); an unbound one is only selected.
- A second `azcfg ui` reuses the running UI and opens the path in a new window instead of starting another server.
- The UI opens as an app window of Edge or Chrome when installed (else the default browser).
- Agent Skill `skills/azcfg/SKILL.md` for AI coding agents (Claude Code, Codex, Copilot, Cursor and others): drive azcfg
  through `--json`, read before writing, ask before writes to Azure, no `--confirm` for protected environments, no secret
  values. Install with `npx skills add lordoleksiy/AzCfg --skill azcfg` (README, *AI agents*). Docs only, no CLI change.

### Changed
- CLI and UI resolve the same binding: `azcfg pull` (and every environment command) from a repository root or a project folder
  uses the binding the UI made for the project (its folder's, or an ancestor's pointing at it) instead of binding anew;
  several differently bound projects under the folder are an error naming `--project`.
- Faster UI views over Key Vault references: secret fingerprints are cached for the process (versioned references once,
  versionless ones re-read only when the secret changed, one list call per vault), reads run in parallel; Refresh bypasses
  the cache. Secret values are never cached.

### Security
- Pins `Microsoft.Extensions.Validation` 10.0.16 (GHSA-rqwp-67g9-2w53 in 10.0.15, pulled in by Fluent UI).

## [1.4.0]

### Added
- UI Browse: **File** presentation (Tree | File | JSON) - the real text of a project file (bound targets and included
  `appsettings*.json`), read-only, never filtered, comments kept (ADR 0021). Gutter marks from the key model (added,
  modified, changed in Azure, conflict, duplicate, problem, pending edit, unmanaged, overridden, global); a click selects
  the key in the inspector and a selected key scrolls to its line. Secret values (user-secrets, a separate secrets target,
  secret-like keys of a shared `local.settings.json`, `"value"` of `{"@kv": …}`) are replaced by `"***"` on the server
  before the text reaches the browser. Explorer file rows open the file in the lens. "Open in IDE" from the lens.
- UI Sync: a **basket** per environment and lane (push, pending edits, pull), kept for the session. Add keys from the File
  lens or the inspector; the review then preselects only the basket's keys, shows "N more changes outside the basket
  [Add]" and the basket keys that are no longer changed. **Remove** takes a key out of the basket (nothing changes);
  **Discard** undoes the change (push: pulls the key; pending edits: reverts it). A key in two lanes is flagged. After
  apply, applied keys leave the basket and keys that failed (412) stay marked. An empty basket behaves as before.

### Changed
- UI Browse: the File lens replaces the synthesized "Local JSON"; the JSON presentation shows Azure only.

## [1.3.0]

### Added
- UI Browse: a key-centric view (ADR 0020). Each key shows its sync state, every local copy with file and line, and
  "overridden by <file>" when another layer wins (never a blocker). Unmanaged keys of tracked `appsettings.json` are
  visible (muted); a case-only difference between keys is a per-key warning, problem and duplicate badges.
- UI: duplicate keys within one runtime layer (values / secrets target, `appsettings.json` / `appsettings.local.json`)
  are resolved in place - Keep this copy or Move to a file - with format-preserving patches, a stamp check before any
  write, and secrets never moved into a tracked file. Sync shows "Resolve duplicate" on a blocked key.
- UI: conflicts resolve inline - Keep local, Keep remote or Own value. Project settings show the project file set with
  a role per file, include/exclude for non-bound files and "Reset to default" (stored per user in `projects.json`).
- UI: "Open in IDE" for a file copy (not for user-secrets).

### Changed
- Push is blocked for a key duplicated in a file the user explicitly included in the project file set, as it already was
  between the values and secrets targets (`duplicateLocalKey`, additive; existing `--json` fields and exit codes unchanged).

## [1.2.0]

### Changed
- Pull, `pull --key` and conflict resolution now patch every local file in place (`appsettings.local.json`, user-secrets,
  `local.settings.json` › `Values`) instead of rewriting it: comments, key order, trailing commas, BOM and other
  sections stay byte-identical, flat `"A:B"` and nested keys are both found, and new keys follow the file's form
  (ADR 0019). Writes go through a temp file, so a failure never leaves a half-written file. A file that cannot be
  patched safely blocks the pull with the reason and is never written. `local.settings.json` gets no `//@global` markers.
- UI: a view is built from one App Configuration read and one Key Vault pass (was three and two); a local edit does not
  read App Configuration again.

### Added
- UI: a local edit of a file that changed outside azcfg since it was read is refused with "File changed outside azcfg ·
  Reload" instead of overwriting it; Reload shows the new content, drafts are kept.
- Core: `ISyncService.InspectAsync` (remote configuration, diff and summary from one read), `LocalFileStamp`.

## [1.1.1]

### Added
- UI: Browse › Add key › Key Vault reference suggests the names of the secrets in the environment's Key Vault (the bound
  vault, else the vault most references of the environment use) and filters them as you type. Only names of enabled secrets
  are listed — never values or versions. A name that is not in the list can still be typed and is checked before the plan;
  if the vault cannot be listed (no permission, missing vault) the picker shows the error and the field stays free text.

## [1.1.0]

### Added
- Push: a new key that exists only in user-secrets (a separate secrets target) is created as a Key Vault secret and added
  to App Configuration as a Key Vault reference — its value never reaches App Configuration, plans, logs or `--json`
  (ADR 0018). A key in user-secrets that is still a plain value in Azure stays plain with a `secretKeyStoredPlain` warning.
- Edit JSON: `{ "@kv": "<name>" }` (or a full secret URI) without `"value"` references an **existing** secret; the
  secret's existence is checked, a missing secret or vault fails the plan naming the key.
- Deleting global keys: remove the key from `@global` in edit JSON, or `push --delete --key global:<Key>`; always with the
  global confirmation. A local delete of a global key otherwise gives a `deleteSkipped` warning.
- UI: Sync › Push marks new secrets and references with a Key Vault badge; Browse › Add key can add a Key Vault reference;
  Browse › Delete works on global keys (with the global confirmation).

### Fixed
- A key present in both the values file and user-secrets no longer crashes `diff`, `status`, `plan`, `push` or `pull`: the
  user-secrets copy is used, a `duplicateLocalKey` warning names both files, and pushing that key is refused until one copy
  is removed (`--json`: only the new warning/blocker value, no new fields, same exit codes).
- `{ "@kv": "<name>" }` for a key without a known secret is no longer silently dropped from the plan.
- UI: Edit local / Remove local / Mark as global on an `appsettings.json` values target patch the file in place (comments
  kept) instead of failing; Mark as global is not offered for `local.settings.json`; a secret-like key added only to
  `local.settings.json` is masked in Browse as in Layers.

## [1.0.1]

### Fixed
- Sign-in no longer requires the Azure CLI: `DefaultAzureCredential` now excludes the Azure CLI credential (a stale `az`
  token caused 401s) and falls back to an interactive browser sign-in. Error, health (`fix: azcfg status`) and UI hints no
  longer tell users to run `az login`.
- UI: the key row "⋯" menu no longer opens off-screen near the right/bottom edge of the window.

## [1.0.0]
### Added
- UI: remotes (ADR 0014, amendment 3). A project with bound App Service / Function App remotes gets a remote picker in its
  header (App Configuration · App settings of ‹app›); Browse shows an app's settings read-only; Compare offers
  `env@remote` sides (e.g. `dev@func` ↔ `dev`).
- UI: "Add App Service / Function App…" binds a discovered app to an environment of the project; the RESOURCES sidebar
  lists the bound apps.
- UI: Sync › Migrate — the workspace's App Settings grouped into Move to ‹service› · Global candidates · Keep · Already in
  App Configuration · Drift. Copy the checked settings into App Configuration (step 1; global candidates go to `global:`
  with the global confirmation), "Mark Keep" to leave a setting in App Settings, and a separate "Remove migrated from App
  Settings…" (step 2, restarts the app, protected environments need the typed name). Nothing is deleted automatically.
- UI Problems: `MigrationCandidate` → "Review migration", `RemoteDrift` → Compare of the app and App Configuration.
- `status --check --json`: migration findings carry `remote`; `RemoteDrift` has a `fix` (`azcfg diff env@remote env`).
- `--demo`: two Function Apps and a web app with settings in every migration group.
### Changed
- `promote env@remote env` (migration step 1) no longer opens the editor: it plans the settings App Configuration does
  not hold yet (`--key`, `--global` as before) and applies them like `push`; `--json` needs `--yes` and prints the result.
### Fixed
- Migration step 1 copies a Key Vault reference as the same reference; before, `promote env@remote env` asked for the
  secret value (and failed with "null or non-scalar value" when it was left empty).

## [0.10.0]
### Added
- Remotes (ADR 0014, amendment 2): App Service and Function App application settings as a remote next to App
  Configuration. Bind one per environment with `azcfg config set project.remote.<name>.<env> <resource-id>[@<slot>]`,
  keep platform or local keys with `config set project.remote.<name>.keep <patterns>`, and use `--remote <name>` on
  `pull`, `status`, `diff`, `plan`, `push` and `edit`; `env@remote` works in `diff` and `promote`.
- Migration into App Configuration in two steps: `diff dev@app dev` groups settings into Move to service, Global
  candidates, Keep, Already there and Drift; `promote dev@app dev [--key <p>] [--global]` copies them (step 1);
  `promote dev@app dev --delete` removes the migrated keys from the app and restarts it (step 2, protected environments
  need the typed name). Nothing is deleted automatically.
- `status --check` reports `MigrationCandidate` (Info) and `RemoteDrift` (Warning) for bound remotes.
- Platform settings (`WEBSITE_*`, `FUNCTIONS_*`, `AzureWebJobs*`, `APPLICATIONINSIGHTS_*`, `SCM_*`) are never read into
  sync or migration; Key Vault references move as references, never as secret values.
### Fixed
- `--json` outputs printed configuration values as `{}`: plain values are now strings, Key Vault references
  `{"secretUri": …}`, resolved secrets `"***"`.

## [0.9.0]
### Added
- Values target `appsettings` (ADR 0017): App Configuration **values** (never secrets) in the project's own, usually
  git-tracked `appsettings.json` or `appsettings.{Name}.json`:
  `azcfg config set project.values appsettings:<project>[#<file>]`; `azcfg.json` targets accept `appsettings` and an
  optional `"file"`. It is values-only: never accepted as a secrets target, Key Vault references still go to the
  secrets target.
- Custom git-ignored file name for `appsettings-local`: `config set project.values appsettings-local:<project>#<file>`.
- Managed keys only: pull writes and removes only keys that exist in Azure (service + global) or in the last pull;
  framework keys such as `Logging` and `AllowedHosts` are never touched and never block a pull. `plan`/`push` list them
  as "local only, not pushed" (`localOnly` in `--json`); they are pushed only when selected with `--key` or the UI checkbox.
- In-place patch: the tracked file keeps its comments, formatting, key order, trailing commas and `//@global` markers;
  a file that cannot be patched safely blocks the pull with the reason (`blockReason: targetNotPatchable`) and is never
  rewritten.
- Pull/use warnings `TrackedFileChanged` ("commit or revert appsettings.json"), `SecretLikeKeyInTrackedFile` (a plain
  value under a secret-like key) and `SecretKeyInTrackedFile` (a file value of a Key Vault key is ignored, never pushed).
- `pull`/`use` of a protected environment into a tracked file need the typed environment name (`--confirm <ENV>`;
  `blockReason: environmentNotConfirmed` in `--json`).
- `status --check`: an **Info** group (never fails the check), `TargetNotConventional` (Info: the binding differs from
  the recommendation for the project kind) and `LocalTargetNotLoaded` (warning: `appsettings.local.json` or a custom file
  not referenced in the project's `*.cs`, user-secrets without `UserSecretsId`, `local.settings.json` in a
  non-Functions project).
- Project kinds (web, worker, Azure Functions isolated and in-process) detected from the `.csproj`; recommended targets:
  Functions → `local.settings.json` for values and secrets, web/worker → `appsettings.local.json` + user-secrets.
- UI: inspector **Layers** section — where the selected key's runtime value comes from (`appsettings.json` →
  `appsettings.{Runtime}.json` → user-secrets → bound targets, the winner marked, the last pull from Azure as a reference
  row) with a runtime environment picker; secrets shown only masked.
- UI: every config file row in the explorer is clickable — a sync target opens Browse filtered to that file, any other
  `appsettings*.json` opens Browse with a **Layers** filter showing that file's keys.
- UI bind wizard: `appsettings.json` offered for values (never for secrets); recommended targets preselected with a
  one-line reason. Problems panel shows the Info group with a **Rebind…** action.

## [0.8.0]
### Added
- UI explorer: filter box (palette "Filter projects", `Esc` clears) and **Apps** · **Bound** · **Shared** chips, saved per
  workspace; "No projects match" empty state with Clear.
- UI explorer: the bound values/secrets target files are highlighted with `values`/`secrets` badges; clicking one opens
  Browse showing only that file's keys. The `azcfg.json` that applies to a project (also from an ancestor folder) has its own row.
- UI key grids (Browse, Compare): resizable columns (drag the header edge, double-click resets) and a column chooser
  (right-click the header); new optional **Source** column; Browse **Source** filter shown as a removable chip.
- UI layout (column widths and visibility, sidebar/inspector widths, explorer filter) is remembered in `ui/layout.json`
  under the azcfg state folder.

## [0.7.2]
### Fixed
- `azcfg ui` still showed only the background when connected to Azure: resolving the secret fingerprinter inside the
  Blazor circuit deadlocked on the fingerprint key read. Affected 0.6.0–0.7.1 (`--demo` was not affected).

## [0.7.1]
### Fixed
- `azcfg ui` from the installed tool showed a blank page (Fluent UI scripts were not loaded). Affected 0.6.0 and 0.7.0.

## [0.7.0]
### Added
- Project manifest `azcfg.json` (ADR 0012, amendment 2): the shared, git-tracked half of the binding (service, values and
  secrets targets, per-environment vaults), names and paths only, never a value. Strict schema, searched from the project
  folder upward to the git root. A project without a saved binding but with a manifest is bound from it, no wizard.
- `azcfg config set project.shared true` writes the manifest from the current binding; `config list|get` show
  `project.shared`. Changes to `project.service|values|secrets|vault.<env>` of a shared project also update `azcfg.json`
  and print "Shared via azcfg.json — commit it.". The first interactive `pull`/`use` offers to save `azcfg.json` for the team (default no; `--yes`
  and `--json` never write it).
- `status --check`: `ManifestInvalid` (error: unreadable file, schema error, unsupported version) and
  `SecretLikeKeyInTrackedFile` (warning: a git-tracked `appsettings*.json` has a value under a secret-like key; names
  only, skipped outside git).
- UI: **Share with team…** in the project panel, a "shared (azcfg.json)" badge, projects with a manifest open as bound, and an explicit **Apply azcfg.json** when a bound project differs from it.

## [0.6.0]
### Added
- `azcfg ui` — preview: a local web UI (Blazor Server on `127.0.0.1`, one-time browser token) for browsing, comparing
  and syncing the configuration of a workspace. Options: `--port N`, `--no-browser`, `--demo[=empty]` (in-memory demo
  world, no Azure), `--json` (prints `{ "url": … }` and keeps running). Same user state and auth as the CLI (ADR 0016).
- UI: Problems panel — the `status --check` report in the sidebar and the status bar, with actions per finding.
- UI: consistency matrix in Compare (keys × all environments, gaps only) and "Copy from ‹env›" / "Copy to right" into the
  target environment's draft; secret values are never copied, a new value is typed instead.
- UI: `local.settings.json` (Azure Functions) is a writable values/secrets target, as in the CLI since 0.5.1.

## [0.5.1]
### Added
- Azure Functions `local.settings.json` as a local target (`local-settings`), offered for Functions projects
  (`<AzureFunctionsVersion>`): only the `Values` section is read and written, as a flat dictionary with `A:B` keys;
  other sections (`IsEncrypted`, `Host`, `ConnectionStrings`) are kept; a missing file is created. Secrets are written
  there only when the file is git-ignored, as for `appsettings.local.json`. No `//@global` markers in this file: all
  its keys are service keys. `azcfg config set project.values|secrets local-settings` accepts it.

## [0.5.0]
Stable release of everything in `0.5.0-preview.1` below, plus:
### Changed
- `status --check`: each environment in `--json` gains `access` (`ok`, `authRequired`, `forbidden`, `unreachable`);
  `reachable` stays. A sign-in, 403 or network failure is described with the fix (`az login`, the required role)
  instead of the exception type name.

## [0.5.0-preview.1]
Prerelease: install with `--prerelease` (or `--version 0.5.0-preview.1`). Not yet verified against real Azure.
### Added
- `azcfg status --check`: Azure sign-in, access to each environment, git-ignored secrets/values targets, Key Vault
  references to missing secrets (metadata only, values are never read), keys missing in some environments, binding
  mismatches; each finding has a fix command. Exit code 1 on errors; `--json` prints the report (ADR 0013 amendment).
- Editable project settings: `azcfg config list|get|set project.*` (`service`, `values`, `secrets`, `vault.<env>`;
  `active`, `ignore` read-only). Changing the service clears the active environment and its snapshots (ADR 0014).
### Changed
- `status --check`: local target checks (git-ignored secrets/values, missing target projects) also run when not signed in
  to Azure; a Key Vault secret that is disabled counts as missing; the fix for a missing global key is `azcfg edit --global`.
- `plan`/`push` warn (human output only) when no environment has been pulled, e.g. right after changing the service.
- `project.vault.<env>` accepts only a root https URI; `--service` is compared case-sensitively.
- `pull`/`use --service X` on a project bound to another service fails with the `config set project.service` command
  instead of silently ignoring `--service`.
- CI runs build, tests and `dotnet format` on pull requests; NuGet publishing skips an already published version.

## [0.4.0]
### Added
- `azcfg status`: active environment, local/remote change counters, conflicts, blocked keys, warnings (ADR 0013).
- `azcfg diff`: local ↔ env, env ↔ env, `--same`, `--missing --all` (exit code 1 when keys are missing). Local
  secrets (user-secrets, or secrets of the active environment) stay hidden even against an environment without them.
- `--key <pattern>` for `pull`/`plan`/`push`; per-key conflict resolution with `pull --key K --force` (keep remote)
  and `push --key K --force` (keep local; nothing is recorded until the push is applied). `pull --key` leaves keys
  that were added locally and never pushed; blank patterns and a bare `global:` are rejected.
- `edit --set/--unset/--secret` (with `--global`) patch the config without an editor; `--set` on a global key adds a
  service override (`--global --set` on a service key sets the global value).
### Changed
- `use` lists blocking keys, asks before overwriting unmanaged local keys on first activation (`--yes`) and before
  writing a protected environment's secrets locally (`--confirm <ENV>`). When the active environment cannot be read
  to check for local changes, `use` asks before switching (`--json`: refused as `unverified`; `--force` skips the check).
- `edit` no longer reverts remote changes made after the export.

## [0.3.1]
### Fixed
- Any `appsettings*.json` is detected and local files are matched case-insensitively.

## [0.3.0]
### Added
- Label per environment prompt in `init`, `//@global` markers in local files, indented JSON output,
  `gitignoreLocalFiles` setting (ADR 0009).
### Changed
- Only real local targets are offered (class libraries and test projects are skipped).

## [0.2.0]
### Added
- Environment modes (store per environment / label per environment), local ignore (`azcfg ignore`), `--delete` for push,
  `azcfg config`, `--service` for `pull`/`use` (ADR 0008).
### Changed
- `push` is upsert by default (no remote deletes).

## [0.1.0]
### Added
- Initial release: `init`, `pull`, `use`, `plan`, `push`, `edit`, `promote`, `--json`.
