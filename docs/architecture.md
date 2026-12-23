# AzCfg — локальний менеджер Azure App Configuration + Key Vault

Інструмент для розробників: двостороння синхронізація конфігів між Azure App Configuration / Key Vault
та локальними файлами (.NET проєкти), плюс редагування App Configuration у форматі JSON.

## Ключові рішення (узгоджено)

### Продукт
- **Zero-config**: жодних обовʼязкових файлів у репо. Розробник один раз проходить майстер `azcfg init`,
  далі просто `azcfg pull / edit / push`.
- Опційний маніфест проєкту `azcfg.json` у репо (ADR 0012, поправка 2; CLI 0.7.0) — спільні налаштування прив'язки
  (сервіс, цілі, vault-и), щоб колега після clone робив `pull` без майстра; замінює нереалізований `.azcfg.yaml`.
  Без маніфесту zero-config працює як раніше.
- Розробники мають право змінювати App Configuration напряму → push іде прямо в Azure (не через pipeline).
- Стек: **.NET**. Core — class library; клієнт зараз — CLI (`dotnet tool`), у майбутньому UI.

### Конвенція ключів компанії
- Сервісні ключі: `<service-name>:<Key:Path>`, напр. `crm-api-service:ConnectionStrings:Crm`.
- Глобальні: `global:<Key:Path>`.
- Pull: беремо `global:*` + `<service>:*`, зрізаємо префікс, сервісні перекривають global (з provenance).
- Push: за замовчуванням scope = сервіс; зміна `global` — лише явно (секція `@global`) + окреме попередження.
- Назви секретів KV: `:` → `--` (напр. `crm-api-service--ConnectionStrings--Crm`).
- Global-ключі в локальних JSON-файлах позначаються коментарем `//@global` у кінці рядка (ADR 0009):
  `LocalValue.Scope = Global`, push відносить такий ключ до `global` (з підтвердженням `TouchesGlobal`).
- Формат — властивість локальної цілі (`LocalTargetBinding.Format`, ADR 0006): `NestedJson` для user-secrets і
  `appsettings.local.json` (`Dataverse:ConnString` → `{"Dataverse":{"ConnString":"..."}}`, без scope-префікса);
  `FlatDictionary` — єдиний дозволений формат для `local.settings.json` (`Values` — плоский словник рядків,
  ключі `A:B` як є, без вкладеності; вкладений JSON для цієї цілі заборонено). `LocalSettingsTarget` — CLI 0.5.1
  (етап 10, LS1; ADR 0004, ADR 0006).

### Середовища (ADR 0002, ADR 0008)
- Два режими, обираються в `azcfg init --mode stores|labels` і зберігаються в профілі (`UserProfile.Mode`):
  - **окремий App Configuration на кожне середовище** (`StorePerEnvironment`, дефолт) — читаються **усі** labels
    store-а; дублікати ключа під різними labels → одна копія (`WriteLabel` > без label > перший за ordinal) +
    `SyncWarning(DuplicateLabels)`; нові ключі отримують `WriteLabel` (label середовища в профілі або `DefaultLabel`);
  - **один store, label на середовище** (`LabelPerEnvironment`) — читаються ключі без label + label середовища
    (label перемагає); запис лише з label середовища; ключ під іншим label / без label не змінюється — замість
    цього `Add` override + `SyncWarning(LabelOverride)`.
- Стратегії `IEnvironmentResolver`: `SeparateStoresResolver`, `LabelResolver`; `ProfileEnvironmentResolver` (DI)
  обирає за `profile.Mode`.
- `ConfigEnvironment(Name, StoreEndpoint, Label, IsProtected, WriteLabel)` — усі use cases працюють лише з ним.
  Після resolver-а `Label` — селектор читання (`null` = усі labels), `WriteLabel` — label для нових ключів.

### Автовизначення (Discovery)
- **App Config stores**: Azure Resource Graph (`Microsoft.AppConfiguration/configurationStores`) по всіх
  підписках; мапінг на середовища за тегом `environment`, потім за суфіксом назви (`-dev`, `-stg`, `-prod`).
  Fallback — ручне введення endpoint.
- **Сервіс проєкту**: реальні префікси з dev store (частина до першої `:`), зіставлені з назвою .csproj,
  папки, git remote, наявними ключами local.settings.json. Впевнений збіг — автоматично, інакше вибір. Запамʼятовується.
- **Цілі**: розробник сам вирішує, куди йдуть значення, а куди — секрети (ADR 0006); Core лише пропонує
  варіанти (`LocalTargetOption`), рішення не приймає. Варіанти: user-secrets і `appsettings.local.json`
  (MVP, вкладений JSON) та `local.settings.json` (Azure Functions; лише плоский `Values`, CLI 0.5.1). Вибір запам'ятовується в `projects.json` (`ProjectBinding.ValuesTarget`/`SecretsTarget`) — наступного
  разу `ProjectResolution.Existing` повертає його без повторних запитань. Пропонуються лише реальні цілі
  (ADR 0009): class library і тест-проєкти пропускаються (`ProjectInfo.IsLibrary`), `appsettings.local.json` —
  лише якщо поруч є будь-який `appsettings*.json` (без урахування регістру). Режим `gitignoreLocalFiles` (ADR 0009) дописує
  файл цілі в `.gitignore` проєкту під час bind/pull (`ILocalTarget.EnsureGitIgnoredAsync`). Якщо сервіс не визначається —
  `pull/use --service <name>`.
