# AzCfg

Local manager for Azure App Configuration and Key Vault for .NET developers: two-way sync of configuration
between Azure and your local files (user-secrets, `appsettings.local.json`, `local.settings.json` for Azure
Functions) and JSON editing of App Configuration, plus migration of App Service / Function App settings into App
Configuration. Ships as the `azcfg` dotnet tool with a local web UI (`azcfg ui`).

- Pull an environment's config (App Configuration keys + Key Vault secrets) into your local files.
- Change values locally, review the diff with `plan`, apply it with `push`.
- Edit a whole environment as one JSON document in your editor.
- Promote new keys from one environment to another.
- Move the Application settings of App Services and Function Apps into App Configuration, step by step.
- Secret values never land in git-tracked files, plans, logs or `--json` output.

## Install

Requires the .NET 10 SDK or runtime.

```bash
dotnet tool install --global AzCfg
azcfg --help
```

Update to the latest version:

```bash
dotnet tool update --global AzCfg
```

Prereleases (e.g. `0.5.0-preview.1`) are installed only on request:

```bash
dotnet tool update --global AzCfg --prerelease
```

Uninstall:

```bash
dotnet tool uninstall --global AzCfg
```

## Use it with an AI agent

Install the azcfg skill into your project, then ask your agent in plain words:

```bash
npx skills add lordoleksiy/AzCfg --skill azcfg
```

> Which keys are missing in stage? Check every service in this repository.

