---
name: azcfg
description: Read and change a .NET project's Azure App Configuration and Key Vault config and its local copies (appsettings.local.json, user-secrets, local.settings.json) with the azcfg CLI, safely. Use to compare environments (dev, stage, prod), find missing keys, pull or push settings, fix a connection string or feature flag, or check a repository with several services.
---

# azcfg for agents

`azcfg` syncs a .NET project's config between Azure App Configuration + Key Vault and local files. You drive it through
`--json`; a person stays in charge of anything that writes to Azure or reveals a secret.

## Before you start

- Check the tool: `azcfg --help`. If it is missing, ask the person to run `dotnet tool install --global AzCfg`;
  do not install it yourself.
- Run commands from the project folder or pass `--project <PATH>` (a project folder or its `.csproj`). With several
  services in one repository, always pass `--project` (see *Several services*). `pull`, `config`, `ignore` and
  `status --check` also find the binding from the repository root.
- Sign-in goes through `DefaultAzureCredential` and may open a browser. If a command waits for sign-in or fails with an
  auth error, tell the person and let them sign in; never ask for or handle credentials.
- `azcfg status --json` shows the active environment and what is pending. If the project is not bound to a service
  yet, ask the person to run `azcfg use <env>` once: the first binding asks for the service and the local targets.

## Rules

1. **Always pass `--json`.** It never prompts; a result or an `{"error": "..."}` object goes to stdout. Exit code `0`
   means done, `1` means refused, blocked, conflicting or failed: read the JSON to see which.
2. **Read first.** `status`, `diff`, `plan`, `config list|get`, `ignore list` and `edit --json` (without `--set`)
   change nothing. Use them freely.
3. **Show the plan, then ask, before any write to Azure** (`push`, `edit --set/--unset/--secret`, `promote`). Writes
   need `--yes`; pass it only after the person agreed to that plan. `edit` and `promote` take `--overwrite-secrets` too.
4. **Never confirm for the person.** These flags are the person's decision, not yours: `--confirm <ENV>` (protected
   environments: `prod`, `production`, `prd` by default), `--yes` on a blocked `pull`, `--overwrite-secrets` (replaces
   an existing Key Vault secret) and `--plain <KEY>` (stores a secret-like key as a plain value). Show what it would do,
   and pass the flag only after the person explicitly agreed to that exact thing; for `--confirm` ask them to run the
   command themselves.
5. **Never handle secret values.** Do not read or print values from user-secrets, `local.settings.json` or a secrets
   `appsettings.local.json`; do not put a secret into `edit --set` (it would become a plain App Configuration value).
   Point a key at an existing Key Vault secret with `edit --secret KEY=SECRET-NAME`; a new secret value is entered by
   the person (user-secrets, then `push`, which stores it in Key Vault). In azcfg output secrets are always `"***"`.
6. **`--force`, `--delete` and `--global` only when the person asked for exactly that.** `--force` overwrites unpushed
   local changes (pull) or remote changes (push); `--delete` removes keys; global keys are shared by every service.
7. **Do not edit azcfg's own state by hand** (the per-user `azcfg` folder under the application-data folder, or
   `azcfg.json`). Use `azcfg config set`, and ask first before changing `project.*` keys.

## Recipes

| Task | Commands |
|---|---|
| Is the config healthy? | `azcfg status --check --json` (exit 1 on errors; each finding names its fix command) |
| What changed locally / in Azure? | `azcfg status --json`, `azcfg diff --json` |
| Compare two environments | `azcfg diff dev stage --json` (either side may be `local`) |
| Keys missing somewhere | `azcfg diff --missing --all --json` (exit 1 if any) |
| All services × all environments | `azcfg diff --services --json`, or `azcfg diff --services orders,billing --json` (see *Every service at once*) |
| Get the latest config of the active env | `azcfg pull --json`; blocked → see *A blocked pull* |
| Switch environment | `azcfg use <env> --json`; a refusal is data, show it to the person |
| Push local edits | `azcfg plan --json` → show it → after OK `azcfg push --json --yes` |
| Push only some keys | `azcfg plan --key "Db:*" --json` → `azcfg push --key "Db:*" --json --yes` |
| Add / change a plain key in Azure | `azcfg edit --json` (current config) → describe the change → after OK `azcfg edit --set Api:Url=https://x --json --yes` |
| Remove a key in Azure | after OK `azcfg edit --unset Old:Key --json --yes` |
| Reference an existing secret | after OK `azcfg edit --secret Db:Password=orders--Db--Password --json --yes` |
| Copy new keys dev → stage | write the promote file, then after OK `azcfg promote dev stage --in promote.json --json --yes` |
| Transfer missing, changed and global keys dev → stage | see *Transfer between environments* |
| Prepare a change for a person to complete | `azcfg promote dev stage --changed --plan FILE` or `azcfg edit --set K=V --plan FILE`, then `azcfg plan --in FILE --json` (see *Prepare a plan for a person*) |
| Keep keys local only | `azcfg ignore add "Logging:*" --json` (nothing is deleted) |

