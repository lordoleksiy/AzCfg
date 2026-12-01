# CLI — історія MVP і беклог

> **Статус (2026-12-01):** етапи 1–10 виконано й випущено (CLI 0.1.0–0.7.0, історія — `CHANGELOG.md`; рішення — ADR і
> `docs/architecture.md`). Поточна робота — лише `docs/finalization-plan.md` (0.7.1). Етапи 11–12 нижче — **беклог**:
> не в роботі, беруться лише за рішенням власника (тоді — окрема сесія оркестратора і ADR).
> Де текст задачі розходиться з ADR — правильний ADR.

Робочий процес: одна гілка `master`; задача = `feature/<id>-<slug>` від `origin/master` → PR у `master` (`/feature`);
реліз = окремий PR зі зміною `<Version>` (публікує лише він, `--skip-duplicate`). Паралельні агенти — у власних worktree.

## Принципи
- Логіка живе в трьох сервісах Core (`SetupService`, `ProjectService`, `SyncService`) і статичних хелперах
  (`KeyMapper`, `ScopeMerger`, `JsonProjection`, `ThreeWayDiff`). Новий клас/порт — лише якщо без нього не можна
  (межа IO/Azure).
- Готові бібліотеки замість власного коду, якщо вони є (див. задачі). Пакети — лише через `Directory.Packages.props`.
- Core тестується на fake-реалізаціях портів, написаних вручну в `tests/AzCfg.Core.Tests/Fakes/` (без mock-бібліотек).
- Кожна задача Infrastructure сама реєструє свій тип в `AddAzCfg()`.
- Не роби нічого поза своєю задачею.

## Ключові рішення MVP
- **Pull повністю перезаписує** локальні цілі (значення → `ValuesTarget`, секрети → `SecretsTarget`; якщо ціль
  одна — один запис), крім ігнорованих ключів (ADR 0008). Щоб не втратити локальні зміни, pull відмовляє, якщо є
  незапушені зміни (див. E1), поки не передано `force`.
- **Захищене середовище**: `ConfigEnvironment.IsProtected`. За замовчуванням визначається за назвою
  (`prod`, `production`, `prd` — без урахування регістру), користувач може змінити в `init`. Apply в захищене
  середовище вимагає ввести його назву.
- **Активне середовище проєкту**: `ProjectBinding.ActiveEnvironment` — яке середовище зараз у локальних файлах.
  Команди без `--env` працюють з ним. `azcfg use <env>` = pull цього середовища + запам'ятати його активним.
- **Promote** (`azcfg promote dev stage`): беремо ключі сервісу, які є в `dev`, але відсутні в `stage`;
  відкриваємо їх як edit JSON для `stage`; розробник правиться під stage; plan → push у `stage`.
  Promote лише **додає** ключі — ніколи не оновлює й не видаляє існуючі. Секрети не копіюються: вони приходять
  як `{ "@kv": "<name>", "value": null }`, і розробник мусить вписати значення для stage або прибрати ключ.
  `global:*` не промоутиться.

---

## Беклог (після 0.7.x, не в роботі)

### Етап 11. App Service / Function App settings — CLI 0.8.0

Контракт — ADR 0014 (провайдери) + поправка RP0. Обґрунтування потреби — `docs/cli-roadmap.md` §9: сервіси на App Service
тримають деплоєний конфіг в App Settings (часто без App Configuration у рантаймі), Functions — цільова аудиторія 0.6.0.
Нових команд немає: `--remote`, сторона `env@remote`, `config project.remote.*`. Значення секретів — як і раніше, ніде.

- [ ] **RP0. Поправка ADR 0014** (оркестратор, до коду)
  - Етап 11 заплановано (знімається умова «лише за потреби»); додається: сторона `env@remote` у `diff`/`promote`,
    `promote --key`, `HealthCheckKind.RemoteDrift`; явно — поправка 2 ADR 0012 перекриває «`project.*` never the manifest».
  - Залежить від: 0.7.0