The agent reads config through `--json`, shows you the plan and asks before it changes Azure. More in
[AI agents](#ai-agents).

## Authentication

azcfg authenticates only through `DefaultAzureCredential`. The Azure CLI credential is excluded (a stale `az` token
caused 401s), so no extra tool is needed: the chain tries environment variables, workload identity, managed identity,
Visual Studio, VS Code, Azure PowerShell and `azd`, and finally opens an interactive browser sign-in. The first command
(or Retry in the UI) that needs Azure opens the browser; the sign-in is not cached between runs.

### Required Azure RBAC roles

| Resource | Read (`init`, `pull`, `use`, `plan`) | Write (`push`, `edit`, `promote`) |
| --- | --- | --- |
| App Configuration store | App Configuration Data Reader | App Configuration Data Owner |
| Key Vault (secrets) | Key Vault Secrets User | Key Vault Secrets Officer |
| App Service / Function App settings (`--remote`) | Website Contributor on the app (`Microsoft.Web/sites/config/list/action`) | Website Contributor on the app (`Microsoft.Web/sites/config/write`); slots the same |

Checking and applying a [plan file](#10-plan-files-prepare-check-apply) (`plan --in`, `push --in`) needs the read roles for the check and the write roles
for the apply; the check only lists the names of the vault's secrets (Key Vault Secrets User is enough) and **never reads a secret value**.
`diff --secret-values` is the one exception: it reads the secrets of both environments (Key Vault Secrets User) and appears in the Key Vault logs.

`init` also lists App Configuration stores through Azure Resource Graph, so the account needs Reader on the
subscriptions that hold them (or add a store endpoint manually).
Discovering App Service / Function App remotes uses Resource Graph too, so the account needs Reader on the
subscriptions that hold the apps.

## Key conventions

- Service keys: `<service>:<Key:Path>` (e.g. `orders-api:Db:Host`); shared keys: `global:<Key:Path>`.
- `pull` merges `global:*` with `<service>:*`, strips the prefix, and service keys win over global ones.
- `push` writes to the service scope by default; global keys are changed only when they are marked as global
  locally (see [Global keys](#global-keys-in-local-files)) and always ask for confirmation.
- Key Vault references appear as `{ "@kv": "secret-name" }`; adding `"value"` creates or updates the secret.
  Secret names use `--` instead of `:`.

## Workflows

Run commands from your project folder (or pass `--project <PATH>`). Every command accepts `--env <ENV>`,
`--project <PATH>`, `--yes` and `--json`.

### 1. One-time setup

```bash
azcfg init                                   # choose the mode, discover stores/labels, name environments
azcfg config list                            # show the saved settings
azcfg config set env.dev.label Development   # fix a setting without re-running init
```

Settings are per user (not stored in the repo): `mode`, `defaultLabel`, `gitignoreLocalFiles`,
`env.<name>.endpoint`, `env.<name>.label`, `env.<name>.protected`.

Project settings (the binding created by the first `pull`/`use`, also per user) are `project.*` keys, shown by
`config list` inside a bound project:

```bash
azcfg config set project.service orders-api                  # rebind to another service (clears the active env)
azcfg config set project.values appsettings-local            # <target>[:<project path>][#<file>]
azcfg config set project.values appsettings:src/Api          # values in the tracked appsettings.json (see below)
azcfg config set project.values appsettings-local:src/Api#appsettings.mine.json   # custom git-ignored file
azcfg config set project.secrets user-secrets:src/Api/Api.csproj
azcfg config set project.vault.dev https://my-kv.vault.azure.net/
azcfg config set project.vault.dev ""                        # unset
```

Targets: `user-secrets`, `appsettings-local`, `local-settings` (Azure Functions) and `appsettings` (values only, see
[Values in `appsettings.json`](#values-in-appsettingsjson)). `#<file>` picks the file name: `appsettings.json` (default) or
`appsettings.<Name>.json` for `appsettings`, any git-ignored `*.json` for `appsettings-local`. Changing a target does not
move data: run `azcfg pull --force` to fill the new one. A secrets target must be git-ignored. `project.active` and `project.ignore` are read-only (use `azcfg use`
and `azcfg ignore`). `pull`/`use --service X` on a project bound to another service fails with the
`config set project.service` command to run.

### 2. Get the config of an environment

```bash
azcfg use dev                     # pull dev into the local targets and make it the active environment
azcfg pull --service orders-api   # first pull when the service cannot be detected from the project
azcfg pull                        # re-pull the active environment (--env <ENV> for another)
azcfg pull --yes                  # first pull: overwrite local keys azcfg never wrote, without asking
azcfg pull --force                # overwrite local changes that were not pushed
azcfg pull --key "Db:*"           # pull only the matching keys of the active environment (repeatable)
azcfg pull --key Db:Host --force  # resolve one conflict by keeping the remote value
```

The first pull of a project (also after its service was changed) lists the local keys it would remove or change and asks;
`--yes` skips the question. With `--json` it writes nothing and returns `"blockReason": "unmanagedLocalKeys"` with exit code 1.

`use` is safe by default: it lists the blocking keys when local changes would be overwritten, asks the same question on the
first activation and, for a protected environment, before secrets are
written to local files (`--confirm <ENV>` skips it). `pull` and `use` of a protected environment into a tracked
`appsettings*.json` always need the typed name (`--confirm <ENV>`). With `--json` it never prompts and reports the refusal as data.

On the first pull azcfg binds the project to a service and to local targets: user-secrets (outside the repo)
or `appsettings.local.json` next to the `.csproj`; for Azure Functions projects also `local.settings.json` (see below).
Only application projects are offered as targets — class libraries and test projects are skipped.
Recommended per project kind (detected from the `.csproj`): Azure Functions → `local.settings.json` for values and
secrets; web apps and workers → `appsettings.local.json` for values, user-secrets for secrets.

### 3. Change config and push it back

```bash
# edit your user-secrets / appsettings.local.json as usual, then:
azcfg plan                 # show what pushing the local files would change
azcfg push                 # add and update changed keys (never deletes)
azcfg push --delete        # also delete remote keys that you deleted locally
azcfg plan --key "Db:*"    # plan/push only the keys matching a pattern (`*`, optional `global:`; repeatable)
azcfg push --key Db:Host --force   # resolve one conflict by keeping the local value
```

Writes use etags, so a key changed remotely since your last pull is reported instead of overwritten.

- **New secrets.** A key that exists only in user-secrets (a separate secrets target) is pushed as a new Key Vault secret
  plus a Key Vault reference in App Configuration (`Add secret` in the plan); the value never goes to App Configuration.
  A key that is already plain remotely stays plain and gets a `secretKeyStoredPlain` warning.
  In a shared `local.settings.json` the same holds for new keys with a secret-like name (`Password`, `ConnectionString`, ...);
  `--plain <KEY>` (on `plan` and `push`) pushes such a key as a plain value.
- **Existing secrets.** When a new secret's name already exists in the vault (or that cannot be checked), the plan has a
  `secretExists` warning with the vault and secret name. Writing a new version of it needs `--overwrite-secrets` (`push`, `edit`,
  `promote`) or a separate answer to the prompt; `--yes` alone is refused with exit code 1.
  A disabled secret counts as existing.
- **Secret actions.** The plan names what happens to every secret, with `vault/secret`: *new secret*, *new version* or *link to existing
  secret* (only a reference is written). When a new version changes other keys too, a `secretShared` warning names them.
- **Renamed keys.** A new local secret with the same value as a secret this service or `global` already references in the environment is
  linked to that secret instead of being copied. To create a separate one, use `azcfg edit` with `{ "@kv": "<new name>", "value": "..." }`
  or switch the row in the UI. The old key is deleted only with `--delete`.
- **Global deletes.** A global key deleted locally is never deleted by accident: `azcfg push --delete --key global:Logging:Level`
  (or removing it from `@global` in the edit JSON) plans the delete, which needs the global confirmation (`--yes` or the prompt).
  Without the explicit `global:` key it is only reported (`deleteSkipped`).
- **Duplicate keys.** A key in both the values and the secrets target is reported (`duplicateLocalKey`); pushing that key is
  refused (exit 1) until one copy is removed. Other keys, or `--key` for another key, push normally.
  The same holds for a key in two files of one runtime layer (`appsettings.json` / `appsettings.local.json`) that the project file set
  includes (UI › project settings). The UI resolves it in place (Keep this copy / Move to); `appsettings.{Env}.json` overrides are normal.

### 4. Edit an environment as JSON

```bash
azcfg edit --env dev       # opens the remote config in $VISUAL/$EDITOR, shows the plan, then applies it
azcfg edit --set Db:Host=h --unset Old:Key --secret Db:Password=orders--Db--Password   # no editor; repeatable flags
azcfg edit --global --set Logging:Level=Info                                          # keys go to the global scope
```

Secret values are never accepted on the command line; `--secret` only points a key at an existing Key Vault secret.
In the edited JSON, `{ "@kv": "name" }` (or a secret URI) without `"value"` references an existing secret (`Add reference` in the
plan); a name that does not exist fails with an error naming the key. In the UI (Browse › Add key › Key Vault reference) the
name field suggests the secrets of the environment's vault as you type (names only — values are never listed or read);
a name that is not in the list can still be typed and is checked before the plan.

### 5. Promote keys between environments

```bash
azcfg promote dev stage                       # keys present in dev but missing in stage, via your editor
azcfg promote dev stage --changed             # also keys whose value differs
azcfg promote dev stage --with-global         # also dev's global keys (asks for the global confirmation)
azcfg promote dev stage --in promote.json     # plan and apply an edited promote file, no editor
```

Secret values are never copied between vaults: a secret arrives as `{ "@kv": "name", "value": null }`. Type a value to create it, or
remove `"value"` to link to the secret of that name in the target vault. `--changed` compares secrets by name, not by value. Keys you
remove in the editor stay as they are in the target.

### 6. Keep some keys local

```bash
azcfg ignore add "global:Logging:*"   # pull keeps them, push skips them
azcfg ignore list
azcfg ignore remove "global:Logging:*"
```

Patterns are stored per user for this project; nothing is deleted anywhere. `*` matches anything including
`:`; the `global:` prefix limits a pattern to global keys (`global:*`, `global:Serilog:*`, `*:Password`,
`ConnectionStrings:Local`).

### 7. Daily workflow: status and diff

```bash
azcfg status                       # active environment, local/remote changes, conflicts, blocked keys, warnings
azcfg status --env stage           # the same for another environment
azcfg diff                         # local files <-> active environment
azcfg diff stage                   # local files <-> stage
azcfg diff dev stage               # dev <-> stage (either side may be `local`)
azcfg diff --same                  # also show equal keys
azcfg diff --missing --all         # keys missing in some environments; exit code 1 if any (usable in CI)
azcfg diff --services              # every service in the stores across all environments
azcfg diff --services orders,billing --same   # only these services, equal keys too
```

Secret values are never shown: only their names and whether they are the same or different.

`diff --services` needs only the environments from `azcfg init`, not a bound project. It lists keys that are missing or differ, marks an
environment it could not read instead of calling its keys missing, and, without names, lists the Key Vault secrets that are not
referenced by App Configuration or bound apps. An app may still read such a secret directly, so check before deleting one.

```bash
azcfg status --check               # configuration health; exit code 1 on errors (usable in CI)
```

`status --check` verifies the Azure sign-in, access to every environment, that the secrets target is git-ignored
(and warns about the values target), Key Vault references that point to missing secrets, keys missing in some
environments and a binding that no longer matches reality. Each finding comes with the command that fixes it.
Secrets are checked by metadata only; their values are never read.

Two more checks cover the team setup: **ManifestInvalid** (error) when `azcfg.json` is unreadable, breaks the schema or
needs a newer azcfg (if the check itself cannot run you get a warning that it was skipped), and
**SecretLikeKeyInTrackedFile** (warning) when a git-tracked `appsettings*.json` has a non-empty string value under a
secret-like key: the last non-numeric key segment contains `password`, `secret`, `token`, `apikey` or
`connectionstring` (so `Auth:Token:Issuer` does not count), or the key sits under a section named `ApiKeys`, `Secrets`,
`Tokens`, `Passwords` or `ConnectionStrings`. Placeholders (`#{X}#`, `${X}`, `__X__`, `{X}`) are ignored. The finding
names the file and the key, never the value; the check is skipped outside git.

Findings are grouped as **Errors**, **Warnings** and **Info**; only errors set exit code 1. Two checks look at the
local targets (file names only in the findings):

- **TargetNotConventional** (info) — the binding differs from the recommendation for the project kind (see
  *Get the config of an environment*); the fix is the `config set` command.
- **LocalTargetNotLoaded** (warning) — the bound file would not be read by the app: `appsettings.local.json` or a
  custom file name not referenced in the project's `*.cs`, user-secrets bound without `<UserSecretsId>` (fix:
  `dotnet user-secrets init`), or `local.settings.json` in a project that is not an Azure Functions project.

### 8. Protected environments

Applying to a protected environment (by default `prod`, `production`, `prd`) requires typing its name, or
`--confirm <ENV>` in scripts. `--yes` skips other confirmation prompts, except overwriting existing Key Vault secrets
(`--overwrite-secrets`).

```bash
azcfg push --env prod --confirm prod
```

### 9. App Service / Function App settings and migration

Settings that live in the Application settings of an App Service or Function App can be bound as a **remote** of an
environment. Platform settings (`WEBSITE_*`, `FUNCTIONS_*`, `AzureWebJobs*`, `APPLICATIONINSIGHTS_*`, `SCM_*`) are never
read into sync or migration. Use the resource ID of the app; add `@<slot>` for a deployment slot.

```bash
azcfg config set project.remote.app.dev /subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.Web/sites/<app>
azcfg config set project.remote.app.keep "AzureWebJobsStorage,ServiceBusConnection*"   # keys that stay in the app
azcfg pull --env dev --remote app         # read the app's settings into the local project
azcfg status --check                      # MigrationCandidate (Info) and RemoteDrift (Warning) per bound remote
azcfg diff dev@app dev                    # migration groups: Move to service, Global candidates, Keep, Already there, Drift
```

Migration is **two-step and never deletes anything on its own**:

```bash
azcfg promote dev@app dev --key "MyApp:*"            # step 1: copy into App Configuration (plan and confirm as usual, no editor)
azcfg promote dev@app dev --key "MyApp:*" --global   # step 1 for keys shared by several apps: marked @global
azcfg promote dev@app dev --delete                   # step 2: remove the already migrated keys from the app (restarts it)
```

Step 1 copies only settings App Configuration does not hold yet; a Key Vault reference
(`@Microsoft.KeyVault(SecretUri=…)`) is copied as the same reference, no secret value is read. Step 2 removes only keys
that are already in App Configuration with the same value and restarts the app; protected environments require the
typed name. Run step 1, point the app at App Configuration and check it works, then run step 2. The same steps are in the
UI under **Sync › Migrate** (see [UI](#ui)).

**Keep** the keys that must stay in App Settings. The usual ones are Functions trigger connections (for example
`AzureWebJobsStorage` or `ServiceBusConnection*`) and the App Configuration endpoint itself, because the app needs them
before it can read App Configuration. Mark them with `config set project.remote.app.keep`.

### 10. Plan files: prepare, check, apply

A plan file is a prepared change that somebody else (a person without portal access, a reviewer, an AI agent) can make now and a person
completes and applies later. It is checked against Azure again every time it is read, so a plan made at 12:00 never silently overwrites
what a colleague changed at 12:10.

```bash
azcfg promote dev stage --changed --with-global --plan transfer.json   # make: what promote would take, written to a file
azcfg edit --env stage --set Api:Url=https://x --set Feature:Flag --secret Db:Password=orders--Db--Password --unset Old:Key --plan edit.json
azcfg plan --in transfer.json            # check against Azure now: rows by status; exit 1 unless every row is ready or needs no change
azcfg ui --review transfer.json          # review and complete it in the UI
azcfg push --in transfer.json            # apply it: asks for the missing values, then the usual confirmations
```

- `--plan` without a file name prints the plan JSON to stdout and nothing else. An existing file is overwritten only with `--yes` (or after
  a prompt in a terminal); `--json` also prints the plan. `--plan` does not work with `promote --global`, `--delete`, `--in` or an
  `env@remote`, nor with `edit` without `--set`/`--unset`/`--secret`. With `--plan`, `edit --set KEY` (no `=`) means "the value is given when it is applied".
- A plan file holds **no secret value**. A secret row says "a value is needed" with the Key Vault secret name and the vault it will go to.
  At `push --in` you type it (hidden), or turn the row into a reference to a secret that exists (`edit --secret KEY=NAME --plan`). A key whose
  name only looks like a secret can be kept plain: `push --in FILE --plain KEY`. `--yes` and `--json` never ask; a missing value refuses the push.
- Rows are `ready`, `requiresInput` (a value is needed), `blocked` (with the reason: `stale` = changed in Azure since the plan,
  `secretUpdated` = the secret changed since the plan or was applied already, `vaultUnknown`, `secretNotFound`, ...) or `noChange`.
  One selected row that is not ready or unchanged refuses the whole push and nothing is written; `--key PATTERN` narrows the rows.
- The environment comes from the file; a different `--env` is an error. Protected environments, global keys and existing secrets need the
  same confirmations as `push`.
- **Do not commit plan files**: a plain value can still be private. Plan files are not a secret store, and not a way to share a secret.
- `promote --in FILE --changed` (the edited promote JSON) keeps working, but it reads the target at the moment it is applied and warns; use `--plan` instead.

### Compare the values of secrets

`azcfg diff dev stage --secret-values` also says, per key that is a secret in both environments, whether the values are `same`, `different` or
`unreadable` (compared by fingerprint, no value is shown). It **reads the secrets** and appears in the Key Vault logs. Without the flag two
environments are compared by secret name only. Two keys that reference the same secret in the same vault are marked `same secret` (in `diff --services`: `≡`);
that needs no read and is only a hint, some secrets are shared on purpose.

## Environment modes

`azcfg init` asks how environments are separated (`--mode stores|labels`):

- **One store per environment** — labels never select the environment: every label in the store is read, so a
  `dev` environment works even when its keys carry the label `Development`. If the same key exists under
  several labels, one copy is used (the default label for new keys, else the unlabeled one) and a warning is
  shown. New keys get the default label (`--label`, or `azcfg config set defaultLabel <label>`).
- **One store, a label per environment** — `init` asks the label of each environment (defaults to the label
  chosen from the store, or the environment name). Unlabeled keys are read as shared defaults and the
  environment's label wins. Writes always carry the environment's label; a key that exists only under another
  label (or none) is never changed — azcfg adds an override with the environment's label and warns.

## Global keys in local files

Local JSON files are written indented. Keys that come from `global:` are marked with a `//@global` comment at
the end of the line; `push` sends marked keys to the `global` scope. Add or remove the marker by hand to move a
key between scopes:

```json
{
  "Logging": {
    "LogLevel": "Information" //@global
  },
  "Api": {
    "Url": "https://example.org", //@global
    "Timeout": "30"
  }
}
```

`dotnet user-secrets set` rewrites the file without comments, so the markers are lost there (the keys become
service keys). azcfg itself patches `appsettings.local.json`, user-secrets and `local.settings.json` in place: comments,
key order and other sections are kept, and a file it cannot patch safely is reported and never written.

## Values in `appsettings.json`

App Configuration **values** (never secrets) can live in the project's own, usually git-tracked `appsettings.json` or
`appsettings.<Name>.json`:

```bash
azcfg config set project.values appsettings:src/Api                              # appsettings.json
azcfg config set project.values appsettings:src/Api#appsettings.Development.json  # another file
azcfg pull --force                                                               # fill it
```

- **Values only.** `appsettings` is never accepted as a secrets target (even when git-ignored); Key Vault references
  still go to the secrets target (user-secrets or a git-ignored file). A plain value under a secret-like key gets the
  warning `SecretLikeKeyInTrackedFile`; a file value of a key that is a Key Vault reference is ignored and never pushed
  (`SecretKeyInTrackedFile`).
- **Managed keys only.** Pull writes, updates and removes only keys that exist in Azure (service + global) or came from
  the last pull. Everything else in the file (`Logging`, `AllowedHosts`, …) is left alone and never blocks a pull.
  `plan`/`push` list such keys as "local only, not pushed" (`localOnly` in `--json`); push one only by selecting it:
  `azcfg push --key "Logging:*"`.
- **Patched in place.** Comments, formatting, key order, trailing commas and `//@global` markers are kept; new keys are
  appended to their section. A file that cannot be patched safely (invalid JSON, duplicate keys, …) blocks the pull
  with the reason and is never rewritten.
- **Visible in git.** A pull that changes the file warns `TrackedFileChanged` ("commit or revert appsettings.json"), and
  a protected environment needs the typed name (`--confirm <ENV>`).

In `azcfg.json` the same binding is `"values": { "target": "appsettings", "project": "src/Api", "file":
"appsettings.Development.json" }` (`file` is optional; for `appsettings-local` it names the custom git-ignored file).

## Azure Functions: `local.settings.json`

For a Functions project (`<AzureFunctionsVersion>` in the `.csproj`) azcfg offers `local.settings.json` next to the
`.csproj` as a target (`local-settings`). Only the `Values` section is read and written, as a flat dictionary
(`Api:Url` stays one key, no nesting); `IsEncrypted`, `Host` and `ConnectionStrings` are kept as they are, and a
missing file is created. Secrets are written there only when git ignores the file. `//@global` markers are not used in
this file, so push treats all its keys as service keys.

```bash
azcfg config set project.values local-settings
azcfg config set project.secrets local-settings:src/Functions/Functions.csproj
```

## Sharing the project with the team: `azcfg.json`

`azcfg.json` is a small, git-tracked file that holds the shared half of a project's binding, so a new teammate runs
`azcfg pull` without the first-run wizard. It contains names and paths only, never a value (plain or secret):

```json
{
  "schemaVersion": 1,
  "service": "orders-api",
  "values":  { "target": "appsettings-local", "project": "src/Api" },
  "secrets": { "target": "user-secrets",      "project": "src/Api/Api.csproj" },
  "vaults":  { "dev": "https://my-kv.vault.azure.net" }
}
```

- The schema is strict: an unknown field is an error (a `value` or `password` field is rejected by name), `service` is
  not empty, has no `:` and is not `global`, `target` is `user-secrets`, `appsettings-local`, `local-settings` or
  `appsettings` (values only; optional `file`),
  `project` is a path relative to the manifest folder that stays inside it, vault URIs are absolute https. `vaults`
  is optional. Comments and trailing commas are allowed. A file with a newer `schemaVersion` asks you to update azcfg.
- Lookup: the nearest `azcfg.json` from the project folder upward, up to the git root (or the drive root outside git).
  The nearest file wins and is used only when one of its targets names this project (a monorepo root manifest of
  another service is ignored); a nearer manifest of another project hides a farther one, so share the project to give
  it its own file. A broken `azcfg.json` blocks every project below it until fixed; `status --check` reports it.
- Shared (in the file): service, values/secrets targets, per-environment vaults. Per user (not in the file): the
  active environment, ignore patterns, snapshots and the environment profile (`azcfg init`).
- A project without a saved binding but with a manifest is bound from the manifest, no wizard. A manifest with another
  service than the saved binding follows the `config set project.service` rule (the active environment and snapshots
  are reset).

```bash
azcfg config set project.shared true   # write azcfg.json from the current binding (only `true` is accepted)
azcfg config get project.shared        # true + the manifest path, or false
```

The first interactive `pull`/`use` also asks "Save as azcfg.json for the team?" (default no; `--yes` and `--json` never
write it). Once the project is shared, `config set project.service|values|secrets|vault.<env>` update `azcfg.json` as
well and print "Shared via azcfg.json — commit it. (<path>)". Commit the file. `config list` shows `project.shared`
as `invalid` when `azcfg.json` is broken (`status --check` explains why).

When `azcfg.json` binds the project to another service than your saved binding, azcfg switches to the manifest's
service, clears the active environment and snapshots, and prints a notice; it appears on `pull`, `use`, `push`, `plan`,
`status`, `promote`, `edit` and `diff`.

## Keeping config in the project folder

```bash
azcfg config set gitignoreLocalFiles true
```

With this setting `appsettings.local.json` next to the `.csproj` becomes the preferred target (also for
secrets): when the project is bound, azcfg adds the file to the project's `.gitignore` (unless git already
ignores it). Secrets are written there only after
`git check-ignore` confirms the file is ignored. Off by default.

## JSON output

`--json` writes the result to stdout as JSON, without prompts or decoration; errors are also reported as JSON.
`status --json` and `diff --json` print the record as-is. New warnings appear as extra values of `warnings[].kind`
(`duplicateLocalKey`, `secretKeyStoredPlain`); no fields are added. `init --json` and `edit --json` only print (candidates / the exported config) and change nothing.

```bash
azcfg plan --json
```

## AI agents

The repository ships an [Agent Skill](skills/azcfg/SKILL.md) (`SKILL.md`, an open format read by Claude Code, Codex,
Copilot, Cursor and other agents). With it an agent can drive azcfg safely instead of guessing.

### What an agent can do

- Check health (`status --check`) and see what changed locally or in Azure (`status`, `diff`).
- Compare environments and find keys missing in some of them, per service when a repository holds several.
- Pull the config of an environment and explain a blocked pull.
- Plan and, after you agree to the plan, push, edit plain keys, point a key at an existing Key Vault secret and promote keys.
- Prepare a plan file (`promote --plan`, `edit --plan`), check it (`plan --in`) and hand it to you: you review it with `azcfg ui --review FILE`
  or apply it with `azcfg push --in FILE`. It never applies a plan file itself and never asks for a secret value.

It always uses `--json` (no prompts) and reads before it writes.

### Install

```bash
npx skills add lordoleksiy/AzCfg --skill azcfg                       # into the project, for the agents detected in it
npx skills add lordoleksiy/AzCfg --skill azcfg -a claude-code        # Claude Code only (.claude/skills)
npx skills add lordoleksiy/AzCfg --skill azcfg -a codex -y           # Codex (.agents/skills), no prompts
npx skills add lordoleksiy/AzCfg --skill azcfg -g -a claude-code     # for all your projects (your user folder)
```

Without `-g` the skill goes into the current project only. Or copy the `skills/azcfg` folder into `.claude/skills/`
(Claude Code) or `.agents/skills/` (most other agents) of your project. `npx skills add` installs the version on
`master`.

### Example requests

- "Which keys are missing in stage? Check every service in this repository."
- "What would `azcfg push` change for Orders.Api? Show me the plan first."
- "Pull dev into my local files; tell me if anything of mine would be overwritten."
- "Is my azcfg setup healthy?"

### Permissions it needs

The agent runs `azcfg` as you, so it has your Azure roles: the read roles under [Required Azure RBAC roles](#required-azure-rbac-roles)
for reading, the write roles only matter when you approve a write. Sign-in is `DefaultAzureCredential` (a browser may
open); the agent never asks for or handles credentials. To limit it, give the agent a shell session that is signed in
with a read-only identity.

### What it must never do

It must not, unless you explicitly agree to that exact action: pass `--yes` to a blocked `pull` (it overwrites local
keys), `--yes` on `push` / `edit` / `promote` before you saw the plan, `--confirm <ENV>` for a protected environment,
`--overwrite-secrets` (replaces an existing Key Vault secret), `--plain <KEY>` (stores a secret-like key as a plain value),
`--force`, `--delete`, or `--global`; `push --in FILE` at all (a person applies plan files); `diff --secret-values` (it reads secrets). It must not read or print secret values, put a secret into `edit --set`, or edit azcfg's
own state by hand.

The skill is guidance, not a security boundary. An agent with a shell can still read local files and run any command
as you, so keep secrets in user-secrets (outside the repository) rather than in files in the project folder, and rely on
Azure RBAC for what your identity may change.

### Keep the skill in step with the tool

The commands in `SKILL.md` follow the azcfg release they ship with. After `dotnet tool update --global AzCfg`, update
the skill too:

```bash
npx skills update azcfg
```

### Troubleshooting

- **`azcfg` not found**: the agent cannot install it for you; run `dotnet tool install --global AzCfg` and restart the agent.
- **Not signed in** (a command waits or fails with an auth error): sign in yourself (the browser prompt, or any other source of the credential chain) and ask again.
- **Not bound** (the project has no service yet): run `azcfg use <env>` once in the project folder; it asks for the
  service and local targets, which the agent must not guess.
- **The agent does not use the skill**: check that `.claude/skills/azcfg/SKILL.md` or `.agents/skills/azcfg/SKILL.md`
  exists in the project, and mention azcfg or "App Configuration" in the request.

## UI

`azcfg ui` starts a local web UI on `127.0.0.1` and opens it in the browser with a one-time token (the server is not
reachable from other machines). It uses the same sign-in, RBAC roles and user state as the CLI.

```bash
azcfg ui                 # opens the current folder (and its project) when it is a .NET folder, else the last workspace
azcfg ui src/Orders.Api  # opens that folder / .csproj / solution and selects its project
azcfg ui --port 5190 --no-browser
azcfg ui --demo          # in-memory demo world, no Azure needed (--demo=empty: no seed)
azcfg ui --json          # prints { "url": "..." } and keeps running until Ctrl+C
azcfg ui --review transfer.json   # opens the Review plan tab with a plan file (also in a running instance, and with --demo)
azcfg ui --install-shortcut   # Start menu + desktop (Windows), application menu (Linux), ~/Applications (macOS); --remove-shortcut undoes it
```

The home screen is the **environment map**: every service in your App Configuration stores × `local` and all environments, also services
you have not cloned. Pick one, several or all services, filter by **Differences**, **Missing**, **Secrets** or text, and click a cell to
see where its value comes from. It is read-only and never reads a secret value: "same reference" means the same secret name. To
change something, open the service's project from the map.

A second `azcfg ui` reuses the running UI: it opens the new path in another window and exits. The UI opens as an app window
of Edge or Chrome when one is installed, else in the default browser. After a folder opens, the UI shows the project of the
launch path, else the last project you selected in that folder, else its only application project.

Open a folder with your solution, bind each project (per `.csproj` folder) to its local targets, then work in three
modes per project tab: **Browse** (local vs remote values, edits go to a draft), **Compare** (environment ↔ environment,
local ↔ environment) and **Sync** (pull / push with a plan and typed confirmation for protected
environments, and **Migrate** for App Service / Function App settings). To move keys from one environment to another, run
**Promote / Transfer** in the command palette (`Ctrl+K`): it opens Compare on the two environments. The **Problems** panel shows the
`azcfg status --check` report.

In a big workspace, type in the filter box under **WORKSPACE** (or "Filter projects" in the palette) and use the
**Apps** · **Bound** · **Shared** chips to narrow the tree. The files a project syncs to are highlighted (`values` /
`secrets`); click one to see only that file's keys in Browse. Any other config file row (`appsettings.json` when it is not
a target, `appsettings.{Env}.json`) opens Browse with a **Layers** filter showing that file's keys, and every file row opens
it in the **File** lens: the real file, read-only, with gutter marks for each key's state (secret values always `***`).
Click a marked line to inspect the key, and **Add to push** / **Add to pull** to put it in the Sync basket; Sync then
preselects only the basket's keys and counts the other changes ("N more outside the basket [Add]"). Key grids have resizable columns (drag the header edge,
double-click to reset) and optional ones such as **Source** (right-click the header). The layout is remembered.

The inspector's **Layers** section shows where the selected key's value comes from at runtime: `appsettings.json` →
`appsettings.{Runtime}.json` → user-secrets (Development only) → the bound files, the winner marked, and the last pull
from Azure as a reference row (same / differs / missing). Pick the runtime environment in the section header (default
`Development`; azcfg never guesses it from `launchSettings.json`). Secrets appear only masked. The bind wizard
preselects the recommended targets for the project kind with a one-line reason and offers `appsettings.json` for values
only; the Problems panel shows Info findings with a **Rebind…** action.

Each key in Browse shows its sync state (added, modified, changed in Azure, conflict) and every local copy with its file;
a value overridden by another layer is marked "overridden", never a blocker. The same key in two files of one runtime
layer (values / secrets target, `appsettings.json` / `appsettings.local.json`) blocks its push until you pick **Keep this
copy** or **Move to …** in the inspector. Conflicts resolve inline in Sync: **Keep local**, **Keep remote** or **Own
value**. **+ Add key** can point a key at an existing Key Vault secret (**Key Vault reference**, names suggested from the
environment's vault); a new user-secrets key is pushed as a Key Vault secret and shown with a Key Vault badge in Sync ›
Push. **Open in IDE** opens a file copy (not user-secrets). A file changed outside azcfg since it was read is never
overwritten: the edit is refused with "File changed outside azcfg · Reload".

A tour with screenshots of every mode: [docs/ui.md](https://github.com/lordoleksiy/AzCfg/blob/master/docs/ui.md).

**Share with team…** in the selected project's panel in the Workspace sidebar (or the command palette entry "Share
project with team (azcfg.json)…") writes `azcfg.json` after a confirmation, same as `config set project.shared true`.
A shared project carries a "shared (azcfg.json)" badge, re-binding it tells you that `azcfg.json` changes ("commit
it"), and a project with a manifest opens as bound even with an empty user state. A refresh never rewrites a bound
project: when its binding differs from the manifest, "azcfg.json changed" offers **Apply azcfg.json**, which adopts the
team's file only after you confirm.

### App Service / Function App settings in the UI

- **Bind an app:** "Add App Service / Function App…" (project tab overflow `⋯`, the RESOURCES sidebar or Settings) lists
  the Web Apps and Function Apps you can see; pick the app, the environment and a remote name (`func`, `web`, …). The
  RESOURCES sidebar then shows `func → orders-func-dev` with **Remove**.
- **Look at an app's settings:** the project header gets a picker *App Configuration* · *App settings of ‹app›*. On an app
  Browse is read-only (platform keys such as `WEBSITE_*` are never shown); Compare offers `dev@func` as a side, e.g.
  `dev@func` ↔ `dev`.
- **Migrate:** Sync › **Migrate** groups the app's settings for the selected environment — Move to ‹service›, Global
  candidates (same key and value in several bound apps of the workspace), Keep, Already in App Configuration and Drift.
  Check rows and **Copy to App Configuration** (step 1; global candidates go to `global:` after the global confirmation),
  **Mark Keep** what must stay in App Settings (trigger connections, the App Configuration endpoint), **Compare** a drifted
  key, and when the app reads App Configuration, **Remove migrated from App Settings…** (step 2: only keys App
  Configuration already holds with the same value; the dialog warns that the app restarts; protected environments need the
  typed name). Nothing is removed without that second, explicit step.
- **Problems:** "N settings could move" → **Review migration**; a drifted key → **Compare**.

![Sync › Migrate in azcfg ui --demo](https://raw.githubusercontent.com/lordoleksiy/AzCfg/master/docs/images/ui-migrate.png)

Try it without Azure: `azcfg ui --demo` → open the recent folder `Shop` → `Orders.Functions` → Sync › Migrate.

## Build from source

```bash
dotnet build AzCfg.slnx
dotnet test AzCfg.slnx
dotnet pack src/AzCfg.Cli -c Release -o artifacts
dotnet tool install --global --add-source artifacts AzCfg
```

Architecture, decisions and the roadmap: [`docs/architecture.md`](docs/architecture.md), [`docs/adr/`](docs/adr).

## Release

The CLI is published by `.github/workflows/publish-cli.yml` on every push to `master` that changes `src/**`
or `Directory.*.props`. Bump `<Version>` in `src/AzCfg.Cli/AzCfg.Cli.csproj` before merging to `master`:
nuget.org does not accept an already published version; the push uses `--skip-duplicate`, so an unbumped version is
skipped instead of failing. A SemVer suffix (`0.5.0-preview.1`) publishes a prerelease that `dotnet tool update`
ignores unless `--prerelease` is passed; drop the suffix to release it as stable.

The workflow runs the tests, packs `AzCfg` and pushes it to nuget.org. It authenticates via Trusted Publishing
(OIDC) and requires the `NUGET_USER` repository secret (nuget.org profile name).