## Transfer between environments

`azcfg promote dev stage --json` prints the keys stage lacks (read only). Add `--changed` for keys whose value differs and
`--with-global` for the global keys of dev (planned as global changes: the person must agree to them; `--global` is another
thing and cannot be combined with `--with-global`; a global key that the service overrides in dev is not taken). Neither flag works with `dev@remote` or `--delete`.

1. `azcfg promote dev stage --changed --with-global --json` → save the output as `promote.json`.
2. Secrets come as `{"@kv": "name", "value": null}`: dev's secret value is never copied to stage's vault. For each one ask
   the person which they want: **type a value** (they enter it; you never write a secret value into the file) or
   **link** to the secret of that name that already exists in the stage vault (remove the `"value"` property). A `null`
   value fails the plan.
3. Remove from the file the keys the person does not want to transfer. A key removed there is never deleted in stage.
4. `promote` has no dry run: show the person the file (keys and, per secret, type or link) and the target environment, and
   after their OK run `azcfg promote dev stage --changed --with-global --in promote.json --json --yes`. A refusal (exit 1:
   conflicts, an existing secret that needs `--overwrite-secrets`) prints the plan with every `secretAction`; show it and
   ask again.
5. The plan is made over stage as it is when you run the command: a key someone changed in stage **after your export is not
   reported as a conflict and would be overwritten**. So right before applying run the export of step 1 again and compare it
   with the first one. If it differs, show the person what changed, update the file and ask again.

## Prepare a plan for a person

A plan file holds a change that is not applied yet. Use it when a value must be typed (a secret), or the person wants to review and
apply it themselves. It is checked against Azure again whenever it is read.

1. Make it: `azcfg promote dev stage --changed --with-global --plan FILE`, or `azcfg edit --env stage --set Api:Url=https://x --secret Db:Password=orders--Db--Password --plan FILE`
   (`--set KEY` without `=` leaves the value to the person). Without `FILE` the plan JSON goes to stdout. It writes nothing to Azure. Keep
   the file out of the repository (a temp folder) and **do not commit it**: a plain value can be private.
2. Check it: `azcfg plan --in FILE --json` (exit 1 unless every row is ready or needs no change). Each `rows[]` has `status`, `reason`,
   `message` and, for a secret, `secretName` and `vault`. Report the rows by status.
3. **Never ask for, read or type a secret value.** A `requiresInput` row with `sensitive` is for the person. If the secret already exists in the
   target vault, prefer a reference row (`edit --secret KEY=NAME --plan FILE`): it needs no value.
4. **Never run `azcfg push --in` yourself.** Hand the file over: `azcfg ui --review FILE` (review and complete it), or `azcfg push --in FILE`
   (asks for the missing values hidden, then the usual confirmations). Say which rows need a value and which are blocked.
5. `blocked` + `stale`: the key changed in Azure since the plan; show `current` from the check and make the plan again. `blocked` +
   `secretUpdated`: the secret changed since the plan, applied already or written by someone else; ask the person, never retry on your own.
   Other reasons (`vaultUnknown`, `secretNotFound`...) are in `message`; one blocked row refuses the whole push, nothing is written.
6. `azcfg diff dev stage --secret-values` compares secret values by fingerprint and **reads the secrets**; run it only when the person asks.

## Secret actions in a plan

Every change that touches a Key Vault secret names what it does: `changes[].secretAction`, with `vault` and `secretName`.

- `newSecret`: the name does not exist in the vault; a new secret is created.
- `newVersion`: the name exists (enabled or disabled) or could not be checked; a new version is written, and the
  `secretExists` warning needs the person's `--overwrite-secrets`. A `secretShared` warning lists other keys that use the
  same secret and change with it: show it.
- `linkExisting`: only a reference to an existing secret is written; Key Vault is not changed. `renamedFrom` names the
  locally deleted key whose secret a new key now references (a rename: the old key is removed only with `--delete`).
- No `secretAction` yet and `pendingKey` set: no vault is known; the person must pick one (interactive push).

## Several services in one repository

One repository may hold several services (`src/Orders.Api`, `src/Billing.Worker`, a Functions app), each bound to its
own service name. Never assume one project.