- [ ] **RP1. Core: провайдери** (`Core/Remotes`, TDD)
  - `RemoteKind`, `RemoteCapabilities`, `RemoteLocation`, `IRemoteConfigProvider`; `AppConfigurationProvider(IConfigStore)` —
    поточна поведінка, винесена з `SyncService` без змін; `SyncService` працює через `IEnumerable<IRemoteConfigProvider>`;
    `RemoteResolver` (static).
  - Приймання: **усі наявні тести проходять без змін**; правила capabilities (немає `ServiceScopes` → `ApplyBlocker` для
    global, немає `Labels` → label ігнорується, немає `PerKeyConcurrency` → read-modify-write з перевіркою `Before`,
    `RestartsOnWrite` → `SyncWarningKind.RestartsApp`) — на фейковому провайдері.
  - Залежить від: RP0

- [ ] **RP2. Infrastructure: `IAppSettingsStore`** (порт у Core, реалізація через ARM)
  - `ReadAsync(resourceId, slot)` → `AppSettingsSnapshot(Settings, ETag)`, `ReplaceAsync(resourceId, slot, settings, expectedETag)`;
    Web App і Function App, слоти; 412 → `ApplyResult.Failed`; помилки доступу — через `AzureErrors`. DI в `AddAzCfg()`.
  - Залежить від: RP1

- [ ] **RP3. Core: `AppServiceSettingsProvider`**
  - `A__B` ↔ `A:B` (читання приймає обидва, запис — `__`); `@Microsoft.KeyVault(SecretUri=…)` ↔ `ConfigValue.KeyVaultRef`;
    усе `ConfigScope.Service`; `PlatformIgnore`: `WEBSITE_*`, `FUNCTIONS_*`, `AzureWebJobs*`, `APPLICATIONINSIGHTS_*`,
    `APPINSIGHTS_*`, `SCM_*`. Capabilities: `Delete`, `KeyVaultReferences`, `RestartsOnWrite`.
  - Тести: мапінг, KV-референси без читання значень, platform-ключі не потрапляють у plan, конфлікт при зміні між read і replace.
  - Залежить від: RP1 (паралельно з RP2 — на фейку порту)

- [ ] **RP4. Прив'язка і CLI `--remote`**
  - `ProjectBinding.Remotes` (`RemoteBinding(Name, Kind, LocationByEnvironment)`, опційне, старі `projects.json` без міграції);
    `config set project.remote.<name>.<env> <resource-id>[@<slot>]` (kind — з типу ресурсу); `--remote <name>` для `pull`,
    `use`, `status`, `diff`, `plan`, `push`, `edit`; знімки не-основного ремоута — `snapshots/<repo>/<env>@<remote>.json`.
  - Без `--remote` — рівно поведінка 0.7.0 (`appconfig`).
  - Тести: сценарій `/cli-scenario-test` Function App: `config set project.remote…` → `pull --remote app` у
    `local.settings.json` → зміна → `plan --remote app` (warning `RestartsApp`) → `push`.
  - Залежить від: RP2, RP3

- [ ] **RP5. Між ремоутами: `env@remote`, `promote --key`, `RemoteDrift`**
  - `diff dev@app dev`, `promote dev@app dev [--key <pattern>]` (міграція App Service → App Configuration і навпаки; KV-референси
    переносяться як референси); `promote --key` працює і без ремоутів.
  - `status --check`: `RemoteDrift` (Warning) — ключ є в основному і в іншому ремоуті одного середовища з різними значеннями
    (секрети — за назвою/референсом, не за значенням).
  - Тести: усі форми сторін; platform-ключі не мігрують; канарковий секрет відсутній у `--json`.
  - Залежить від: RP4

- [ ] **RP6. Випуск 0.8.0** — README (сценарії App Service і Functions, міграція в App Configuration), `CHANGELOG.md`,
  `<Version>`; UI: вибір ремоута — окрема задача UI-плану після релізу.
  - Залежить від: RP5

### Етап 12. Маніфест v2: середовища команди і розкладка ключів — CLI 0.9.0

Контракт — ADR 0015 (MV0). Усе адитивне: без `azcfg.json` v2 поведінка як у 0.8.0; файл v1 лишається валідним; дефолт
розкладки = ADR 0004. Нових команд немає.

- [ ] **MV0. ADR 0015 + поправки ADR 0004, 0008, 0012** (оркестратор, до коду)
  - ADR 0015: `KeyLayout`, `environments` / `remotes` / `values|secrets.file` у маніфесті v2, пріоритет рівнів
    (прапорець > особисте в `projects.json` > `azcfg.json` > `profile.json` > автовизначення).
  - Поправки: ADR 0004 (конвенція — дефолт розкладки), ADR 0008 (режим і середовища можуть приходити з маніфесту),
    ADR 0012 (endpoints/resource id у маніфесті дозволені, опційно), ADR 0006 (власна назва JSON-цілі, лише git-ignored).
  - Залежить від: 0.8.0

