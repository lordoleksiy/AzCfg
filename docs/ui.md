# AzCfg UI — a tour (1.7.0)

`azcfg ui` is a local web UI shipped in the `azcfg` tool. It runs on `127.0.0.1` with a one-time token and uses the same
sign-in, RBAC roles and user state as the CLI. Every screen below is from `azcfg ui --demo` (an in-memory world, no Azure
needed), so you can follow along: `azcfg ui --demo` opens on the map; for the project
screens press `Ctrl+K`, run **Show welcome**, then recent folder **Shop** → **Orders.Api**.
The command-line reference and the full list of UI features are in the [README](../README.md#ui); design decisions are in
[ADR 0010](adr/0010-ui-architecture-and-hosting.md), [0011](adr/0011-ui-editing-sync-and-secret-safety.md),
[0020](adr/0020-key-centric-model-file-set-duplicates.md) and [0021](adr/0021-file-lens-and-sync-basket.md).

## Launch
`azcfg ui` from a project folder opens that folder and, once the project is bound, its Browse tab without a click; from a repository root it
opens the root and the project you used last there (or the only application project); outside any .NET folder it reopens
the last workspace. `azcfg ui <path>` opens another folder. A second `azcfg ui` reuses the running UI in a new window, which
is an Edge/Chrome app window when one is installed. (`--demo` always starts its own world and ignores the path.)
`azcfg ui --install-shortcut` adds a shortcut to the Start menu and desktop (application menu on Linux, `~/Applications` on macOS).

## Environment map
The home screen: every service in the App Configuration stores × `local` and all environments, also services that are not cloned here.
Choose one, several or all services; **Differences**, **Missing**, **Secrets** and the text box narrow the rows. A cell shows the value or the
secret's name; the inspector shows its scope, label, vault or local file. An environment you cannot read is an unavailable column.
A filter opens the services that match. Plain values of secret-like keys (`…:Password`) are masked.
The map changes nothing and never reads a secret value. **Open project** leads to the project tab of a bound service.

![Environment map](images/ui-map.png)

**Unreferenced secrets** lists, per vault, the secret names not referenced by App Configuration or bound apps. An app may still read
such a secret directly.

![Unreferenced secrets](images/ui-map-secrets.png)

## Welcome
Sign-in state, environments and recent folders. It opens first when no environments are set up; later use **Show welcome** in the
command palette (`Ctrl+K`). The left sidebar holds the workspace tree, the environments, the
resources of the selected project (App Configuration stores, Key Vaults, App Service / Function App remotes) and the
Problems panel (the `azcfg status --check` report).

![Welcome screen](images/ui-welcome.png)

## Browse — keys
A project opens in **Browse**. Each key shows its local value, its value in the active environment and its sync state
(`A` added, `M` modified, `⇣` changed in Azure, `!` conflict), plus badges: `global` (`//@global`), a Key Vault reference,
the number of local copies. Secrets are always masked (`••••••`); Reveal is per key in the inspector and hides itself
after 30 seconds.

The inspector on the right shows the selected key: scope, every local file that holds it (with **Keep this copy** /
**Move to …** when the same key is in two files of one layer, which blocks push of that key until resolved), local and
Azure values with their actions (Edit, Mark as global, Remove, Set secret value, Move to Key Vault) and **Layers**: where
the runtime value comes from (`appsettings.json` → `appsettings.{Env}.json` → user-secrets → bound files), the winner
marked. **Add to push** / **Add to pull** put the key in the Sync basket.

![Browse with a selected key](images/ui-browse.png)

## Browse — File lens
**Tree | File | JSON**: *File* shows the real text of one project file (bound targets and included `appsettings*.json`),
read-only and never filtered — comments, order and `//@global` markers as they are. The gutter marks each key's state; a
click selects the key in the inspector, a selected key scrolls to its line. **Open in IDE** opens the file in your editor.
Changes go only through the structural actions (edit, remove, move), which patch the file in place.

![File lens on appsettings.local.json](images/ui-file-lens.png)

Secret values never reach the browser: user-secrets are masked whole, and so are the separate secrets target,
secret-like keys of a shared `local.settings.json` and the `"value"` of `{"@kv": …}`.

![File lens on user-secrets, every value masked](images/ui-file-lens-secrets.png)

## Compare
Environment ↔ environment or local ↔ environment, as a tree or a JSON diff (for all environments at once see the map). Between environments, secrets (Key Vault references) are compared by secret name, not by fingerprint, so a changed
secret value is not a difference there. Values are never shown. **Link existing** points a missing or different secret at a secret that
is already in the target vault.

To promote keys, run **Promote / Transfer** in the command palette (`Ctrl+K`, found by either word) and choose the source and the target.
**Copy to ‹env›** in the inspector makes a pending edit of the right side: the row shows the new value next to the one in Azure, and the bar
at the bottom has **Review**. Nothing is written before you apply there.

**Prepare transfer** (between two environments only) makes the transfer plan of the two sides in memory and opens it in the Review
plan tab below. **Compare secret values** asks first, then reads the secrets of both environments and marks each secret that
exists on both sides as *same value*, *different value* or *unreadable*; no value is shown or kept. A secret that both sides
reference in the same vault is marked *same secret*; that needs no read.

![Compare local with dev](images/ui-compare.png)

## Review plan
`azcfg ui --review FILE` opens a plan file (ADR 0024) in the **Review plan** tab. It works at the first launch, also with
`--demo`; a second `azcfg ui --review` hands the file to a running UI, which the demo does not accept. **Compare › Prepare
transfer** opens the same tab with a plan made in memory.

Rows are grouped **Needs input**, **Blocked**, **Ready**, **No change** and **Applied** (the rows this tab wrote). Only ready rows
can be selected; a blocked row says why.

- **Needs input:** **Use value** (a typed value, masked for a secret), **Link an existing secret**, or **Keep as plain value** for
  a key that is secret-like by its name only. **Remove input** takes the input back.
- **Stale** (changed in Azure since the plan): the current value is shown; **Plan again** takes what you see now as the new basis.
- **Review and apply** hands the selected rows to the existing Apply review. A selected row that is no longer ready writes
  nothing, and the fresh check is shown.

In a transfer, missing keys are preselected and changed keys are not. Typed values stay in memory and are never written to a file.

## Sync and the basket
**Sync** shows a plan before anything is written: conflicts first (resolve inline with **Keep local**, **Keep remote** or
**Own value**), then the changes and warnings. With an empty basket every change is preselected, as before 1.4.0; with
keys in the basket only those are preselected and the rest is counted ("1 more change outside the basket [Add]").
**Remove** takes a key out of the basket and changes nothing; **Discard** undoes the change. Writes to App Configuration
use etags; protected environments (`prod` 🔒) need the environment name typed before apply.
The Apply review lists every change with what happens to its secret; **✕** removes a change from this apply, and it stays pending.

![Push review with one key in the basket](images/ui-sync-basket.png)

## Migrate App Service / Function App settings
**Sync › Migrate** groups the settings of a bound app: Move to the service, Global candidates, Keep, Already in App
Configuration, Drift. Copying is step 1; removing migrated settings from the app is a separate, explicit step 2.

![Sync › Migrate](images/ui-migrate.png)
