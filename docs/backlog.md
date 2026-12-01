# Backlog (after 1.0.0, not in work)

> Not in work. The active plan is `docs/development-plan.md` (S1–S4: 0.8.0 → 1.0.0, decided with the owner on
> 2026-12-01); it took over stage 11 (App Service / Function App settings → S3/S4) and, from stage 12, MV4 (custom JSON
> file) and MV5 (`LocalTargetNotLoaded`) → S2. What is left here is taken only on the owner's decision — then as a
> separate orchestrator session that starts with the ADR task (MV0). Where a task here differs from an ADR, the ADR wins.

## Why (analysis 2026-11-20, condensed)
AzCfg can serve third-party .NET teams (App Service / Functions settings, no App Configuration, other key conventions)
without re-architecture: ports, `ConfigState` + 3-way diff, plan → apply, `SecretString`, `status --check` and the command
budget are already universal. Three additive generalisations are missing:
1. **Remote as an abstraction** — ADR 0014 providers, App Service / Function App settings (now plan S3).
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

## Candidates (only with a concrete user and a separate ADR)
- Binding without local targets (the app reads App Configuration at runtime; azcfg only `edit`/`diff`/`status`).
- Key Vault as a standalone remote (`AddAzureKeyVault` without App Configuration) — needs an ADR 0014 amendment.
- Container Apps as a remote.
- `promote --changed`, git remote as a service-matching signal, vault ranking via Resource Graph, creating Key Vaults.
- VS Code extension over `azcfg --json`; a desktop host over the same Core.

## Never
- From ADR 0012 (amendment 2): `adopt`, discovery scanners (`launchSettings`, `.env*`, `docker-compose*`,
  `.github/workflows`), drift report, secret sources/tiers/`KeySpec` in the manifest, convention profiles and `standardize`,
  CI/CD model and GitHub Actions generation, `pull`/`push` driven by a full manifest.
- An env-var / `.env` manager, continuous App Configuration → App Service sync, secrets or KV values in any
  git-tracked file (values-only sync into tracked `appsettings*.json` is allowed from 0.9.0 — ADR 0017, plan S2).
