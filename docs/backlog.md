# Backlog (after 1.0.0, not in work)

> Not in work. 1.0.0 finished the plan of 2026-12-01 (S1–S4: workspace/grid UI, values in `appsettings*.json` and
> layers, App Service / Function App remotes and migration in the CLI and the UI). What is left here is taken only on the
> owner's decision — then as a separate orchestrator session that starts with the ADR task (MV0). Where a task here
> differs from an ADR, the ADR wins.

## Why (analysis 2026-11-20, condensed)
AzCfg can serve third-party .NET teams (App Service / Functions settings, no App Configuration, other key conventions)
without re-architecture: ports, `ConfigState` + 3-way diff, plan → apply, `SecretString`, `status --check` and the command
budget are already universal. Three additive generalisations are missing:
1. **Remote as an abstraction** — ADR 0014 providers, App Service / Function App settings (done in 0.10.0 / 1.0.0).
2. **Key layout** instead of the hard-wired `<service>:` / `global:` (ADR 0004 becomes the default of `KeyLayout`).
3. **Team-level environments** — optional `environments` in `azcfg.json` v2; onboarding «clone → `az login` → `pull`».

Settings levels: `profile.json` (developer) → `azcfg.json` (team) → `projects.json` (personal per project); precedence:
flag > personal fields > team (shared fields win) > developer > auto-detection. Moving config between sources needs no new
command: `diff dev@app dev`, `promote dev@app dev --key <pattern>`, then `RemoteDrift` in `status --check`.
No breaking changes: every new field defaults to today's behaviour. ADR 0015 (stage 12) is not written yet (task MV0).

### Етап 12. Маніфест v2: середовища команди і розкладка ключів — після 1.0.0

Контракт — ADR 0015 (MV0). Усе адитивне: без `azcfg.json` v2 поведінка як у 1.0.0; файл v1 лишається валідним; дефолт
розкладки = ADR 0004. Нових команд немає.

- [ ] **MV0. ADR 0015 + поправки ADR 0004, 0008, 0012** (оркестратор, до коду)
  - ADR 0015: `KeyLayout`, `environments` / `remotes` / `values|secrets.file` у маніфесті v2, пріоритет рівнів
    (прапорець > особисте в `projects.json` > `azcfg.json` > `profile.json` > автовизначення).
  - Поправки: ADR 0004 (конвенція — дефолт розкладки), ADR 0008 (режим і середовища можуть приходити з маніфесту),
    ADR 0012 (endpoints/resource id у маніфесті дозволені, опційно); власна назва JSON-цілі — вже ADR 0017 (S2).
  - Залежить від: 1.0.0

- [ ] **MV1. Core: `KeyLayout`** (TDD)
  - `KeyLayout(ServicePrefix, GlobalPrefix?)`, дефолт `("<service>:", "global:")`; `KeyMapper`, `ScopeMerger`, `JsonProjection`,
    `ListServicePrefixesAsync`-евристика сервісу приймають layout; `ServicePrefix = ""` — store/label належить застосунку;
    `GlobalPrefix = null` → `@global` і `//@global` дають `ApplyBlocker`. KV-назви `:` → `--` без змін.
  - Приймання: наявні тести без змін (дефолт); параметризований набір для трьох розкладок.
  - Залежить від: MV0

- [ ] **MV2. Модель і валідатор маніфесту v2**
  - `schemaVersion: 2`; опційні `layout`, `environments` (`mode`, на середовище `appconfig`, `label`, `protected`), `remotes`
    (як `ProjectBinding.Remotes`), `values|secrets.file`. Строга схема, value-free, канарковий `"value"` відхиляється;
    v1 читається як раніше; v2 у 1.0.0 → помилка з підказкою оновитися (вже поведінка v1-валідатора).
  - Залежить від: MV1

- [ ] **MV3. Розв'язання рівнів**
  - Середовища: є `environments` у маніфесті → для цього репо вони замінюють список профілю (без злиття по полях); `pull`/`use`
    без `profile.json` працюють (`init` не потрібен); `config list`, `status` показують джерело середовищ.
  - `layout`, `remotes` з маніфесту потрапляють у binding як спільні поля (правило поправки 2 ADR 0012).
  - Тести: сценарій `/cli-scenario-test` «новий розробник»: порожній стан користувача + `azcfg.json` v2 → `pull` без `init` і
    без майстра.
  - Залежить від: MV2

- [ ] **MV6. Випуск** — README (онбординг «clone → `az login` → `pull`», розкладки ключів), `CHANGELOG.md`, `<Version>`.
  - Залежить від: MV3

## After the plan (contracts kept, not committed)
Taken only on the owner's decision after S15 of `docs/development-plan.md`.

