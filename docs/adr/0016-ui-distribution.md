# 0016. Дистрибуція UI: `azcfg ui` у dotnet tool

Status: accepted (2026-11-21). Реалізовано задачею X1 (`docs/ui-mvp-plan.md`). Спирається на ADR 0010 (AD-1: loopback,
токен, cookie) і на бюджет команд CLI (ADR 0013).

## Context
- UI (`src/AzCfg.Ui`, Blazor Server + Fluent UI + Monaco) існував лише як окремий застосунок (`dotnet run --project
  src/AzCfg.Ui`). Користувач CLI мав би ставити й версіонувати два артефакти з двома станами.
- Мета: один пакет `AzCfg`, одна версія, один user state (`~/.azcfg`), запуск командою `azcfg ui`.
- Ризик: dotnet tool пакується через `publish`; статичні веб-ресурси (`wwwroot`, `_content/<lib>/**`,
  `<app>.staticwebassets.endpoints.json`) потрапляють у пакет лише для проєкту з Web SDK.

## Decision
- `azcfg ui [--port N] [--no-browser] [--demo[=empty]] [--json]` — **launcher, а не workflow-команда**: +1 команда верхнього
  рівня (прийнято 2026-11-20, виняток із бюджету ADR 0013). `--demo` без значення = `full`; `--port` за замовчуванням 0
  (вільний порт ОС). Хост слухає лише `127.0.0.1`.
- Вивід: звичайно — лише login-URL з одноразовим токеном (як у `dotnet run`). З `--json` — один рядок
  `{"url":"http://127.0.0.1:<port>/login?t=<token>"}`; процес працює до Ctrl+C. Токен ніколи не потрапляє в `ILogger`.
- Межі: `AzCfg.Ui` віддає `UiHost.RunAsync(UiHostOptions, CancellationToken)`; `Program.cs` лишається для `dotnet run`.
  `AzCfg.Cli` посилається на `AzCfg.Ui`; `UiCommand` — тонкий (парсинг, Ctrl+C, виклик `UiHost`), без бізнес-логіки.
  `UiHostOptions` отримав `Json`.
- `AzCfg.Cli` переходить на `Microsoft.NET.Sdk.Web` (+ `<IsPackable>true`, бо Web SDK за замовчуванням вимикає pack).
  Явні `PackageReference` на `Microsoft.Extensions.DependencyInjection`/`Logging` прибрано з Cli: їх надає спільний
  фреймворк `Microsoft.AspNetCore.App` (інакше NU1605: транзитивні Fluent UI/BlazorMonaco тягнуть 10.0.15 проти 10.0.10).
  `EnableHotReloadInRuntimeConfigDevFile=false` у Cli: інакше в Debug обидва проєкти додають один і той самий
  hot-reload JS-модуль, і збірка падає («scoped css bundles do not have matching endpoints»).
- Корінь статичних ресурсів: коли UI запущено з інсталяції tool, `ContentRootPath`/`WebRootPath` беруться з
  `AppContext.BaseDirectory`, а `ApplicationName` — з збірки, що має `<name>.staticwebassets.endpoints.json` поряд
  (`AzCfg.Cli`, не `AzCfg.Ui`; `MapStaticAssets` шукає маніфест за іменем застосунку). Інакше (`dotnet run`, тести) —
  дефолти ASP.NET Core. Реалізація: `AzCfgUiApp.CreateWebOptions`.
- JS-ініціалізатори (поправка 2026-12-01, 0.7.1): Blazor дізнається про них з `/_blazor/initializers`, який читає
  `<ApplicationName>.modules.json` з web root. SDK за замовчуванням називає файл `$(PackageId).modules.json`
  (`AzCfg.modules.json`), тому в 0.6.0 і 0.7.0 список був порожній: Fluent UI не завантажувався, circuit падав на першому
  JS-виклику (біла сторінка). У Cli задано `JSModuleManifestRelativePath=$(AssemblyName).modules.json`; регресію ловить
  `tests/AzCfg.Cli.Tests/UiStaticAssetsTests.cs`.
- CI: скрипт `.github/scripts/pack-smoke.sh` викликається з `ci.yml` і `publish-cli.yml` (перед `nuget push`):
  pack → `dotnet tool install --tool-path <tmp>` з єдиним джерелом — текою пакета (інакше вже опублікована версія могла б
  прийти з nuget.org) → `azcfg ui --demo --no-browser --json --port 5199` з чужого cwd → `GET /login?t=` = 302
  (cookie зберігається) → `GET /` = 200 → `/_blazor/initializers` = 200 і містить Fluent `lib.module.js`, кожен шлях зі
  списку = 200 → по одному ресурсу `_content/Microsoft.FluentUI…` і `_content/BlazorMonaco` = 200 →
  `ui-circuit-check.mjs` у headless-браузері → у лозі сервера немає `fail:`/`crit:`/unhandled exception → kill.
