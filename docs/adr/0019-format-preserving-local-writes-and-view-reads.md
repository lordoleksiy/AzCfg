# 0019. Format-preserving local writes and one read per view

Status: accepted (owner decisions 2026-12-04; session S6, release 1.2.0; `docs/development-plan.md` §S6). Amends ADR 0009
(`//@global` markers), ADR 0017 D4 (in-place patch), ADR 0011 (UI editing).

## Context
Only `AppSettings` is patched in place and written atomically. `appsettings.local.json`, user-secrets and
`local.settings.json` are fully rewritten: comments and key order are lost, `Values` are re-sorted, a crash can leave a
half-written file. `JsonPatcher` addresses only nested keys from the root, so a flat `"A:B"` property (as
`dotnet user-secrets set` writes it) and the `Values` section are not found. Opening a view reads App Configuration three
times and each Key Vault reference twice (`ReadRemoteConfigAsync` + `DiffAsync` + `StatusAsync`).

## Decision

### D1. Every JSON local target is patchable
- `AppSettingsLocal`, `UserSecrets` and `LocalSettings` implement `IPatchableLocalTarget`. Core and the UI change an existing
  file only by `PatchAsync` after `CheckPatchAsync`; `WriteAsync` only creates a missing file (it throws for an existing one).
- A file that cannot be round-tripped blocks the write before anything is written (ADR 0017 D4 rule, now for every target).
- Writes go through a temp file in the same folder moved over the target.
- The patch touches only the keys it names; comments, order, trailing commas, BOM, line endings and every other key stay
  byte-identical.

### D2. Addressing
- A patch addresses a **section** (the root; `Values` for `local.settings.json`, whose other sections stay byte-identical) and
  finds each key in the form the file already uses: nested (`{"A":{"B":1}}`), flat (`"A:B"`), or mixed. A new key follows
  the file's form (flat when the section already uses flat keys — user-secrets, `Values` — else nested). An update keeps
  the key where it is.
- `local.settings.json` never gets `//@global` markers (owner decision 9): values are written plainly into `Values`.
  `appsettings.local.json` and user-secrets keep ADR 0009 markers.

### D3. Hash guard
- `LocalFileStamp(string FileName, string? Hash)`: file name only, SHA-256 hex of the bytes, `null` when missing.
- `IPatchableLocalTarget.StampAsync(target, ct)` returns the current stamp. `LocalPatch.ExpectedStamp` (init, default
  `null` = no check): when set and the file differs, `PatchAsync` throws `InvalidOperationException` naming the file and
  writes nothing. No watcher. Core pulls pass no stamp (they read and write in one operation); the UI passes the stamp it read.

### D4. One remote read per view
- `ISyncService.InspectAsync(binding, env, ct) → SyncInspection(RemoteConfig Remote, ConfigDiff Diff, SyncSummary Summary)`:
  one App Configuration read and one Key Vault pass; results equal those of the three separate calls. The default interface
  implementation composes them (test doubles); `SyncService` shares one read. `DiffAsync`, `StatusAsync` and the CLI are unchanged.
- UI: one cache per sub-model (view, comparison, layers), not merged. `ProjectSession.Invalidate(InvalidationCause)`:
  `LocalWrite` (local, diff, layers — the remote configuration is reused), `RemoteWrite` (all but layers), `Binding` and
  `Refresh` (all). A late result never restores stale data (the `LayersVersion` pattern for every cache). Drafts survive
  every cause. The header summary comes with the loaded view.

## Consequences
- CLI results are unchanged; only formatting is now preserved (CHANGELOG). No `--json` change.
- Open questions decided: a missing user-secrets file is created like `dotnet user-secrets init` would (the `UserSecretsId`
  is added to the csproj by the existing target); a stamp mismatch is a refusal, not a merge; the carried-over
  `DeleteSkipped` text match stays (not touched).

## Amendment 1 (2026-12-12, 1.4.1): Key Vault fingerprint cache (owner decision 16)
- View reads (`InspectAsync`, `DiffAsync`, `StatusAsync`, `PlanPushAsync`, conflict resolution) no longer call
  `ISecretStore.GetAsync` sequentially for every reference: `Core/Security/SecretFingerprints` (singleton,
  `ISecretFingerprintCache`) returns the fingerprint of every distinct secret URI. Fingerprinting stays in Core.
- A versioned URI (`/secrets/<name>/<version>`) is immutable: read once per process. Versionless URIs: one
  `ISecretStore.ListNamesAsync` per vault per call (`SecretNameInfo.UpdatedOn`, additive); a secret is read again only when its
  `UpdatedOn` changed or is unknown. A vault that cannot be listed falls back to reading each secret, uncached. Reads run in
  parallel, at most 4. A failed read is thrown and caches nothing.
- Only fingerprints are cached: values never enter the cache, logs or state. Pull still reads values (it writes them).
- The UI's `InvalidationCause.Refresh` clears the cache (`ProjectSessions` passes `ISecretFingerprintCache.Clear` to each session).