### Editing on the map (former S15, moved here 2026-12-23)
Decided in S16 from real use. Cell edit and "Transfer to…" on a selection across services, with one grouped review. The drafted contract (would be
an ADR 0023 amendment); apply goes through the plan file and its stale check (S15):
- **Services without a local project are editable.** Reading, planning and applying take a service name; without a binding there is no
  snapshot to read or save, and the plan is 2-way against `BaseJson` with etags. The vault for a new secret is the most frequent one
  among the service's references, then among `global` ones, else it is chosen in the review (not remembered).
- **Several services at once.** Drafts are kept per service and environment; `global` keys have their own draft, so two services
  cannot change the same global key twice. The column header counts the pending changes of all services.
- **Apply** shows one review grouped by service, then applies one plan per service; the typed confirmation of a protected
  environment and the global confirmation are asked once per apply. A failure in one service is reported, does not stop or
  roll back the others, and its draft stays.
- An unreferenced secret can be linked to a key (a reference, no Key Vault write). Deleting secrets is out of scope.
- The `local` column is edited through the existing local edit, and only for services with a bound project.

### Per-user service settings
Vaults for new secrets and App Service / Function App remotes keyed by service name instead of `ProjectBinding`. Needed only if
choosing the vault in each review or binding remotes per clone proves annoying. Before code: an ADR amending 0006 / 0014, an
idempotent migration of `projects.json`, and **no "newest wins"** — two projects of one service with different vaults must ask the
person, because the choice decides where secrets are written.

### Copying a secret value between vaults
`SecretAction.CopyValue`: read and written inside Core only; the value never reaches the UI, logs, plans, `--json` or an agent.

### MCP server `azcfg mcp`
ADR 0022 (proposed). Not now (decision 34). When the plan file of S15 is stable, it is a thin layer over it: read a diff, make a plan, hand it to
the person, read the result, with no business logic of its own. Open before accepting it: without elicitation ADR 0022 D3 lets writes to
non-protected environments rely on the client's own approval, which is weaker than "every write is confirmed by the person".

### JSON keys (former S11)

#### Read first
ADR 0004, 0006, 0017, 0019, 0020; `JsonProjection`, `KeyMapper`, the App Configuration store, every `ILocalTarget`.

#### Step 0 — contract (orchestrator)
ADR (next free number) "JSON keys" (decision 14):
- Model: `ConfigValue.Json` (or a content type on the entry — decided in the ADR) for a key whose value is a JSON array or
  object; the App Configuration store reads and writes the content type `application/json` (today it is ignored, the value
  is a plain string). Verify and record which .NET provider versions expand such values into a section at runtime.
- Pull: a JSON key is written into nested local files as a real array/object under its key (format-preserving patch);
  `local.settings.json` (`FlatDictionary`) keeps it as a JSON string value.
- Push: a remote JSON key stays one key; a local array under a new key is one JSON key by default; an object only when
  the key is marked "store as one key" (where the mark lives — project setting or binding — decided in the ADR). The
  index keys `A:0`, `A:1` of such a key are never pushed separately.
- Diff/fingerprint: JSON values compared normalised (whitespace and property order ignored).
- Out of scope: JSON values inside Key Vault secrets; JSON keys of App Service remotes.

#### Agents
| Agent | Area | Work |
| --- | --- | --- |
| A | Core + Infrastructure | Model, store content type, `JsonProjection`/targets read/write, diff normalisation, CLI plan text |
| B | UI | Browse and the File lens show a JSON key as one row with its value; "Store section as one key" action; inspector support |

#### Done when
- `EdmConfig:EdmRecipients:AllowedEdrpou = ["123","456"]` (content type JSON) pulls as an array, pushes back as one key
  unchanged; a new local array pushes as one JSON key; scenario test; `azcfg ui --demo` screen; release PR (next free minor).

### Deletion journal (former S9)
**Postponed by the owner on 2026-12-08.** The draft below is kept as is; nothing of it is implemented. Before step 0 the
owner answers the open questions and re-checks the scope.

Owner 2026-12-07: deletions are tracked with their context and can be undone, separately for the local and the remote side.
It is **not** a config source and **not** the Sync basket (ADR 0021 D3): it never feeds sync, Browse or layers; it only
records what azcfg deleted and restores it on request.

#### What exists today (not covered)
- Push is upsert; deletes only with `--delete`, global deletes explicitly (ADR 0018); a draft can be discarded before apply.
- Nothing remembers a delete after it is applied: a local key removed by Browse › Remove, a duplicate resolution or a pull,
  or a remote key removed by `push --delete` / a draft, is gone except for Azure's own history (App Configuration
  revisions, Key Vault soft-delete).

#### Read first
ADR 0007 (secret safety), 0011 (AD-6, AD-7), 0018 (global deletes), 0019 (patch, stamps), 0020 (file set, duplicates), 0021.