- `.github/scripts/ui-circuit-check.mjs` (DevTools Protocol, без пакетів: Node 20.10+ і встановлений Chrome/Chromium/Edge,
  `CHROME_BIN` перевизначає пошук; обидва є на `ubuntu-latest`): компоненти `fluent-button`, `Blazor.theme` і `KeyCode`
  визначені, welcome-вкладка відрендерена circuit-ом, клік по demo-теці показує `Orders.Api` (circuit живий), без
  помилок у консолі та відповідей HTTP ≥ 400 (крім favicon). Playwright не додаємо.

## Spike result (2026-11-21, SDK 11.0.100 preview, runtime 10.0.15)
- Лише `ProjectReference` на `AzCfg.Ui` при `Microsoft.NET.Sdk` у Cli: пакет містить `AzCfg.Ui.dll`, але **без**
  `wwwroot` і без `staticwebassets.endpoints.json`, тож UI без стилів/Monaco. Тому потрібен Web SDK.
- З `Microsoft.NET.Sdk.Web`: у `tools/net10.0/any/` є `wwwroot/` (власні ресурси UI, `_framework/`, ~405 файлів
  `_content/**` для Fluent UI і BlazorMonaco, br/gz-варіанти) і `AzCfg.Cli.staticwebassets.endpoints.json`;
  `AzCfg.Cli.runtimeconfig.json` вимагає `Microsoft.AspNetCore.App` (спільний фреймворк SDK, окремо нічого ставити не треба).
- Інстальований tool, запущений з довільного cwd: `/login?t=` → 302, ресурси `_content/Microsoft.FluentUI…` і
  `_content/BlazorMonaco/jsInterop.js` → 200, без CDN. Smoke-скрипт пройшов локально (Windows, Git Bash).
- Побічний ефект: пакет містить і `AzCfg.Ui.exe` (apphost залежності). Безпечно, на розмір не впливає суттєво; не чіпаємо.

## Consequences
- Один пакет і одна версія для CLI та UI; `azcfg` тепер залежить від ASP.NET Core shared framework (є в .NET SDK, а
  користувачу tool потрібен лише .NET runtime з ASP.NET Core — для `dotnet tool install` це SDK, тож не вимога).
- Розмір пакета росте (~7.7 MB, переважно Monaco); CLI-команди не змінюються, їх старт не зачеплено (Web SDK
  не додає хостинг у CLI-шлях).
- Регресії пакування ловить CI до публікації; нова залежність UI з власними статичними ресурсами перевіряється тим самим
  скриптом лише вибірково (Fluent UI, Monaco) — нові бібліотеки з ресурсами варто додати в цикл скрипта.
- Перевірка в браузері залежить від demo-даних і класів welcome-вкладки (`.az-welcome-title`, `.az-recent-item`,
  проєкт `Orders.Api`): змінюючи їх, оновіть `ui-circuit-check.mjs`.
- Реліз (версія, CHANGELOG) робить оркестратор, не X1.

## Amendment 1 (2026-12-12, 1.4.1): `azcfg ui [PATH]`, single instance, app window
- `azcfg ui [PATH]`: `PATH` (a folder, `.csproj` or solution; an explicit one must exist) defaults to the current directory.
  `LaunchTargets` decides what opens: a folder inside a project (it holds no `.sln`/`.slnx`/`.csproj`/`azcfg.json`, an ancestor
  holds a `.csproj`) opens that project's folder; else an explicit folder opens as it is, and the default path only when it holds
  one of those files; otherwise the last workspace (most recent `LastOpened`) is reopened. `--demo` ignores `PATH`.
- The request never travels as a path in a URL: the host queues a `LaunchRequest` under a random id (`LaunchRequests`, newest 16
  kept, taken once) and the login URL becomes `/login?t=<token>&launch=<id>`; `/login` forwards a well-formed id to
  `/?launch=<id>`, and the workspace section takes it once per host. `--json` still prints one line `{ "url": … }`.
- Project auto-open: after any folder opens, the UI selects the application project whose folder holds the launch path, else
  the last project selected in this folder (`WorkspaceEntry.LastProject`, per user, `ui/workspaces.json`), else the folder's only
  application project; a bound one opens its tab (Browse, active environment), an unbound one is only selected (no wizard).
- Single instance: a real host writes `<state root>/ui/host.json` (`pid`, loopback `address`, login `token`; per-user folder, the
  same token the console prints) and removes it when it stops. A second `azcfg ui` whose file names a live process posts
  `{ path, isDefault }` to `POST /api/launch` with the token in `X-AzCfg-Token`; the host answers with a login URL for a new
  window, which the second process prints and opens, then exits. A missing/stale file, a dead process, no answer in 3 s or a
  refusal starts a new host. The demo never reuses a host and writes no file.
- App window: the URL opens with Edge, else Chrome, else Chromium as `--app=<url>` (`AppWindowBrowser`, known install paths on
  Windows/macOS, `PATH` on Linux), else the default browser; `--no-browser` unchanged. No desktop shell (owner decision 15).
