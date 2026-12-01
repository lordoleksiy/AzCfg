# AzCfg — finalization plan (0.7.1)

The only active plan. Scope decided with the owner on 2026-12-01: **stable 0.7.x** — make the published tool work,
release 0.7.1, stop. Stages 11–12 (0.8.0 App Service settings, 0.9.0 manifest v2) are backlog
(`docs/backlog.md`), not in work. UI tasks Q1 (integration tests) and Q2 (polish, measurements) are dropped.

## State (2026-12-01)
- `master` @ `a0645a8`, published **0.7.0**. F1 + F2 merged (PR #68): the packed tool now writes
  `AzCfg.Cli.modules.json` (`JSModuleManifestRelativePath` in `src/AzCfg.Cli/AzCfg.Cli.csproj`, ADR 0016), and
  `.github/scripts/pack-smoke.sh` + `ui-circuit-check.mjs` check the JS initializers and the Blazor circuit.
- Root cause and verification details: PR #68 and ADR 0016. Not yet seen: the pack smoke on `publish-cli.yml` (runs on F3).

| ID | Task | Who | Depends on | Status (2026-12-01) |
| --- | --- | --- | --- | --- |
| F1 | Fix the blank UI in the packed tool | agent | — | done (PR #68) |
| F2 | Pack smoke checks the JS initializers and the circuit | agent | — | done (PR #68) |
| F3 | Release 0.7.1 | orchestrator | F1, F2 | files prepared locally (uncommitted); own PR |
| F4 | Smoke of the published package | **user** | F3 merged and published | not started |
| F5 | Clean up branches and worktrees | orchestrator, **only with the user's OK** | — | local part done; remote branches left |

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

## F5. Clean-up
Done 2026-12-01 (owner's request): 12 agent worktrees removed, merged local branches deleted, `nupkg/` removed,
`.claude/launch.json` and `nupkg/` git-ignored. Left (needs the owner's OK, outward-facing): delete the merged remote
branches `feature/f1-ui-package-blank-page`, `feature/session-1-2-ui-w3-cli-0.6.0`, `feature/session2b-manifest`,
`feature/ui-session1-finish`, `feature/ui-session3-release`, `feature/ui-u1-workspace-environments`,
`feature/ui-u2-project-browse`.

## Done when
F1–F3 merged, 0.7.1 on NuGet, F4 passed by the user, F5 done or explicitly skipped.

After that this file is deleted: nothing is in work, the backlog is `docs/backlog.md`.
