# AzCfg

Local manager for Azure App Configuration + Key Vault for .NET developers: two-way sync of config between Azure
and local files (user-secrets, `appsettings.local.json`, `local.settings.json` for Azure Functions)
and JSON editing of App Configuration.
Core is a class library; clients: the CLI (`dotnet tool azcfg`) and a local web UI shipped in it (`azcfg ui`).
Code, identifiers, commits and docs are in English (existing ADRs and plans in `docs/` are in Ukrainian).

## Commands
```
dotnet build AzCfg.slnx
dotnet test AzCfg.slnx
dotnet test tests/AzCfg.Core.Tests --filter "FullyQualifiedName~KeyMapper"
dotnet format AzCfg.slnx
dotnet run --project src/AzCfg.Cli -- <args>
```
Warnings = errors (`Directory.Build.props`). Package versions only in `Directory.Packages.props`.

## Structure and layer boundaries
```
src/AzCfg.Core            model, Mapping, Environments, Sync, Security, Abstractions (ports), UseCases
src/AzCfg.Infrastructure  Azure SDK, file system, user state, DI (AddAzCfg)
src/AzCfg.Cli             Spectre.Console.Cli — user interaction only; command tree in CliApp.Configure
src/AzCfg.Ui.Application  UI view models, state and services over Core (no Blazor)
src/AzCfg.Ui              Blazor Server + Fluent UI v5; hosted by `azcfg ui` (ADR 0010, 0016), `--demo` without Azure
src/AzCfg.DevConsole      debug harness: runs CLI commands in-process (F5 + breakpoints)
tests/AzCfg.Core.Tests    the bulk of the tests; hand-written port fakes in Fakes/
tests/AzCfg.Infrastructure.Tests
tests/AzCfg.Cli.Tests     command tests + Scenario/ (end-to-end on in-memory fakes)
tests/AzCfg.Ui.Tests      bUnit components + application layer + UI source rules
```
- **Core references nothing**: no Azure SDK, no file IO, no console. Only BCL + `ILogger`.
- **Core never prompts or prints** — it returns data (`SyncPlan`, `ProjectResolution`); the client decides.
- Infrastructure implements the ports from `Core/Abstractions`; Cli depends on Core and Infrastructure.
- Everything the CLI prints must have a `--json` equivalent (the use-case record serialized as-is).
- One type per file, file-scoped namespaces.

## Key conventions
- Service: `<service>:<Key:Path>`; global: `global:<Key:Path>`.
- Pull: `global:*` + `<service>:*`, the prefix is stripped, service keys override global.
- Push by default touches only the service scope; global only explicitly via `@global`.
- KV secrets: `:` → `--`. The format is a property of the local target (`LocalTargetBinding.Format`): `NestedJson`
  (path segments split on `:`, no scope prefix) for user-secrets/`appsettings.local.json`; `local.settings.json`
  — only `FlatDictionary` (flat `Values` dictionary, `A:B` keys as-is, no nesting).
- Local targets (`LocalTargetKind`): `UserSecrets`, `AppSettingsLocal` (`appsettings.local.json` or a custom git-ignored
  `LocalTargetBinding.FileName`), `LocalSettings` (Functions), `AppSettings` (ADR 0017: tracked `appsettings.json` /
  `appsettings.{Name}.json`, **values only** — never a secrets target; written only via `IPatchableLocalTarget` in place,
  managed keys only, unmanaged keys are `LocalOnly` and pushed only when selected). Recommended per project kind:
  Functions → `local.settings.json` for both; web/worker → `appsettings.local.json` + user-secrets (`TargetConventions`).
- `{ "@kv": "name" }` → KV reference; with `"value"` → create/update the secret.
- Labels (ADR 0008): store mode reads all labels (duplicates → one copy + `SyncWarning`); label mode — the
  environment's label on top of unlabeled keys; Core sets each entry's label, Infrastructure writes `entry.Label`.
- Push is upsert by default (no deletes); `--delete` adds deletes. Ignore rules — `ProjectBinding.Ignore`.
- Global keys in local JSON files are marked with `//@global` at the end of the line (ADR 0009); push assigns them to `global`.
- Remotes (ADR 0014 amendment 2): `--remote <name>` / `env@remote`; App Settings `A__B` ↔ `A:B`; platform keys never synced; migration is two-step and never deletes automatically.