- [ ] **MV1. Core: `KeyLayout`** (TDD)
  - `KeyLayout(ServicePrefix, GlobalPrefix?)`, дефолт `("<service>:", "global:")`; `KeyMapper`, `ScopeMerger`, `JsonProjection`,
    `ListServicePrefixesAsync`-евристика сервісу приймають layout; `ServicePrefix = ""` — store/label належить застосунку;
    `GlobalPrefix = null` → `@global` і `//@global` дають `ApplyBlocker`. KV-назви `:` → `--` без змін.
  - Приймання: наявні тести без змін (дефолт); параметризований набір для трьох розкладок.
  - Залежить від: MV0

- [ ] **MV2. Модель і валідатор маніфесту v2**
  - `schemaVersion: 2`; опційні `layout`, `environments` (`mode`, на середовище `appconfig`, `label`, `protected`), `remotes`
    (як `ProjectBinding.Remotes`), `values|secrets.file`. Строга схема, value-free, канарковий `"value"` відхиляється;
    v1 читається як раніше; v2 у 0.8.0 → помилка з підказкою оновитися (вже поведінка v1-валідатора).
  - Залежить від: MV1

- [ ] **MV3. Розв'язання рівнів**
  - Середовища: є `environments` у маніфесті → для цього репо вони замінюють список профілю (без злиття по полях); `pull`/`use`
    без `profile.json` працюють (`init` не потрібен); `config list`, `status` показують джерело середовищ.
  - `layout`, `remotes` з маніфесту потрапляють у binding як спільні поля (правило поправки 2 ADR 0012).
  - Тести: сценарій `/cli-scenario-test` «новий розробник»: порожній стан користувача + `azcfg.json` v2 → `pull` без `init` і
    без майстра.
  - Залежить від: MV2

- [ ] **MV4. JSON-ціль із власною назвою файлу**
  - `appsettings-local` + `file` (напр. `appsettings.Development.json`) у маніфесті й `config set project.values
    appsettings-local:<project>#<file>`; ціль приймається лише якщо файл git-ignored і не tracked (і для значень).
  - Залежить від: MV0

- [ ] **MV5. `status --check`: `LocalTargetNotLoaded`** (Warning, евристика)
  - Ціль, яку застосунок, імовірно, не читає: `appsettings.local.json` / власна назва не згадується в `*.cs` проєкту;
    user-secrets без `UserSecretsId`. Лише назви файлів у звіті; без блокування.
  - Залежить від: MV0

- [ ] **MV6. Випуск 0.9.0** — README (онбординг «clone → `az login` → `pull`», розкладки ключів), `CHANGELOG.md`, `<Version>`.
  - Залежить від: MV3, MV4, MV5

## Поза MVP
Кандидати — лише з конкретним користувачем і окремим ADR:
- Прив'язка без локальних цілей (застосунок читає App Configuration у рантаймі, azcfg — лише `edit`/`diff`/`status`).
- Key Vault як самостійний ремоут (команди з `AddAzureKeyVault` без App Configuration) — потребує поправки ADR 0014.
- UI «ефективна конфігурація» (read-only шари `appsettings*.json` → ціль → env vars), Container Apps як ремоут.
- `promote --changed`, git remote як сигнал для зіставлення сервісу, ранжування vault-ів з Resource Graph, створення Key Vault.

Не плануються (`docs/cli-roadmap.md` §9):
- З ADR 0012 (поправка 2): `adopt`, discovery-сканери (`launchSettings`, `.env*`, `docker-compose*`, `.github/workflows`),
  drift-звіт, джерела/tier-и секретів/`KeySpec` у маніфесті, профілі конвенцій і `standardize`, CI/CD-модель і
  генерація GitHub Actions, `pull`/`push` за повним маніфестом.
- Менеджер env vars / `.env`, запис у tracked `appsettings*.json`, постійна синхронізація App Configuration → App Service.
(`LabelResolver` реалізовано в 0.2.0 — ADR 0008; `diff` і `status --check` — етапи 8–9.)