- **Значення в tracked `appsettings*.json` (ADR 0017, 0.9.0):** ціль `LocalTargetKind.AppSettings` (CLI `appsettings`) —
  `appsettings.json` або `appsettings.{Name}.json` поруч із `.csproj` (`LocalTargetBinding.FileName`, `#<file>` у CLI,
  `file` у `azcfg.json`); **лише значення** — ніколи не ціль секретів (`IsSafeForSecrets = false` навіть якщо git-ignored,
  відхиляється в `BindAsync`, `config set project.secrets` і маніфесті). Для `AppSettingsLocal` той самий `FileName` дає
  власну git-ignored назву файлу (MV4). Ціль пишеться лише через порт `IPatchableLocalTarget` (`CheckPatchAsync`,
  `PatchAsync(LocalPatch)`): Infrastructure `AppSettingsTarget` + `JsonPatcher` змінюють значення на місці, зберігаючи
  коментарі, форматування, порядок ключів, trailing commas і `//@global`; `WriteAsync` кидає `NotSupportedException`.
- **Конвенції (ADR 0017 D7, захардкоджені):** `ProjectInfo.Kind` (`Library`, `Web`, `Worker`, `Functions`) з `.csproj`
  (`CsprojDetector`); `TargetConventions.Recommend` → Functions: значення + секрети `local.settings.json`; Web/Worker:
  значення `appsettings.local.json`, секрети user-secrets. Майстер прив'язки (UI) обирає рекомендацію за замовчуванням.
- **Шари конфігурації (ADR 0017 D6, лише читання):** `IConfigLayersService.GetAsync(binding, runtimeEnvironment)` →
  `ConfigLayers`: `appsettings.json` → `appsettings.{Runtime}.json` → user-secrets (лише `Development`) → прив'язані цілі,
  переможець для кожного ключа; Azure — рядок-довідка (знімок останнього pull, без мережі), не шар. Runtime-середовище
  задає викликач (UI, за замовчуванням `Development`), ніколи не з `launchSettings.json`. Секрети — лише fingerprint.
- **Key Vault — без хардкоду**:
  - читання: vault береться з URI в самому KV reference (`{"uri":"https://xxx.vault.azure.net/secrets/name"}`);
  - новий секрет: (1) вибір, збережений для проєкту/середовища → (2) найчастіший vault серед референсів сервісу →
    (3) серед `global:` референсів → (4) список з Resource Graph, ранжований (та сама RG, суфікс середовища), вибір
    користувача → (5) у майбутньому — створення vault.

### Конфігурація проєкту (ADR 0012, поправка 2 — CLI 0.7.0)
- **Маніфест** `azcfg.json` (git-tracked, найближчий від шляху проєкту вгору до кореня git): `schemaVersion`, `service`,
  `values`/`secrets` (`{ target, project }`), опційні `vaults` (середовище → URI). **Ніколи не містить значень**; строга
  схема відхиляє невідомі поля (`value`, `password`, …); нові поля — через підвищення `SchemaVersion` (v1 лишається валідним).
- **Спільне vs особисте:** маніфест — сервіс, цілі, vault-и; `ProjectBinding` (стан користувача) — `ActiveEnvironment`,
  `Ignore`, знімки. Є маніфест → його поля перемагають: `ResolveAsync` створює binding без майстра; інший сервіс → як
  `config set project.service` (скидання активного середовища і знімків).
- **Створення:** майстер першого `pull`/`use` пропонує «save as azcfg.json»; `config set project.shared true` — з поточної
  прив'язки. Є маніфест → `config set project.service|values|secrets|vault.<env>` пишуть і його.
- **Перевірки** в `status --check`: `ManifestInvalid` (Error), `SecretLikeKeyInTrackedFile` (Warning, git-tracked
  `appsettings*.json` з непорожнім значенням під ключем на кшталт `password|secret|token|apikey|connectionstring`;
  правило — `Core/Security/SecretLikeKey`, спільне з sync). 0.9.0 (ADR 0017): `HealthSeverity.Info` (не провалює
  перевірку), `TargetNotConventional` (Info: прив'язка відрізняється від рекомендації), `LocalTargetNotLoaded` (Warning:
  `appsettings.local.json`/власний файл не згадано в `*.cs` проєкту — порт `IProjectSourceProbe`; user-secrets без
  `UserSecretsId`; `local.settings.json` у не-Functions проєкті).
- Відкладено (поза MVP): `adopt`, discovery-сканери, drift, tier-и секретів, профілі конвенцій і `standardize`, CI/CD-модель.

### Стан користувача (не в репо)
`%APPDATA%/azcfg/` (Linux/macOS: `~/.config/azcfg/`):
- `profile.json` — режим середовищ, `DefaultLabel`, `GitIgnoreLocalFiles`, середовища (endpoint, label, `IsProtected`); редагується
  `azcfg config list|get|set`;
- `projects.json` — repo path → сервіс, цілі, обраний vault, активне середовище, шаблони ігнору;
- `profiles/` — профілі конвенцій `<name>.json` (ADR 0012; активний — `UserProfile.ConventionProfile`);
- `snapshots/` — бази для 3-way diff (per repo + env);
- `cache/` — discovery, списки префіксів.