1. Find the service projects: `.csproj` files next to `appsettings*.json`, `local.settings.json` or a `UserSecretsId`
   (`dotnet sln list`, or search the repository). Skip test and library projects without config.
2. For each one run `azcfg status --project <PATH> --json`. Not bound → ask the person to run `azcfg use <env>` in
   that folder once; do not guess a service name.
3. Run every command per service with its own `--project <PATH>`, and keep the results apart: one plan, one diff, one
   answer per service. Never apply one service's plan to another.

**"Which keys are missing in stage?"** For each service project:

```
azcfg diff dev stage --project src/Orders.Api --json
azcfg diff --missing --all --project src/Orders.Api --json
```

- In `diff dev stage`, items with `kind` `onlyLeft` exist in dev but not in stage; `onlyRight` the other way round;
  `different` have another value (secrets show `"***"`). Use the environment names from `azcfg status --json`.
- `diff --missing --all` lists, per key, `presentIn` and `missingIn` over all environments; exit code 1 means some key
  is missing somewhere.
- Report per service: `Orders.Api: missing in stage: A:B, C:D`; then a short total. Do not push anything for this.

## Every service at once

`azcfg diff --services --json` reads every service in the stores, also those that are not cloned or bound here. It is
read only, needs no bound project and never reads a secret value.

- `columns` are `local` and the environments; `services[].rows[].cells[i]` belongs to `columns[i]`. A row is one key.
- Only keys with a gap or a difference are listed. Add `--same` to list every key: use it to answer "does stage have
  key X?", because an unlisted key is either equal everywhere or does not exist at all.
- `relation`: `missing`, `different`, `same`, `unavailable` (that store could not be read: say so, never report it as
  missing), `notCompared` (a local secret). `scope: "global"` in a service's row is a value inherited from `global`.
- For a secret, `same` means the same secret name, not the same value. A local value normally differs.
- "Are the keys this change needs present in stage?": collect the keys from the code, run
  `azcfg diff --services orders,billing --same --json` with the services it touches, and look up each key in the row of its
  service, then in `global`. A key in neither exists in no environment you could read.
- `secrets` (only without names): secrets not referenced by App Configuration or bound apps. An app may read the vault
  directly, so never call them unused and never suggest deleting them. A non-empty `unread` means the list is incomplete.

## A blocked pull

`azcfg pull --json` can exit 1 with `"blocked": true` before writing anything. Read `blockReason`:

- `unmanagedLocalKeys` (first pull of a project, or after the service changed): `localChanges` names local keys the pull
  would remove or change. Show them to the person and say a pull overwrites them. Only if they explicitly agree run
  `azcfg pull --json --yes`.
- `localChanges`: unpushed local edits. Show `localChanges`; to keep them, `azcfg plan --json` and push first. Only if the
  person says to discard them, run `azcfg pull --json --force`.
- `targetNotPatchable` or `environmentNotConfirmed`: report `blockDetail` and ask the person; the second needs them to
  run `--confirm <ENV>`.

If `--yes` or `--force` is not agreed, leave the files as they are and say so.

`--key` patterns: `*` matches anything including `:`, `global:` limits to global keys; repeatable.

## Reading the output

- Keys are `A:B:C`. Service keys come without prefix; global keys are shared by every service (`@global` in edit JSON,
  `//@global` markers in local JSON files).
- `plan`/`push`: `changes[]` with `kind` (`add`, `update`, `delete`, `createSecret`), `conflicts[]` (changed on both
  sides: ask which side wins, then `--key <KEY> --force` on that side), `touchesGlobal`, `localOnly` (unmanaged keys,
  not pushed), `warnings[].kind`.
- After apply: `{"applied": N, "failed": [...]}`; a failed key was changed in Azure meanwhile (etag): pull, then plan
  again.
- `pull`: `valuesWritten`, `secretsWritten`, `blocked`, `blockReason` (`localChanges`, `unmanagedLocalKeys`,
  `targetNotPatchable`, `environmentNotConfirmed`), `localChanges`, `ignored`.
- A secret-like key (`Password`, `Secret`, `ConnectionString`...) in `local.settings.json` is planned as a new Key Vault
  secret. Existing secret with that name: the plan carries a `secretExists` warning and `push` refuses with exit 1
  until the person agrees to `--overwrite-secrets`. Keeping a key as a plain value is `--plain <KEY>` (`push`, `plan`):
  only when the person says so.
- An environment whose writes need a Key Vault choice for new secrets fails in `--json`: ask the person to run the
  push interactively once.

More: the project README (CLI reference, protected environments, `azcfg.json`) at
https://github.com/lordoleksiy/AzCfg#readme.
