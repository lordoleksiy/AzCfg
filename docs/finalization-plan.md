# AzCfg — finalization plan (0.7.1)

The only active plan. Scope decided with the owner on 2026-12-01: **stable 0.7.x** — make the published tool work,
release 0.7.1, stop. Stages 11–12 (0.8.0 App Service settings, 0.9.0 manifest v2) are backlog
(`docs/mvp-plan.md` «Беклог»), not in work. UI tasks Q1 (integration tests) and Q2 (polish, measurements) are dropped.

## State (2026-12-01)
- `master` @ `69d3f6d`, published **0.7.0**. CLI stages 1–10 done; UI tasks F0…UX4, X1 done; 0.6.0 (`azcfg ui`) and
  0.7.0 (`azcfg.json`) released.
- **Blocker:** `azcfg ui` from the installed NuGet tool shows a blank / dead page (F1). Affects 0.6.0 and 0.7.0.
  `dotnet run --project src/AzCfg.Ui` is not affected.

| ID | Task | Who | Depends on | Status (2026-12-01) |
| --- | --- | --- | --- | --- |
| F1 | Fix the blank UI in the packed tool | agent | — | verified locally, in PR, not merged |
| F2 | Pack smoke checks the JS initializers and the circuit | agent (same PR as F1) | — | verified locally, in PR, not merged |
| F3 | Release 0.7.1 | orchestrator | F1, F2 | files prepared locally; own PR after F1 + F2 |
| F4 | Smoke of the published package | **user** | F3 merged and published | not started |
| F5 | Clean up branches and worktrees | orchestrator, **only with the user's OK** | F3 | not started |

F1 + F2 are one PR (`feature/f1-ui-package-blank-page` from `origin/master`); F3 is a separate PR that changes `<Version>`.
The F3 part (`<Version>`, `<PackageReleaseNotes>`, `CHANGELOG.md`) is not in the F1 + F2 PR.

## Verification (2026-12-01, local: Windows, SDK 11.0.100, runtime 10.0.15; SDK 10.0.x of CI not installed)
- Reproduced on the packed and installed unfixed 0.7.0: initializers `[]`, unstyled page, circuit exception
  `Blazor.theme.setBrandThemeFromSettings`.
- Fixed package (clean source copy, installed, run from an unrelated cwd): Fluent `lib.module.js` listed; demo folder →
  project tab → Browse / Compare / Sync → JSON editor (Monaco) work; no errors in the server log or browser console after
  the login; no requests outside `127.0.0.1`. The recommended one-line fix was enough, the fallback is not needed.
- `dotnet run --project src/AzCfg.Ui -- --demo`: renders, initializers listed (the only 404 is the dev-only Hot Reload
  settings file).
- `dotnet build` (0 warnings), `dotnet test` Debug and Release (2180 passed), `dotnet format --verify-no-changes`: green.
- `pack-smoke.sh`: fails on the unfixed 0.7.0 package, passes on the fixed package, also when it packs 0.7.1 itself from
  a clean source copy. `ui-circuit-check.mjs` alone also fails on the unfixed package.
- Not verified: the CI run on `ubuntu-latest` (SDK 10.0.x, Linux Chrome) — happens on the first PR.

---

## F1. Fix: UI from the installed tool renders a blank page

**Reproduce** (Git Bash, any temp dir `$T`):
```
dotnet pack src/AzCfg.Cli -c Release -o $T/pkg
dotnet tool install --tool-path $T/tool --add-source $T/pkg AzCfg --version 0.7.0
cd $T && $T/tool/azcfg ui --demo --no-browser --json --port 5199   # open the printed url
```
Observed: page shell without Fluent styling; ~1 s later the browser console shows
`There was an unhandled exception on the current circuit` and the UI stops reacting. Server log:
`JSException: Could not find 'Blazor.theme.setBrandThemeFromSettings' ('theme' was undefined)` at
`MainLayout.OnAfterRenderAsync` (`src/AzCfg.Ui/Components/Layout/MainLayout.razor:16`), then
`Could not find 'Microsoft.FluentUI.Blazor.Components.KeyCode.RegisterKeyCode'`.
In the browser: `GET /_blazor/initializers` → `[]`; `GET /AzCfg.modules.json` → 200; `GET /AzCfg.Cli.modules.json` → 404.

**Root cause.** Fluent UI Blazor v5 defines its web components and the `Blazor.theme` / `KeyCode` JS through a Blazor JS
initializer (`_content/Microsoft.FluentUI.AspNetCore.Components/Microsoft.FluentUI.AspNetCore.Components.lib.module.js`).
Blazor learns about initializers from `/_blazor/initializers`, which reads `<ApplicationName>.modules.json` from the web
root.
- In the tool, `AzCfgUiApp.CreateWebOptions` (`src/AzCfg.Ui/Hosting/AzCfgUiApp.cs`) sets `ApplicationName = "AzCfg.Cli"`
  — the owner of `AzCfg.Cli.staticwebassets.endpoints.json` (needed by `MapStaticAssets`, ADR 0016).