### Синхронізація
- Двостороння: **pull** — remote → local; **push** — local файли → remote (бібліотечний дефолт,
  `PushSource.LocalFiles`); **edit** — це push із джерелом `PushSource.EditedJson(json)`. Модель як
  Terraform: **plan → apply**.
- Один конвеєр для всіх напрямків: кожна сторона (remote, локальні файли, база з останнього pull)
  нормалізується в `ConfigState`, далі — 3-way diff (`ConfigDiff`: snapshot × локальний стан × поточний
  remote → `DiffItem` із `DiffKind`), далі — `SyncPlan` для застосування. `ISyncService.DiffAsync` віддає
  `ConfigDiff` напряму — цим користується майбутній UI для порівняння local/remote/base без обов'язкового
  plan/apply.
- Нормалізація (деталі — ADR 0007): значення або `StateValue.Plain`, або `StateValue.Secret(SecretUri?, Fingerprint)`
  — секрет ніколи не несе сам текст, лише fingerprint. Локальний ключ — секрет, якщо база/remote вже
  знають його як KV-референс, або (ADR 0018 D1) він прочитаний з окремого secrets-таргета (user-secrets) і невідомий
  базі та remote: тоді push планує новий секрет у Key Vault + референс (`CreateSecret`). Ключ із secrets-таргета, що в
  Azure plain, лишається plain з `SyncWarning(SecretKeyStoredPlain)`. Спільний таргет (`local.settings.json`): новий
  secret-like ключ — теж новий секрет; `LocalFiles.KeepPlain` (`--plain`) лишає його plain (ADR 0018 amendment 1).
  Секрет, чиє імʼя вже є у vault (або перевірка не вдалася), дає `SyncWarning(SecretExists)` і блокується
  `ApplyBlocker.ExistingSecretNotConfirmed` без `ApplyOptions.ConfirmExistingSecrets` (`--overwrite-secrets`).
  Кожна зміна секрету має `Change.SecretAction` (`NewSecret` / `NewVersion` / `LinkExisting`), `Vault` і `SecretName`; новий локальний
  секрет із fingerprint відомого секрету стає посиланням на нього (`RenamedFrom` — для перейменованого ключа); вимкнений секрет
  (`ISecretStore.GetPresenceAsync` → `Disabled`) — це `NewVersion`, а не новий; спільний секрет дає `SecretShared` (ADR 0018 amendment 2).
  Update зберігає теги та content type налаштування.
  Правило scope для push: локальна зміна ключа, що прийшов з `global`, створює override у scope сервісу (global
  ніколи не перезаписується мовчки); видалення global-ключа (ADR 0018 D3) — лише явне: прибраний з `@global` в edit
  JSON або `push --delete --key global:<Key>`; інакше `DeleteSkipped`. Видалення global — глобальна зміна (`TouchesGlobal`).
- Ключ одночасно у values- і secrets-таргеті (ADR 0018 D4) не ламає diff/status/plan/pull: береться копія з secrets,
  `SyncWarning(DuplicateLocalKey)` у status і plan, `ApplyBlocker.DuplicateLocalKey` блокує push саме цього ключа
  (у `--json` — лише нове значення `warnings[].kind = "duplicateLocalKey"`, без нових полів, коди виходу ті самі).
- Push з локальних файлів за замовчуванням — **upsert** (`PushSource.LocalFiles(Delete: false)`): лише Add/Update;
  локально видалені ключі дають `SyncWarning(DeleteSkipped)`. `--delete` (`plan`/`push`) додає Delete (ADR 0008).
- Локальний ігнор (`ProjectBinding.Ignore`, `azcfg ignore add|remove|list`): шаблон з `*` і необов'язковим
  `global:`; ігнорований ключ — власність локального файлу: pull його не перетирає, plan/push не бачать
  (`edit`/`promote` ігнор не застосовують).
- Попередження — дані: `SyncWarning(Kind, Key, Message)` у `PullResult.Warnings` і `SyncPlan.Warnings`.
- Запис в App Config з `If-Match: etag`; Core ставить label у кожен `Change`, Infrastructure пише рівно `entry.Label`.
- prod: apply вимагає ввести назву середовища.
- Секрети ніколи не пишуться у файли, що трекаються git (перевірка `.gitignore`); знімки (`snapshots/`)
  теж не містять значень секретів — лише fingerprint (`SecretString`, `ISecretFingerprinter`, ADR 0007).
- Key Vault у читаннях views (ADR 0019, поправка 1): fingerprints кешуються на процес (`SecretFingerprints`): версійний URI —
  один раз, безверсійний — один `ListNamesAsync` на vault і повторне читання лише при зміні `UpdatedOn`; до 4 паралельно;
  Refresh у UI очищує кеш. Значення секретів не кешуються ніколи; pull читає значення як і раніше.
- Auth: тільки `DefaultAzureCredential`. RBAC: читання — App Configuration Data Reader + Key Vault Secrets User;
  запис — App Configuration Data Owner + Key Vault Secrets Officer; `init` — Reader на підписках (Resource Graph).

