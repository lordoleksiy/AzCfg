# 0020. Key-centric configuration model, project file set, local duplicates

Status: accepted (owner decisions 2026-12-04; session S7, release 1.3.0; `docs/development-plan.md` §S7). Extends ADR 0017 D3/D6,
ADR 0018 D4 (duplicate blocker), ADR 0019 (patch writes, stamps).

## Context
Browse shows a key as one row, but what a developer needs is spread over independent sources: sync state, where the key lives
(Azure scope/label/reference, local files), the runtime value (layers), drafts, problems. Duplicates are only detected between
the values and secrets targets, and AzCfg sees only the two bound files, not the other `appsettings*.json` of the project.

## Decision

### D1. Key model = a projection, not a stored aggregate
A Browse row/inspector is built at render time from sub-models joined by key; each keeps its own source, cache and invalidation (ADR 0019):
Sync (`ConfigDiff`, incl. `LocalOnly` = unmanaged), Placement (remote scope/label/reference; local files and their role), Runtime
(`ConfigLayers`), Draft, Problems (`ProblemRow.Key`), Migration class. The row key is ordinal (as sync); Runtime joins ignoring case.
Keys that differ only in case get a per-key warning (`ConfigRow.CaseMismatch`), never a health finding (decision 7).
Sync state is relative to the bound targets. A key overridden by another layer (e.g. `appsettings.{Env}.json`) is marked
`ConfigRow.OverriddenBy = file`; it is never a sync state and never a blocker.

### D2. Project file set (decision 6)
Every supported file of the project has a role (`ProjectFileRole`): `ValuesTarget`, `SecretsTarget` (the bound ones, from the
binding), `Included`, `Excluded`. Default: bound files as bound; other existing `appsettings*.json` included, per
`TargetConventions`/scan. The per-user override is `ProjectBinding.FileSet` (`IReadOnlyList<ProjectFileChoice>`: file name +
included flag), stored in `projects.json`; `null` = default, old files read as default, the CLI ignores it (no CLI contract change).
Included files are read and shown, never synced with Azure; they are written only to resolve duplicates.
User-secrets and `local.settings.json` take part when they are the project's targets; a file that does not exist is not a copy.

### D3. Duplicates (decisions 1, 8)
- A **runtime layer** group: {values target, secrets target} ∪ {`appsettings.json`, `appsettings.local.json`/custom} of the file set;
  `appsettings.{Env}.json` forms its own group per name and is never compared with another group (overrides are normal).
  A key present in two or more files of one group is a duplicate: `LocalCopies(Key, Copies)`, `LocalCopy(Target, Value, IsSecret, Line)`.
- `DuplicateDetector.Find(files)` (pure, Core) → `LocalCopies`; keys compare ordinal; case-only differences are not duplicates (D1).
- `DuplicateResolution(Key, Source, Destination)`: `Source == Destination` = "Keep this copy" (others removed); different =
  "Move to ‹file›" (value of `Source` set in `Destination`, removed from every other copy).
- `DuplicatePlanner.Plan(copies, resolution)` (pure, Core) → `IReadOnlyList<DuplicatePatch(Target, Patch)>`, destination first,
  removals after. Invariants: a secret copy (`LocalSecrecy`, or a copy read from the secrets target) never goes into a tracked
  file (`AppSettings`) → `InvalidOperationException`; values travel as `SecretString`/`LocalValue`, never printed; the destination must
  be one of the key's group files.
- Execution (`IDuplicateService.ResolveAsync`, Ui.Application): read stamps of all files first, then patch each file with
  `ExpectedStamp` (ADR 0019 D3) in plan order; a stale stamp aborts before the first write; every intermediate state is valid
  (the key exists at least once).
- The S5 blocker `ApplyBlocker.DuplicateLocalKey` / `SyncWarningKind.DuplicateLocalKey` is extended to every same-layer duplicate
  of the file set; `--json` stays additive (new warnings only for files the user included), consumers/tests updated.

### D4. Contracts shared by the agents (this PR)
`ProjectFileRole`, `ProjectFileChoice`, `ProjectFileSet`/`ProjectFileEntry`, `ProjectBinding.FileSet`, `LocalCopy`, `LocalCopies`,
`DuplicateResolution`, `DuplicatePatch` (Core); `IDuplicateService`, `IProjectFileSetService`, `ConfigRow` additions
(`IsUnmanaged`, `OverriddenBy`, `CaseMismatch`, `Copies`, `HasProblem`) (Ui.Application). Behaviour is S7a's, rendering S7b's.

## Consequences
- No CLI behavior change except the extended duplicate blocker for files the user included.
- Open questions decided: unmanaged keys stay `LocalOnly` (ADR 0017 D3); the structured `DeleteSkipped` flag is left as is (carried over);
  "own value" for a conflict is `local set + KeepLocal` in the UI only, no new Core API.