- The SDK names the module manifest `$(PackageId).modules.json` (`JSModuleManifestRelativePath` default in
  `Microsoft.NET.Sdk.StaticWebAssets.JSModules.targets`). `PackageId` of the Cli is `AzCfg`, so the package has
  `wwwroot/AzCfg.modules.json`, not `AzCfg.Cli.modules.json`.
- Result: no initializers → Fluent components undefined (blank/unstyled) → the first JS interop call kills the circuit.
- Under `dotnet run` the app name is `AzCfg.Ui` and `AzCfg.Ui.modules.json` exists, so the bug is invisible in dev.
- CI did not catch it: `.github/scripts/pack-smoke.sh` checks only `/login` → 302 and two static files → 200.

**Fix (recommended, one line, no code):** in `src/AzCfg.Cli/AzCfg.Cli.csproj` add
`<JSModuleManifestRelativePath>$(AssemblyName).modules.json</JSModuleManifestRelativePath>` (with a comment pointing to
ADR 0016), so the manifest matches `ApplicationName`.
Fallback if the endpoints manifest does not map the renamed file: in `CreateWebOptions` take `ApplicationName` from the
`*.modules.json` found next to the binaries and call `MapStaticAssets(<explicit endpoints manifest path>)`.

**Acceptance**
- Packed + installed tool, run from an unrelated cwd: `/_blazor/initializers` lists the Fluent `lib.module.js`; the
  workbench renders styled; no circuit error in the server log or browser console during: open the demo folder → open
  a project tab → Browse / Compare / Sync → open the JSON editor (Monaco).
- `dotnet run --project src/AzCfg.Ui -- --demo` behaves as before.
- `dotnet build AzCfg.slnx`, `dotnet test AzCfg.slnx`, `dotnet format AzCfg.slnx --verify-no-changes` green.

## F2. Pack smoke checks the JS initializers
`.github/scripts/pack-smoke.sh`, after the `/login?t=` → 302 step (keep the cookie: `curl -c/-b`):
- `GET /` → 200;
- `GET /_blazor/initializers` → 200, body contains `Microsoft.FluentUI.AspNetCore.Components.lib.module.js`;
- `GET` of every path in that body → 200.

No new dependencies (no Playwright). Update the CI description in ADR 0016 («CI: скрипт …») with these checks.
Acceptance: the script fails on the current 0.7.0 package and passes after F1.

Extended on the owner's request (HTTP checks cannot tell whether the circuit starts): `ui-circuit-check.mjs` drives the
installed headless Chrome/Edge over DevTools Protocol with plain Node (no packages) and the server log is checked for
errors; the install uses the package folder as the only source. Details in ADR 0016.

## F3. Release 0.7.1
One PR into `master`: `<Version>0.7.1</Version>` and `<PackageReleaseNotes>` in `src/AzCfg.Cli/AzCfg.Cli.csproj`;
`CHANGELOG.md` `## [0.7.1]` → `### Fixed`: "`azcfg ui` from the installed tool showed a blank page (Fluent UI scripts were
not loaded)". README unchanged unless F1 changes usage. Merging publishes (`publish-cli.yml` runs the pack smoke before
`nuget push`).

## F4. Smoke of the published package (user)
1. `dotnet tool update -g AzCfg` → `dotnet tool list -g` shows `azcfg` 0.7.1.
2. `azcfg ui --demo` — every screen opens, Monaco works, DevTools → Network: no CDN requests, console without errors.
3. On real Azure, in a bound repo: `az login` → `azcfg ui` → open folder → project → make dev active → local edit →
   Sync › push one change → draft with a new secret → choose vault → apply → check the reference and the secret in
   the portal → protected env: unlock + typed confirmation → Compare dev ↔ stage → `az logout` → AuthRequired → Retry.
4. Problems found → new F-tasks here (patch 0.7.2), not fixes during the smoke.

## F5. Clean-up (only with the user's OK; deletions are not reversible for unpushed work)
- 12 worktrees in `.claude/worktrees/agent-*` (all on merged feature branches) → `git worktree remove` + `git worktree prune`.
- Local branches merged into `origin/master` (`feature/pc*`, `feature/ui-*`, `feature/ux4-*`, `feature/session*`,
  `worktree-agent-*`) → delete; remote merged branches (`feature/session-1-2-ui-w3-cli-0.6.0`,
  `feature/session2b-manifest`, `feature/ui-session1-finish`, `feature/ui-session3-release`,
  `feature/ui-u1-workspace-environments`, `feature/ui-u2-project-browse`) → delete on origin.
- Untracked: `nupkg/AzCfg.0.1.0.nupkg` (old local pack) → delete; `.claude/launch.json` → commit (dev-server config for
  the browser preview) or add to `.gitignore` — owner's choice.

## Done when
F1–F3 merged, 0.7.1 on NuGet, F4 passed by the user, F5 done or explicitly skipped.