### JSON-формат редагування
```json
{
  "ConnectionStrings": {
    "Crm": { "@kv": "crm-api-service--ConnectionStrings--Crm" }
  },
  "Features": { "UseNewPricing": true },
  "@global": { "Logging": { "Level": "Information" } }
}
```
- `{ "@kv": "name" }` → KV reference (content type `application/vnd.microsoft.appconfig.keyvaultref+json`). Для ключа без
  відомого секрету це референс на **існуючий** секрет (ADR 0018 D2): `name` або повний URI секрету; vault — прив'язаний
  до середовища або найчастіший; існування перевіряється (`ISecretStore.ExistsAsync`, без читання значення); не знайдено /
  немає vault → помилка плану з назвою ключа.
- `{ "@kv": "name", "value": "..." }` → створити/оновити секрет у KV, потім reference.
- Вкладеність → `:`, додається префікс сервісу (або `global` для `@global`).

### Поведінка sync (рішення MVP)
- **Pull повністю перезаписує** локальні цілі (значення → `ValuesTarget`, секрети → `SecretsTarget`; якщо ціль
  одна — один запис), крім ігнорованих ключів (ADR 0008). Щоб не втратити локальні зміни, pull відмовляє, якщо є
  незапушені зміни, поки не передано `force`.
- **Виняток — `AppSettings` (ADR 0017 D3–D5):** pull патчить лише **керовані** ключі (є в remote service + global або
  в знімку активного середовища), решта ключів файлу (`Logging`, `AllowedHosts`) не чіпається і не блокує pull. У
  plan/diff некеровані ключі — `SyncPlan.LocalOnly`/`ConfigDiff.LocalOnly` («local only, not pushed»), у план потрапляють
  лише вибрані (`--key`, чекбокс UI → `PushSource.LocalFiles.IncludeLocalOnly`). Pull блокується **до будь-якого запису**
  (`PullResult.BlockReason`): `TargetNotPatchable` (файл не можна безпечно пропатчити, причина в `BlockDetail`),
  `EnvironmentNotConfirmed` (захищене середовище у tracked файл без введеної назви — `PullOptions.ConfirmedEnvironment`),
  `LocalChanges`. Попередження: `TrackedFileChanged`, `SecretLikeKeyInTrackedFile`, `SecretKeyInTrackedFile` (значення з
  файлу для KV-ключа ігнорується, ніколи не пушиться).
- **Захищене середовище**: `ConfigEnvironment.IsProtected`. За замовчуванням визначається за назвою
  (`prod`, `production`, `prd` — без урахування регістру), користувач може змінити в `init`. Apply в захищене
  середовище вимагає ввести його назву.
- **Активне середовище проєкту**: `ProjectBinding.ActiveEnvironment` — яке середовище зараз у локальних файлах.
  Команди без `--env` працюють з ним. `azcfg use <env>` = pull цього середовища + запам'ятати його активним.
- **Promote** (`azcfg promote dev stage`): беремо ключі сервісу, які є в `dev`, але відсутні в `stage`;
  відкриваємо їх як edit JSON для `stage`; розробник правиться під stage; plan → push у `stage`.
  За замовчуванням Promote лише **додає** ключі; `--changed` додає ключі з іншим значенням (план — проти `Promote.BaseJson`,
  експорту цілі до редагування). Ключі ніколи не видаляються. Секрети не копіюються: вони приходять
  як `{ "@kv": "<name>", "value": null }`, і розробник вписує значення для stage, прибирає `"value"` (посилання на наявний секрет) або прибирає ключ.
  `global:*` промоутиться лише з `--with-global`.

## Архітектура

**Головне правило: Core нічого не питає і не друкує.** Він повертає дані (пропозиції, плани), рішення приймає клієнт.
Так CLI, `--json` режим і майбутній UI працюють через той самий API.