## Security
- Auth only via `DefaultAzureCredential`.
- Secrets are never written to git-tracked files.
- Writes to App Config use `If-Match: etag`; prod apply requires typing the environment name.
- Secret values never end up in snapshots, plans, logs or `--json` output —
  only via `SecretString` (redacted to `"***"`) and a fingerprint (`ISecretFingerprinter`).

## Working rules
- TDD for Core: failing test first, then code.
- Small steps: one entity/behavior at a time; after each step `dotnet build` + `dotnet test`.
- No business logic beyond the current MVP step; do not refactor others' code unasked.
- New dependencies only via `Directory.Packages.props` and only when needed.
- Changelog: every user-visible change updates `CHANGELOG.md` (git) and the version/release notes in the Cli csproj (NuGet).
- Model: sealed records, immutable; async methods take a `CancellationToken`.

## Documentation
- **Start with `docs/NOW.md`**: what is released, what is next, what waits for the owner. Every release PR updates it.
- Plan and session protocol (*How to run a session*): `docs/development-plan.md`. Owner decisions 1–35, binding: `docs/owner-decisions.md`.
  Released history: `CHANGELOG.md`. Where a plan differs from an ADR, the ADR wins.
- **Merging into `master` is the owner's only** (a `<Version>` merge publishes to NuGet): one PR per run, never `gh pr merge`, never auto-merge.
- Architecture, models, ports, CLI, sync behaviour: `docs/architecture.md`
- Backlog (after 1.0.0: manifest v2, key layout, candidates, "Never"; only on the owner's decision): `docs/backlog.md`
- UI reference (FR, UX spec, AD-*, security invariants): `docs/ui-mvp-plan.md` — read only the sections you change; type contracts:
  `docs/ui-contracts.md` (search by type name);
  Fluent UI v5 patterns — read before writing UI code: `docs/ui-components.md`
- User-facing CLI reference, RBAC roles, release: `README.md`; UI tour with screenshots (from `azcfg ui --demo`): `docs/ui.md`
- Branching: one trunk `master` — `feature/<id>-<slug>` from `origin/master`, PR into `master`; a release is a PR that
  changes `<Version>` (NuGet publishes only then, `--skip-duplicate`).
- Decisions (ADR): `docs/adr/` (0001 zero-config, 0002 stores per env, 0003 core never prompts,
  0004 key naming, 0005 KV discovery, 0006 local targets and binding, 0007 sync state and secret safety,
  0008 environment modes / labels, local ignore, push modes, 0009 UX: env label, real targets, `//@global`, gitignore,
  0010 UI architecture and hosting, 0011 UI editing, sync and secret safety,
  0012 project configuration (amendment 2: minimal `azcfg.json` read by `pull`; adopt/discovery/profiles deferred),
  0013 CLI daily workflow: status, diff, key selection, safe use (command budget),
  0014 editable project settings `config project.*`; remote providers / App Service settings deferred to stage 11, amendment 2: App Service / Function App remotes and migration (0.10.0),
  0016 UI distribution: `azcfg ui` launcher in the CLI tool, Web SDK + static web assets, pack smoke in CI (amendment 1:
  `azcfg ui [PATH]`, single instance, app window),
  0017 values in tracked `appsettings*.json` (values-only `AppSettings` target, managed keys, in-place patch), layers,
  target conventions,
  0018 secrets on push: new user-secrets keys → Key Vault, `@kv` references to existing secrets, explicit global deletes,
  duplicate local keys, one local secrecy rule (amendment 2: secret actions, links for renamed keys, transfer between environments),
  0019 format-preserving patch for every local target, file stamps, one remote read per view (amendment 1: Key Vault
  fingerprint cache),
  0020 key-centric model as a projection, project file set, same-layer local duplicates,
  0021 File lens (read-only masked real file text) and Sync basket,
  0022 MCP server for AI agents with human confirmation — **proposed**, not scheduled; agent guidance ships as `skills/azcfg/SKILL.md`,
  0023 environment map: all services × environments, read-only, no secret values, unreferenced secrets, `diff --services`, launch shortcut,
  0024 plan file: agent prepares, person completes; stale check before any write, `--plan` / `--in` / `ui --review`, secret value comparison)

## Skills
- `/feature` — one task → branch from `origin/master` → tests → code → PR into `master`
- `/add-local-target` — new `ILocalTarget` + test + DI
- `/add-cli-command` — new command + `--json`
- `/adr` — new ADR as a contract before code
- `/issue-orchestrator` — issue → ADR → worktree agents → merge → e2e check
- `/cli-scenario-test` — end-to-end CLI scenario on in-memory fakes (init → pull → ignore → push)
