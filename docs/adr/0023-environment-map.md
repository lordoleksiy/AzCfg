# 0023. Environment map

Status: accepted (2026-12-22, 1.6.0, read-only). Builds on ADR 0004, 0008, 0013, 0016, 0017 D6, 0019 and the owner decisions
17–27 of `docs/owner-decisions.md`. Editing on the map is a later amendment (S15).

## Context
- Reading configuration across services and environments still needs the Azure portal: Compare › Matrix shows one bound service.
- A service is only a key prefix, so showing it needs neither a clone nor a binding.
- The person or agent looking at `prod` often may not read secrets there.

## Decision

### D1. Model (`Core/Map`)
- `EnvironmentMap(Columns, Services)` with `Secrets` (`null` unless requested). `Columns[0]` is `local`, then the profile's environments in order.
- `MapColumn(Name, IsLocal, IsProtected, Access, Reason)`: a store that cannot be read has `Access != Ok` and a value-free reason;
  its cells are `Unavailable`, and the other columns still work.
- `MapService(Name, IsGlobal, Project, Rows)`: one per key prefix, plus `global` first. `Project` (`RepoPath`, `ProjectPath`) is the
  bound local project, `null` when there is none. Keys without a prefix are skipped, as everywhere else.
- `MapRow(Key, Cells, HasMissing, HasDifference, Ignored)`; `Cells[i]` belongs to `Columns[i]`.
- `MapCell(Relation)` with `Plain`, `IsSecret`, `SecretName`, `Vault`, `Scope`, `Label`, `Source` (local file name).

### D2. Rows and effective values
- A service has a row for every key it owns (service scope) in at least one environment. Where it does not own the key but `global`
  does, the cell shows the inherited global value (`Scope = Global`), so that environment is not "missing".
- Global keys that a service does not override appear only in the `global` group, not again in every service.
- Labels are resolved per service by `LabelSelector`, as for one service.
- **The local column never creates rows.** Local files hold many framework keys (`Logging`, …); local-only keys stay in the project tab.
- `Ignored` = matches the bound project's ignore patterns. Such a row stays on the map but has no `HasMissing` / `HasDifference`.

### D3. Relation
- The reference of a row is its first readable environment (profile order) that has the key.
- `Same`, `Different`, `Missing`, `Unavailable`, `NotCompared`. Plain values compare ordinally; two references by secret name (vaults may
  differ), shown as "same reference", never "same value"; plain against reference is `Different`.
- `HasMissing` and `HasDifference` count environments only: a local value normally differs.

### D4. Local column
- The effective value from `ConfigLayersService` (runtime `Development`) of the bound project; keys match case-insensitively.
- A cell is `null` (nothing to say) for `global` and for services without a readable local project.
- A local value is secret when the layers say so **or when any environment holds a reference for that key**; it is then never shown and is
  `NotCompared`.
- Several projects bound to one service: the first (path order) that has at least one existing layer; without one, the first is still the
  `Project` but its local cells are `null`. A project whose files cannot be read has `Unavailable` local cells.

### D5. No secret values
Building the map never calls `ISecretStore.GetAsync`; no read-secret permission is needed. A test proves it.

### D6. Unreferenced secrets
- `EnvironmentMapOptions.Secrets` fills `EnvironmentMap.Secrets` = `MapSecrets(Vaults, Unread)`. Vaults are those of every reference read and
  of the bindings' `VaultByEnvironment`; the names of each vault are listed once.
- Referenced = any App Configuration setting read (every label copy, also overridden ones) or any setting of a bound App Service,
  **including platform settings** such as `AzureWebJobsStorage`. Names compare case-insensitively.
- `Unread` names the sources that could not be read. When it is not empty the lists may contain secrets that are in use, and clients say so.
- Wording: "not referenced by App Configuration or bound apps", never "unused".

### D7. Ports (additive)
- `IConfigStore.ReadAllAsync(env, ct) → IAsyncEnumerable<StoreEntry>`: one pass over the store for all services.
- `IUserStateStore.ListBindingsAsync(ct)`; clients go through `BindingLookup.ListAsync`.
- `IRemoteConfigProvider.ReadSecretReferencesAsync(location, ct)`: secret URIs of every setting, platform settings included.

### D8. CLI
`azcfg diff --services [NAMES]` (no new command, ADR 0013). Bare = every service and `global`; `NAMES` = comma-separated. It needs a profile but no
bound project, and takes no sides, `--missing` or `--remote`.
- By default only rows with a missing key or a difference are listed; `--same` lists all. `--json` prints the `EnvironmentMap` with the same filter.
- `Secrets` is filled only without `NAMES`. Secret-like plain values print as `***` (ADR 0018 amendment 1).
- A name without keys in the readable environments is an error naming it. Exit code 0, or 1 when no environment could be read.

### D9. UI
- `TabKind.Map` is the home tab: it opens first when environments are set up; Welcome opens first otherwise and stays reachable.
- Services are expandable groups; one, several or all are chosen. Filters: differences, missing, secrets, text. Cell inspector.
  Plain values of secret-like keys are masked, as in the CLI (D8).
  *Unreferenced secrets* is a second view, loaded on demand.
- A service with a project opens its project tab. The map writes nothing: fixes are made in the project tab.
- Compare › Matrix is removed with its service, records, tests and docs. Its fix actions remain in the pairwise view.

### D10. Launch shortcut
- `azcfg ui --install-shortcut` / `--remove-shortcut`: a per-user shortcut that runs `azcfg ui` (one running host is reused, ADR 0016).
  Windows: Start menu and desktop `.lnk`; Linux: `~/.local/share/applications/azcfg.desktop`; macOS: `~/Applications/AzCfg.app`.
- It never needs administrator rights and never adds autostart. Installing again overwrites; removing a missing one is not an error.

## Consequences
- A large store is read whole for one view; it is one paged query per label, not one per service.
- In label mode, labels outside the profile are not read, so a secret referenced only there is listed as unreferenced.
- `local` on the map is what the files say in `Development`, not what a running application resolves.

## Amendment 1 (2026-12-23, 1.7.0): the same secret in several environments
- D3: `MapCell.SameSecret` marks environment cells of a row that reference the same secret in the same vault (ADR 0024 D8). `Relation` is unchanged.
- D5 stays: the map never reads a secret. Comparing secret values is an explicit action of `diff A B --secret-values` and Compare.
