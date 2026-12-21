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

## Postponed
- **Deletion journal (1.5.0, S9)** — record every delete with its origin and original value, restore locally and/or
  remotely. Planned 2026-12-07, postponed by the owner 2026-12-08; the draft and open questions are in
  `docs/development-plan.md` §S9.

## Candidates (only with a concrete user and a separate ADR)
- Binding without local targets — covered by the plan of 2026-12-21 (S13 service settings, S14 map of services not cloned locally).
- Key Vault as a standalone remote (`AddAzureKeyVault` without App Configuration) — needs an ADR 0014 amendment.
- Container Apps as a remote.
- `promote --changed` (planned in S15), git remote as a service-matching signal, vault ranking via Resource Graph, creating Key Vaults.
- MCP server `azcfg mcp` — planned in S16 (ADR 0022 accepted with amendment at step 0).
- "Used in code" mark on the map: first a text search of key segments (`ProjectSourceProbe`), never shown as "unused";
  a Roslyn analysis of `IConfiguration` / `IOptions<T>` only if the text search is not enough (owner decision 25, 2026-12-21).
- Options class → expected keys (class as the source of truth, missing / extra keys) — only if needed after S15.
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