```
src/
  AzCfg.Core/             чиста логіка, БЕЗ Azure SDK і файлової системи
    Model/                ConfigEntry, ConfigValue, ConfigEnvironment, ConfigScope, EnvironmentMode, UserProfile,
                          EnvironmentCandidate, AzureResource, ProjectInfo, LocalTargetKind, LocalFileFormat,
                          LocalTargetBinding, LocalValue, ProjectBinding, SecretString
    Mapping/              KeyMapper, JsonProjection (@kv, @global), ScopeMerger, LabelSelector
    Environments/         SeparateStoresResolver, LabelResolver, ProfileEnvironmentResolver
    Sync/                 PushSource, StateValue, StateItem, ConfigState, DiffKind, DiffItem, ConfigDiff,
                          ThreeWayDiff, IgnoreRules, SyncPlan, Change, Conflict, PullResult, SyncWarning
    Security/             HmacSecretFingerprinter
    Health/               HealthService (IHealthService), HealthReport, AzureAccountCheck, EnvironmentCheck,
                          HealthFinding, HealthSeverity, HealthCheckKind (ADR 0013, поправка 0.5.0)
    Manifest/             ProjectManifest, ManifestTarget, ManifestSerializer, ManifestValidator (ADR 0012, 0.7.0)
    Abstractions/         IConfigStore, ISecretStore, IResourceDiscovery, ILocalTarget, IProjectDetector,
                          IEnvironmentResolver, IUserStateStore, ISecretFingerprinter, IAzureAccountProbe,
                          IProjectManifestStore, ITrackedSettingsReader (0.7.0),
                          IPatchableLocalTarget, IProjectSourceProbe, IConfigLayersService (0.9.0)
                          ILocalFileText (File lens: masked real file text, ADR 0021, 1.4.0)
    Layers/, Conventions/ ConfigLayers, ConfigLayersService; TargetConventions, TargetRecommendation (ADR 0017)
    UseCases/             SetupService, ProjectService, SyncService, UserSettingsService, LocalTargetOption,
                          ProjectSettingsService (project.* ключі `config`, ADR 0014), ProjectServiceGuard (--service)
  AzCfg.Infrastructure/
    Azure/                AppConfigStore, KeyVaultSecretStore, ResourceGraphDiscovery, AzureAccountProbe
    Local/                JsonFileTarget, UserSecretsTarget, AppSettingsLocalTarget, CsprojDetector
                          LocalSettingsTarget (0.5.1), AppSettingsTarget + JsonPatcher, ProjectSourceProbe (0.9.0)
    State/                JsonUserStateStore, JsonConventionProfileStore
    Project/              FileProjectManifestStore, FileConfigSourceScanner, FileMigrationExecutor
    DependencyInjection.cs   services.AddAzCfg()
  AzCfg.Cli/              Spectre.Console.Cli — тільки взаємодія з користувачем; дерево команд — CliApp.Configure
  AzCfg.DevConsole/       debug-harness: REPL, що виконує команди CLI in-process (F5 + breakpoints)
tests/
  AzCfg.Core.Tests/       основна маса тестів (маппінг, merge, diff); fakes портів — Fakes/
  AzCfg.Infrastructure.Tests/
  AzCfg.Cli.Tests/        тести команд + Scenario/ — end-to-end сценарії CLI на in-memory фейках
```

### Модель
`ConfigEntry.Key`, `StateItem.Key`, `DiffItem.Key`, `LocalValue.Key` — конфігураційний шлях **без**
scope-префікса (напр. `ConnectionStrings:Crm`); ключ стору будується через `KeyMapper.ToStoreKey(Scope, service, Key)`.

```csharp
public enum ConfigScope { Global, Service }

public abstract record ConfigValue
{
    public sealed record Plain(string Value) : ConfigValue;
    public sealed record KeyVaultRef(Uri SecretUri) : ConfigValue;
    public sealed record ResolvedSecret(Uri SecretUri, SecretString Value) : ConfigValue;
}

public sealed record ConfigEntry(string Key, ConfigScope Scope, ConfigValue Value, string? ETag = null, string? Label = null);
public sealed record ConfigEnvironment(string Name, Uri StoreEndpoint, string? Label, bool IsProtected, string? WriteLabel = null);
public enum EnvironmentMode { StorePerEnvironment, LabelPerEnvironment }
public sealed record UserProfile(IReadOnlyList<ConfigEnvironment> Environments,
    EnvironmentMode Mode = EnvironmentMode.StorePerEnvironment, string? DefaultLabel = null,
    bool GitIgnoreLocalFiles = false);

// decision 1: локальні цілі — розробник обирає, Core лише пропонує варіанти
public enum LocalTargetKind { UserSecrets, AppSettingsLocal, LocalSettings, AppSettings }
public enum LocalFileFormat { NestedJson, FlatDictionary }
public sealed record LocalTargetBinding(LocalTargetKind Kind, string ProjectPath, LocalFileFormat Format,
    string? FileName = null);                  // AppSettings: appsettings[.{Name}].json; AppSettingsLocal: власний *.json
// LocalSettings вимагає FlatDictionary, FileName — лише для AppSettings/AppSettingsLocal — валідується в конструкторі.

// decision 2: прив'язка памʼятає вибір значень/секретів окремо (можуть збігатися)
public sealed record ProjectBinding(
    string RepoPath, string Service,
    LocalTargetBinding ValuesTarget, LocalTargetBinding SecretsTarget,
    IReadOnlyDictionary<string, Uri> VaultByEnvironment,
    string? ActiveEnvironment = null,          // середовище, що зараз у локальних файлах
    IReadOnlyList<string>? Ignore = null);     // шаблони локального ігнору (ADR 0008)

// decision 4: пара ключ/значення локального файлу; Value не потрапляє у ToString (може бути секрет)
public sealed record LocalValue(string Key, string Value, ConfigScope Scope = ConfigScope.Service); // Scope — з //@global

// decision 5: секрет ніколи не друкується/серіалізується як є
public sealed class SecretString
{
    public string Reveal();           // явний доступ до значення
    public override string ToString(); // "***"
}
```

