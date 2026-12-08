---
name: azcfg
description: Read and change a .NET project's Azure App Configuration / Key Vault config and its local copies (user-secrets, appsettings.local.json, local.settings.json) with the azcfg CLI, safely. Use when a task touches app settings, connection strings, feature config or secrets of a project that uses azcfg.
---

# azcfg for agents

`azcfg` syncs a .NET project's config between Azure App Configuration + Key Vault and local files. You drive it through
`--json`; a person stays in charge of anything that writes to Azure or reveals a secret.

## Before you start

- Check the tool: `azcfg --help`. If it is missing, ask the person to run `dotnet tool install --global AzCfg`;
  do not install it yourself.
- Run commands from the project folder or pass `--project <PATH>`.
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
   need `--yes`; pass it only after the person agreed to that plan.
4. **Never pass `--confirm <ENV>` on your own.** It is the typed confirmation for protected environments (`prod`,
   `production`, `prd` by default). Ask the person to run that command themselves.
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
| Get the latest config of the active env | `azcfg pull --json`; blocked → report `localChanges`, ask before `--force` |
| Switch environment | `azcfg use <env> --json`; a refusal is data, show it to the person |
| Push local edits | `azcfg plan --json` → show it → after OK `azcfg push --json --yes` |
| Push only some keys | `azcfg plan --key "Db:*" --json` → `azcfg push --key "Db:*" --json --yes` |
| Add / change a plain key in Azure | `azcfg edit --json` (current config) → describe the change → after OK `azcfg edit --set Api:Url=https://x --json --yes` |
| Remove a key in Azure | after OK `azcfg edit --unset Old:Key --json --yes` |
| Reference an existing secret | after OK `azcfg edit --secret Db:Password=orders--Db--Password --json --yes` |
| Copy new keys dev → stage | write the promote file, then after OK `azcfg promote dev stage --in promote.json --json --yes` |
| Keep keys local only | `azcfg ignore add "Logging:*" --json` (nothing is deleted) |

`--key` patterns: `*` matches anything including `:`, `global:` limits to global keys; repeatable.

## Reading the output

- Keys are `A:B:C`. Service keys come without prefix; global keys are shared by every service (`@global` in edit JSON,
  `//@global` markers in local JSON files).
- `plan`/`push`: `changes[]` with `kind` (`add`, `update`, `delete`, `createSecret`), `conflicts[]` (changed on both
  sides: ask which side wins, then `--key <KEY> --force` on that side), `touchesGlobal`, `localOnly` (unmanaged keys,
  not pushed), `warnings[].kind`.
- After apply: `{"applied": N, "failed": [...]}`; a failed key was changed in Azure meanwhile (etag): pull, then plan
  again.
- `pull`: `valuesWritten`, `secretsWritten`, `blocked`, `blockReason` (`localChanges`, `targetNotPatchable`,
  `environmentNotConfirmed`), `localChanges`, `ignored`.
- An environment whose writes need a Key Vault choice for new secrets fails in `--json`: ask the person to run the
  push interactively once.

More: the project README (CLI reference, protected environments, `azcfg.json`) at
https://github.com/lordoleksiy/AzCfg#readme.