#### Step 0 — contract (orchestrator): ADR (next free number; 0022 is the MCP server) "Deletion journal"
- **Entry** `DeletionEntry(Id, OperationId, At, Key, Side, Origin, Original, Operation)`:
  - `Side`: `Local` | `Remote` — a local delete and a remote delete are different entries, restored independently; one push
    that deletes on both sides shares an `OperationId`, so the UI groups them and offers "restore local", "restore remote", "both".
  - `Origin` (where): local — project, file name, `ProjectFileRole`, section, `//@global` marker; remote — environment,
    store endpoint, scope (`global`/service), label, Key Vault reference (vault + secret name).
  - `Original`: a plain value; a secret is **never stored** — only the reference and a fingerprint
    (`ISecretFingerprinter`), per the security invariants.
  - `Operation`: Remove local key, Duplicate resolution, Pull, Push `--delete`, Draft apply, Global delete.
- **Port** `IDeletionJournal` (Core): `AppendAsync`, `ListAsync(projectId)`, `MarkRestoredAsync`. Infrastructure: a JSON
  file in the user state folder (never in the repo), per project, with retention (proposal: 30 days or 500 entries).
- **Recording** in Core after a successful write only (a failed or refused write records nothing): `SyncService` push/pull,
  `DuplicateService`, local edits.
- **Restore** (`IDeletionService.RestoreAsync(entry, side)`), always as a normal reviewed change:
  - local: format-preserving patch back into the same file (ADR 0019, stamp check); the key exists with another value → a
    conflict to choose, never a silent overwrite;
  - remote App Configuration: set with `If-None-Match: *` (the key must still be absent) else a conflict; protected
    environments need the typed confirmation (AD-7);
  - Key Vault: a reference is restored as a reference; a deleted secret is recovered only through Key Vault soft-delete
    (`RecoverDeletedSecret`) when the vault has it and the user has the role; otherwise the entry says "not restorable";
  - a local secret (user-secrets, secrets target): its value is not journaled; restorable only from the Key Vault secret it
    references or was pushed to (pull of that key); otherwise "not restorable".

#### Agents
| Agent | Area | Work |
| --- | --- | --- |
| A | Core + Infrastructure | journal store, recording in every delete path, restore use case, scenario test (delete → restore local only / remote only) |
| B | UI | "Recently deleted" view (grouped by operation, filter by side/env/file), restore actions with review, inspector "Deleted here" history for a key |

#### Open questions for the owner (before step 0)
1. Local secrets: accept "not restorable unless in Key Vault", or keep their values encrypted per user (OS keychain/DPAPI — a new dependency)?
2. CLI: add `azcfg deleted` / `azcfg restore <id>` with `--json`, or UI only in its release?
3. Retention: 30 days / 500 entries per project?
4. Record only deletes, or also overwritten values (an "undo" for value changes)?

#### Done when
- Every delete path writes one entry with key, side, origin, time and the original (plain) value; no secret value in the
  journal file (security invariant test with a canary).
- Restore local only, remote only and both from one push `--delete`; a conflict when the key came back meanwhile.
- `dotnet build` + `dotnet test`; `azcfg ui --demo` screen "Recently deleted"; release PR (next free minor).

## Candidates (only with a concrete user and a separate ADR)
- Key Vault as a standalone remote (`AddAzureKeyVault` without App Configuration) — needs an ADR 0014 amendment.
- Container Apps as a remote.
- Git remote as a service-matching signal, vault ranking via Resource Graph, creating Key Vaults.
- "Used in code" mark on the map: first a text search of key segments (`ProjectSourceProbe`), never shown as "unused";
  a Roslyn analysis of `IConfiguration` / `IOptions<T>` only if the text search is not enough (owner decision 25, 2026-12-21).
- Options class → expected keys (class as the source of truth, missing / extra keys) — only if needed after S15; its
  result could be a plan file with values to fill in.
- Code templates (e.g. options classes for `appsettings`) as a **separate project**, not a part of azcfg (owner idea, 2026-12-23).
- VS Code extension over `azcfg --json`; a desktop host over the same Core.
- Reading the project's C# configuration setup (`Program.cs` / host builder) to learn the real load order of config
  files instead of the ADR 0017 D6 model (deferred by the owner, 2026-12-04; would revisit the "never scan code" line).
- Platform keys of App Settings (`WEBSITE_*`, …) and deployment slots in the key model (out of scope of S5–S8; platform
  keys are never read today, ADR 0014 amendment 2 rule 3).

## Never
- From the review of 2026-12-21: one read/write interface shared by local files and Azure sources (decision 17);
  generating options classes from JSON (IDEs already do it, decision 25).
- From ADR 0012 (amendment 2): `adopt`, discovery scanners (`launchSettings`, `.env*`, `docker-compose*`,
  `.github/workflows`), drift report, secret sources/tiers/`KeySpec` in the manifest, convention profiles and `standardize`,
  CI/CD model and GitHub Actions generation, `pull`/`push` driven by a full manifest.
- An env-var / `.env` manager, continuous App Configuration → App Service sync, secrets or KV values in any
  git-tracked file (values-only sync into tracked `appsettings*.json` is allowed from 0.9.0 — ADR 0017, plan S2).