### Порти
```csharp
public interface IConfigStore
{
    IAsyncEnumerable<ConfigEntry> ReadAsync(ConfigEnvironment env, string service, CancellationToken ct);
    IAsyncEnumerable<string> ListServicePrefixesAsync(ConfigEnvironment env, CancellationToken ct);
    Task<ApplyResult> ApplyAsync(ConfigEnvironment env, string service, IReadOnlyList<Change> changes, CancellationToken ct);
    Task<IReadOnlyList<string>> ListLabelsAsync(Uri storeEndpoint, CancellationToken ct);
}
public interface IProjectDetector
{
    Task<IReadOnlyList<ProjectInfo>> DetectAsync(string repoPath, CancellationToken ct);
}
public interface ISecretStore
{
    Task<string> GetAsync(Uri secretUri, CancellationToken ct);
    Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct);
    Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct);   // лише властивості секрету, ніколи значення; 404 → false
    Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct);   // 1.1.1: імена + enabled, усі сторінки; ніколи значення чи версії
}
public interface IAzureAccountProbe
{
    Task<AzureAccountCheck> CheckAsync(CancellationToken ct);      // токен для management scope; ім'я акаунта з claims, токен не зберігається
}
public interface IResourceDiscovery
{
    Task<IReadOnlyList<AzureResource>> FindAppConfigStoresAsync(CancellationToken ct);
    Task<IReadOnlyList<AzureResource>> FindKeyVaultsAsync(CancellationToken ct);
}
public interface ILocalTarget
{
    LocalTargetKind Kind { get; }
    bool CanHandle(ProjectInfo project);
    Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct);
    Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct);
    Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct);
    Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct); // ADR 0009, лише файли в репо
}
public interface IEnvironmentResolver { IReadOnlyList<ConfigEnvironment> Resolve(UserProfile profile); }

// decision 5: знімки не містять значень секретів — лише fingerprint у ConfigState
public interface IUserStateStore
{
    Task<ConfigState?> LoadSnapshotAsync(string repoPath, string environment, CancellationToken ct);
    Task SaveSnapshotAsync(string repoPath, string environment, ConfigState state, CancellationToken ct);
    Task DeleteSnapshotsAsync(string repoPath, CancellationToken ct);  // усі середовища репо; при зміні project.service (ADR 0014)
    Task<byte[]> GetOrCreateFingerprintKeyAsync(CancellationToken ct); // персональний ключ, не в репо
    // + LoadProfileAsync/SaveProfileAsync, LoadBindingAsync/SaveBindingAsync
}
public interface ISecretFingerprinter { string Fingerprint(SecretString secret); } // HmacSecretFingerprinter
```

Порти маніфесту (ADR 0012, поправка 2):
```csharp
public interface IProjectManifestStore   // azcfg.json: найближчий угору до кореня git; атомарний запис
{
    Task<(ProjectManifest Manifest, string FilePath)?> FindAsync(string path, CancellationToken ct);
    Task SaveAsync(string filePath, ProjectManifest manifest, CancellationToken ct);
}
public interface ITrackedSettingsReader  // git-tracked appsettings*.json: шляхи ключів + HasValue, ніколи значення
{
    Task<IReadOnlyList<TrackedSettingKey>> ReadKeysAsync(string repoPath, CancellationToken ct);
}
public interface ILocalFileText         // File lens (ADR 0021): реальний текст файлу, секрети → "***" до виходу з реалізації
{
    Task<LocalFileText> ReadAsync(LocalTargetBinding file, ProjectBinding binding, CancellationToken ct);
    Task<SecretString?> RevealAsync(LocalTargetBinding file, string key, CancellationToken ct);
}
```

### Remotes (ADR 0014 amendments 2–3, CLI 0.10.0, UI 1.0.0)
- `ConfigEnvironment.Remote` (`BoundRemote`, `null` = the primary App Configuration remote) selects where an environment
  is read and written. `RemoteResolver.Resolve(env, binding, remote)` sets it; sync and comparison methods keep their
  signatures. Snapshots use `ConfigEnvironment.DisplayName` (`dev`, `dev@app`).
- `IRemoteConfigProvider` (`Core/Remotes`) serves non-primary remotes; `SyncService` takes `IEnumerable<IRemoteConfigProvider>`
  next to `IConfigStore`. Capabilities (`Delete`, `KeyVaultReferences`, `RestartsOnWrite`, service scopes, labels,
  per-key concurrency) drive the planning rules (`ApplyBlocker.GlobalNotSupportedByRemote`, `SyncWarningKind.RestartsApp`).
- `AppServiceSettingsProvider(IAppSettingsStore)` maps `A__B` to `A:B` and `@Microsoft.KeyVault(SecretUri=…)` to
  `ConfigValue.KeyVaultRef`. Platform keys and `BoundRemote.Keep` patterns are excluded from reads and preserved on writes.
- `IAppSettingsStore` (Infrastructure, `Azure.ResourceManager.AppService`) lists and replaces the application settings of
  a web app or slot; `IResourceDiscovery.FindAppsAsync` finds apps through Resource Graph.
- `MigrationPlanner` (static, pure) turns `MigrationInput` into a `MigrationProposal` (MoveToService, GlobalCandidate,
  AlreadyThere, Drift, Keep). `IMigrationService` reads the data and plans both steps: step 1 `PlanCopyAsync` (settings App
  Configuration does not hold yet, plain values as they are and Key Vault references as the same reference — no secret is
  read or created; used by `promote env@remote env` and the UI) and step 2 `PlanRemoveMigratedAsync`. Nothing is removed
  without an explicit second step.
- UI (`AzCfg.Ui.Application/Remotes`): `IRemoteService` (remote picker options, `Resolve`, app discovery, `project.remote.*`
  via `IProjectSettingsService`, "Mark Keep") and `IMigrationWorkflowService` (`MigrationView` rows — plain values and secret
  names only — and the two step previews as `PushPreview` with `PushOrigin.Migration`, applied by `ISyncWorkflowService`).
  `ProjectSession.SelectedRemote` picks the remote of a project tab; an environment on a remote is always remote-only and
  read-only in Browse. Health findings name their remote (`HealthFinding.Remote`, `ProblemRow.Remote`).

### Use cases: «пропозиція → рішення»
```csharp
ProjectResolution r = await projects.ResolveAsync(repoPath, ct);
// 1.4.1: без маніфесту і власного binding — правило BindingLookup, спільне з UI: binding теки проєкту (або предка, що
// вказує на цей .csproj); з кореня репозиторію — єдиний binding проєктів під ним (кілька різних → помилка з --project).
// 1.4.2: BindingLookup — єдиний, хто читає binding (FindForPathAsync, FindOwnAsync, ReloadAsync); далі всюди binding.RepoPath.
// r.Existing != null → клієнт використовує запамʼятований ProjectBinding без запитань;
// інакше клієнт обирає з r.TargetOptions (LocalTargetOption: Target, Exists, IsSafeForSecrets).
ProjectBinding b = await projects.BindAsync(repoPath, service, valuesTarget, secretsTarget, ct);

PullResult pulled = await sync.PullAsync(b, env, progress, force: false, ct); // Blocked, Warnings, Ignored
// 1.4.2: без snapshot і з локальними ключами, які pull видалив би чи змінив, → Blocked, UnmanagedLocalKeys (ADR 0013 amendment 2).

// push: бібліотечний дефолт — з локальних файлів (upsert; Delete: true додає видалення);
// edit — push відредагованого JSON; promote — нові ключі, з BaseJson також змінені.
SyncPlan plan = await sync.PlanPushAsync(b, env, new PushSource.LocalFiles(Delete: false), ct);
SyncPlan editPlan = await sync.PlanPushAsync(b, env, new PushSource.EditedJson(json), ct);
SyncPlan promotePlan = await sync.PlanPushAsync(b, stage, new PushSource.Promote(json, "dev"), ct);

// дані для майбутнього UI (порівняння local/remote/base), окремо від plan/apply:
ConfigDiff diff = await sync.DiffAsync(b, env, ct);

ApplyResult res = await sync.ApplyAsync(plan, new ApplyOptions(ConfirmedEnvironment: "prod"), ct);
```
```csharp
// ADR 0013 (поправка 0.5.0): `status --check`; кожна невдала перевірка — finding, не виняток; лише ключі й імена, без значень
HealthReport health = await healthService.CheckAsync(repoPath, ct);   // Account, Environments, Findings, HasErrors
```
- Прогрес: `IProgress<SyncProgress>`; логування: `ILogger<T>`.
- `SyncPlan` — record: CLI малює таблицю, `--json` серіалізує як є, UI показує diff.

### Пакети
`Azure.Identity`, `Azure.Data.AppConfiguration`, `Azure.Security.KeyVault.Secrets`,
`Azure.ResourceManager.ResourceGraph`, `Spectre.Console.Cli`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Logging`.

## CLI
```
azcfg init [--mode stores|labels] [--store <endpoint>] [--label <default>]   майстер середовищ
azcfg config list | get <key> | set <key> <value>   mode, defaultLabel, gitignoreLocalFiles,
                                             env.<name>.label|endpoint|protected; у прив'язаному проєкті
                                             (--project) ще project.service|values|secrets|vault.<env>|active|ignore,
                                             з 0.7.0 project.shared (azcfg.json)  [ADR 0014, ADR 0012 поправка 2]
azcfg status [--check]                       активне середовище, ⇡/⇣/конфлікти; --check — здоров'я (0.5.0)  [ADR 0013]
azcfg diff [<a>] [<b>] [--missing --all]     local ↔ env, env ↔ env, ключі, відсутні в частині середовищ  [ADR 0013]
azcfg diff --services [<a,b>] [--same]       карта: усі сервіси × усі середовища, без прив'язки проєкту (1.6.0)  [ADR 0023]
azcfg diff <a> <b> --secret-values           порівняння значень секретів: читає їх, лише на запит  [ADR 0024]
azcfg pull [--force] [--service <name>] [--key <p>]   App Config + KV → локальні файли (--key — лише вибрані)
azcfg use <env> [--force] [--service <name>] pull + зробити середовище активним
azcfg ignore add|remove <pattern> | list     локальний ігнор ключів
azcfg plan [--delete] / push [--delete]      локальні файли → App Config (за замовчуванням upsert);
           [--key <p>] [--force]          --key — лише вибрані; push --key K --force — конфлікт на користь local
azcfg plan --in <FILE> [--key <p>] [--plain <KEY>]  перевірка файлу плану, нічого не пише; exit 1, поки не всі рядки ready/noChange  [ADR 0024]
azcfg push --in <FILE> [--key <p>] [--plain <KEY>]  застосування файлу плану: перевірка заново, запис лише коли всі рядки готові  [ADR 0024]
azcfg edit [--set K=V] [--unset K]           JSON у $EDITOR (або патч без редактора) → plan → підтвердження → push
azcfg edit --set/--unset/--secret --plan [FILE]  той самий план для правки, без запису  [ADR 0024]
azcfg promote <from> <to> [--in <file>]      нові ключі <from> → <to> через редактор;
           [--changed] [--with-global]       також змінені ключі / global-ключі джерела
azcfg promote <from> <to> --plan [FILE]      план переносу у файл (1.7.0), без запису  [ADR 0024]
(без adopt/standardize/validate: azcfg.json — через майстер і project.shared, перевірки — status --check)
azcfg ui                                     локальний веб-UI (0.6.0, ADR 0016); --install-shortcut | --remove-shortcut (1.6.0)
azcfg ui --review <FILE>                     вкладка Review plan для файлу плану  [ADR 0024]
Глобальні: --env, --json, --yes, --project <path>
```
Бюджет команд (ADR 0013): нові команди — лише `status`, `diff` і `ui`; решта — прапорці й ключі `config`.
`--json` — з першого дня (база для VS Code extension / UI). Користувацька довідка — `README.md`.

## Стан і подальша робота
Випущено 0.1.0–1.4.0 (CLI, UI як `azcfg ui`, маніфест `azcfg.json`, значення в `appsettings*.json` і шари, App Service /
Function App settings як ремоути і міграція в CLI та UI, секрети при push, format-preserving patch, key-centric модель,
File lens і Sync basket) — історія в `CHANGELOG.md`, рішення — ADR. Довідник UI — `docs/ui-mvp-plan.md`. Журнал видалень
(1.5.0) відкладено власником 2026-12-08 (`docs/backlog.md`, «Deletion journal»). Беклог — `docs/backlog.md` (маніфест v2,
`KeyLayout`, ADR 0015); береться лише за рішенням власника.

## Key-centric model, file set, local duplicates (ADR 0020, 1.3.0)
A Browse row is a render-time projection of independent sub-models joined by key (sync diff, placement, runtime layers, draft,
problems); there is no stored aggregate. `ConfigRow` carries `IsUnmanaged`, `OverriddenBy`, `CaseMismatch`, `Copies`, `HasProblem`.
The project file set (`ProjectFileSet`, roles `ValuesTarget`/`SecretsTarget`/`Included`/`Excluded`) defaults from the bound
targets and the scan; the per-user override is `ProjectBinding.FileSet` in `projects.json`. `DuplicateDetector` finds same-layer
copies, `DuplicatePlanner` turns a `DuplicateResolution` into ordered `LocalPatch`es (destination first), `IDuplicateService`
applies them with stamp checks (ADR 0019). Sync and the CLI read an extra file only when it is explicitly included.

## File lens and Sync basket (ADR 0021, 1.4.0)
`ILocalFileText` (Infrastructure `LocalFileTextReader` over `JsonSyntaxParser`) returns the real text of one project file with
value spans and its stamp; every value `LocalSecrecy.IsMaskedInText` matches is replaced by `"***"` before the text leaves the
reader, an unparseable secrets file is withheld. The Browse File lens joins the spans with the key model for gutter marks. The
Sync basket (`SyncBasket`, `SyncLane`) lives in `ProjectSession` (keys only, per environment and lane, session lifetime); review
re-plans in Core and intersects the plan with the basket. Other features add keys through `IBasketFlow` (`SyncBasketFlow`).

## Environment map (ADR 0023, 1.6.0)
`IEnvironmentMapService` (`Core/Map`) reads each store once (`IConfigStore.ReadAllAsync`), the local layers of bound projects
(`BindingLookup.ListAsync`, `IConfigLayersService`) and, on request, vault secret names. `EnvironmentMapBuilder` is the pure projection: services are
key prefixes, a cell relates to the first readable environment that has the key, references compare by secret name. It is a display, not a
sync engine: nothing is written and `ISecretStore.GetAsync` is never called. Clients: the UI home tab and `azcfg diff --services`.

## Plan file (ADR 0024, 1.7.0)
`Core/Plans`: `PlanFile` (versioned, `PlanFile.Version = 1`) with `PlanFileRow`, `PlanFileSide` and `PlanExpected` is the contract
between CLI, UI and agents, read and written only by `PlanFileSerializer` (strict: an unknown or duplicate property is a
`PlanFileException`). It is never a serialized `SyncPlan`.
`IPlanFileService` makes a file (`CreateTransferAsync`, `CreateEditAsync`), checks it (`CheckAsync` returns `PlanCheck` and writes
nothing) and applies it (`ApplyAsync`). `PlanInput` (a typed value or a secret link) lives in memory only.
The file is input, not authority: status, secret action and warnings are computed on every read; `sensitive` can only be raised;
no secret value is ever in the file. A check runs before any write; an apply refuses the whole file when a selected row is neither
`ready` nor `noChange`.
Plans never read a secret value; `PlanTarget` lists vault names (`ListNamesAsync`) only. Helpers shared with `SyncService` live in
Core/Sync: `TransferSelection`, `SecretVaults`, `SecretActions`, `ApplySteps`.
`CompareOptions.SecretValues` is the only comparison that reads secret values (`SecretValueComparison`: `Same`, `Different`,
`Unreadable`). `SameSecret` (`ConfigComparisonItem`, `MapCell`) is a name-level hint that reads nothing.
Known limit: the write is not a transaction. A key changed between check and write fails alone (412); the other rows stay applied.
Clients: CLI `promote`/`edit --plan`, `plan --in`, `push --in`, `diff --secret-values`; UI Review plan tab (`ui --review`) and
Compare *Prepare transfer*.
