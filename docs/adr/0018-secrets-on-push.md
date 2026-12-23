# 0018. Secrets on push, references to existing secrets, global deletes, duplicate local keys

Status: accepted (owner, 2026-12-04; session S5, release 1.1.0; `docs/development-plan.md` §S5). Amends ADR 0007 (sync
state, secrets), ADR 0011 (UI editing and secret safety), ADR 0013 (push key selection).

## Context
- Owner remark 6: a new key that exists only in user-secrets is planned as a plain `Add` to App Configuration —
  `SyncService.ToState` merges values and secrets into `StateValue.Plain`; the secret value would land in App Configuration.
- Owner remark 7: `{ "@kv": "name" }` without `"value"` for a key unknown to the environment parses to `Secret(null, "")`,
  plans `CreateSecret` and is then silently dropped in `PlanPushAsync` (`value is null → continue`).
- Owner remark 8: a global key cannot be deleted: `ThreeWayDiff.ToChange` returns no change for a `LocalDeleted` item
  whose base scope is `Global`, without a warning (also in edit JSON).
- Review D4: a key present in both the values and the secrets target crashes `DiffAsync` / `StatusAsync` /
  `PlanPushAsync` / `PullAsync` (`ToDictionary` duplicate key).
- Review D1–D3 (UI local edits): `LocalValuesService` always calls `WriteAsync` (throws for an `AppSettings` target);
  Mark as global on `local.settings.json` is a silent no-op; two secrecy rules disagree for a shared values/secrets target.

## Decision

### D1. A new key in a separate secrets target is a new Key Vault secret (remark 6)
- Applies only to `PushSource.LocalFiles` when `binding.SecretsTarget != binding.ValuesTarget`.
- A key read from the secrets target whose base **and** remote items are both absent is turned into
  `StateValue.Secret(null, fingerprint)` before `ThreeWayDiff.Compute`; it therefore plans `ChangeKind.CreateSecret`
  named `KeyMapper.ToKeyVaultSecretName(KeyMapper.ToStoreKey(scope, service, key))`, with the value taken from the
  local file. Vault: `binding.VaultByEnvironment[env]`, else the most frequent vault of service references, else of
  global ones, else `SyncPlan.RequiresVaultChoice = true` (`After == null`, as edited JSON already does).
- A key read from the secrets target that is **plain** in base or remote stays plain (no silent type change). When the
  plan has a plain `Add`/`Update` for it, the plan gets `SyncWarning(SecretKeyStoredPlain, key, …)` suggesting
  `azcfg edit` with `{ "@kv": "<name>", "value": … }`. No value in the message.
- A shared target (`local.settings.json`) is unchanged: values stay plain.
- `PlanSelection` keeps a keyless `CreateSecret` (`After == null`) regardless of keys, as today; such a change can now
  also come from local files when no vault is known (the plan is blocked by `VaultChoiceRequired` anyway).

### D2. `{ "@kv": "<name>" }` without `"value"` references an existing secret (remark 7)
- `JsonProjection.FromEditJson` adds every `@kv` object without `"value"` to the new
  `ParsedEditJson.References : IReadOnlyList<SecretReference>` (init, default `[]`), where
  `public sealed record SecretReference(string Key, ConfigScope Scope, string Name)`; `Name` is a secret name or an
  absolute `https` secret URI (`https://<vault>/secrets/<name>[/<version>]`). The state item is unchanged
  (the known secret by name, else `Secret(null, "")`).
- In `PlanPushAsync`, a `CreateSecret` change without a value is a **reference**, never skipped:
  - URI: the local secret's `SecretUri` when known (a name known from another key); else `Name` when it is an absolute
    URI; else `<vault>/secrets/<Name>` with the vault chosen as in D1.
  - When the URI was not known, existence is checked with the existing `ISecretStore.ExistsAsync(uri)` (properties only,
    never the value). **No new port method** (the plan's `TryGetUriAsync` is not needed).
  - Planned as `ChangeKind.Add` (no `Before`) or `ChangeKind.Update` with `After.Value = ConfigValue.KeyVaultRef(uri)`,
    label as other changes; no `CreateSecret`, no secret write.
  - No vault, or the secret does not exist → `PlanPushAsync` throws `ArgumentException` naming the key and the secret
    name (never a value), like other edit-JSON errors (`azcfg edit` re-opens, the UI shows the draft error).
- App Service / Function App remotes write the reference as `@Microsoft.KeyVault(SecretUri=…)` (existing provider).

### D3. Explicit deletes of global keys (remark 8)
- `ThreeWayDiff.Plan` plans `ChangeKind.Delete` for a `LocalDeleted` item whose base scope is `Global` when the remote
  has that key at global scope and it is writable (label rules unchanged: another label → `DeleteSkipped`).
  A global key with neither base nor remote global entry still yields nothing.
- `SyncService.PlanPushAsync` keeps a global delete only when it is explicit:
  - `PushSource.EditedJson` (removed from `@global` in edit JSON, or a UI draft): kept;
  - `PushSource.LocalFiles` with `Delete == true` **and** a pattern of the new
    `LocalFiles.DeleteGlobal : IReadOnlyList<string>?` (positional, default `null`; `KeySelector` syntax) that starts with
    `global:` (ignoring case) matching the key at global scope: kept. The CLI passes the `--key` patterns.
  - otherwise: not planned, `SyncWarning(DeleteSkipped, key, "'K' is a global key; … --delete --key global:K …")`.
- A kept global delete counts as a global change: `SyncPlan.TouchesGlobal` is true (global confirmation;
  `GlobalNotSupportedByRemote` unchanged). `PlanSelection.Select` now counts a selected `Delete` whose `Before` is global.
- Deleting a key that is a Key Vault reference never deletes the secret (unchanged).

### D4. A key in both the values and the secrets target (review D4, owner decision 10)
- Never crashes. The local state has one item for it: the **secrets** copy (so it is never treated as plain).
- Warning `SyncWarningKind.DuplicateLocalKey` (`Key` = the key, message names both file names, never values) in
  `SyncSummary.Warnings` (status) and `SyncPlan.Warnings` (plan). `ConfigDiff` gets no new field: the diff only carries the
  single item. Pull's local-change check uses the same single item.
- `ApplyGuard.Check` returns the new `ApplyBlocker.DuplicateLocalKey` when a change of the plan touches a key with a
  `DuplicateLocalKey` warning (`(After ?? Before).Key`); `ApplyAsync` refuses with
  "'K' is in both local targets; keep one copy before pushing it." Order: after `GlobalNotConfirmed`.
  A plan restricted (`--key`, UI selection) to other keys is not blocked.
- `--json` contract: additive enum values in existing arrays only (`warnings[].kind = "duplicateLocalKey"`,
  `"secretKeyStoredPlain"`); no new fields, exit codes unchanged (a refused apply exits as other blockers do).

### D5. One local secrecy rule (review D3)
- `AzCfg.Core.Security.LocalSecrecy.IsMasked(string key, LocalTargetBinding? source, ProjectBinding binding)`:
  `true` when `source` is the separate secrets target (`source == SecretsTarget && SecretsTarget != ValuesTarget`), or
  `source` is a shared values/secrets target (`source == SecretsTarget == ValuesTarget`) and `SecretLikeKey.IsSecretLike(key)`.
  Display masking only — sync typing (D1) does not use it.
- `ConfigLayersService` and the UI `SecretPolicy` delegate their local-source rule to it.

### D6. UI local edits (review D1, D2)
- `LocalValuesService` writes through `IPatchableLocalTarget.PatchAsync` (after `CheckPatchAsync`) when the target
  implements it, `WriteAsync` otherwise.
- Browse never offers Mark as global / service for a `LocalSettings` source (owner decision 9: no markers there).

### Shared types (step 0)
- `SyncWarningKind.DuplicateLocalKey`, `SyncWarningKind.SecretKeyStoredPlain` (appended);
  `ApplyBlocker.DuplicateLocalKey` (appended); `SecretReference`; `ParsedEditJson.References`;
  `PushSource.LocalFiles.DeleteGlobal`; `LocalSecrecy`. `ChangeKind` and `Change` unchanged.

## Open questions (default decisions)
- Port `TryGetUriAsync(vault, name)` from the plan — not added: `ExistsAsync(<vault>/secrets/<name>)` answers the same
  question without reading the value.
- Should a duplicate key block the whole push? — No, only changes of that key (owner decision 1: "blocks push of that key").
- Error type for a missing referenced secret — `ArgumentException`, because every client already handles it as an
  edit-JSON error.
- `SecretKeyStoredPlain` for every plan or only with a change — only with a plain change of that key (no noise).

## Consequences
- A secret added to user-secrets reaches App Configuration only as a Key Vault reference.
- Edit JSON can reference existing secrets; a typo fails the plan instead of being dropped.
- Global keys can be deleted, always with the global confirmation.
- Duplicated keys are visible and block only their own push; resolution UI comes in S7.

## Amendment 1 (2026-12-22, 1.4.2): shared targets, existing secrets, metadata (owner decision 27)
Replaces the last-but-one bullet of D1 ("a shared target is unchanged").

### A1. A new secret-like key of a shared target is a new Key Vault secret
- Applies to `PushSource.LocalFiles` when `SecretsTarget == ValuesTarget` (`local.settings.json`, the non-interactive binding).
  A key with `SecretLikeKey.IsSecretLike` whose base **and** remote items are absent is planned exactly as D1 (`CreateSecret`).
  A key already plain in base or remote keeps its type and gets `SecretKeyStoredPlain`, as D1.
- Keeping it plain is explicit: `PushSource.LocalFiles.KeepPlain` (`KeySelector` patterns); CLI `--plain <KEY>` (repeatable) on
  `push` and `plan`; the UI review offers "Keep as plain value" on such a row. It applies only to shared targets.
- Plain values under secret-like keys are shown as `"***"` in plan text and in every plan / diff `--json`. The plan in memory
  keeps the value (apply needs it); the edit JSON of `azcfg edit` is a document to edit and is not masked.

### A2. An existing secret is never overwritten silently
- For each `CreateSecret` change with a value and a known vault, `PlanPushAsync` checks `ISecretStore.ExistsAsync(<vault>/secrets/<name>)`
  (properties only) unless the key's current remote value already references that very secret (vault and name, any version): that is
  a normal value update. It exists → `SyncWarning(SecretExists, key, …)` naming vault and secret. The check fails (no permission,
  network) → the same warning saying it could not be checked; planning goes on.
- `ApplyGuard.Check` returns `ApplyBlocker.ExistingSecretNotConfirmed` (last) when a change of the plan has that warning and
  `ApplyOptions.ConfirmExistingSecrets` is false. A plan restricted to other keys is not blocked.
- CLI: `push`, `edit`, `promote` get `--overwrite-secrets`; without it an interactive run asks separately (default no), and `--yes` or
  `--json` refuses with exit 1. The UI asks with its own checkbox in the apply dialog. (Kept by amendment 2.)

### A3. Metadata survives an update
- `ConfigEntry.ContentType` / `Tags` are read by the store. On `ChangeKind.Update` the store writes the tags of `Change.Before`; the content
  type of `Before` only when both sides are plain values. A Key Vault reference always has the reference content type.

### Consequences
- `push` of a Functions project may now plan Key Vault secrets where 1.4.1 planned plain values. `--json`: additive enum values
  (`secretExists`) and optional entry fields (`contentType`, `tags`), omitted when absent.
- Known limit: `ExistsAsync` reports a disabled secret as missing, so it is not warned about.

## Amendment 2 (2026-12-22, 1.5.0): secret actions and transfer (owner decisions 11-13, 21; session S13)

### B1. Every secret change names its action
- `Change.SecretAction` (`NewSecret`, `NewVersion`, `LinkExisting`), `Change.Vault` (host) and `Change.SecretName`, set for every planned
  `CreateSecret` with a vault and for every `Add` / `Update` that writes a Key Vault reference. While no vault is known the action and vault
  are `null` and `PendingKey` / `PendingScope` hold the key, so `PlanSelection` selects such a change by key.
- `NewSecret`: `GetPresenceAsync` says `Missing`. `NewVersion`: the name exists, enabled or disabled, or it could not be checked, or the key
  already references that very secret. `LinkExisting`: only a reference is written.
- `--json`: additive fields `secretAction`, `vault`, `renamedFrom`, `pendingKey`, `pendingScope`, omitted when `null`; `secretName` is now
  filled for references too. Plan text shows the action and `vault/secret`.
- A change is matched to its diff item by key and scope, never by secret name: several keys may reference one secret.

### B2. The guard of amendment 1 stays
- `SecretExists`, `ExistingSecretNotConfirmed` and `--overwrite-secrets` are unchanged and confirm a `NewVersion` of a secret the key does
  not reference yet. Updating the key's own secret needs no confirmation, as before.
- A `NewVersion` of a secret that other keys of the environment (service or `global`) reference adds the non-blocking warning
  `SecretShared`, naming those keys.

### B3. A new secret equal to a known one is a link
- Only `PushSource.LocalFiles`, only a key that base and remote do not know (D1, A1). When its fingerprint equals that of a secret referenced
  by this service or `global` in the target environment, the plan has an `Add` with the same secret URI and `LinkExisting`. The vault is
  never scanned for values. Several matches: a locally deleted key first, then service before global, then key order.
- The matched key is deleted locally in the same diff: `Change.RenamedFrom` is that key. The delete itself stays explicit (`--delete`).
- `PushSource.LocalFiles.SecretChoices` overrides the default per key: `LinkTo = null` writes the local value, a name or URI links to that
  secret (resolved and checked as in D2). The UI review uses it; the CLI has no flag (decision 13), `azcfg edit` does the same.
- Edited JSON is explicit already: `"value"` writes, no `"value"` links. It is never turned into a link by itself.

### B4. A disabled secret is not a missing one
- Port: `ISecretStore.GetPresenceAsync` → `SecretPresence { Missing, Enabled, Disabled }`; properties only.
- Writing to the name of a disabled secret is a `NewVersion` with `SecretExists` (the message says it is disabled), so it needs the
  confirmation. A reference to a disabled secret stays an error (the message says it is disabled). `ExistsAsync` and the health checks
  are unchanged.

### B5. Transfer between environments
- `ExportPromoteJsonAsync(binding, from, to, PromoteOptions, ct)`: `IncludeChanged` adds keys whose value differs; secrets are compared **by
  reference** (secret name, or plain against secret), never by value, because the vaults differ by design. `IncludeGlobal` adds the source's
  `global` keys (missing, and with `IncludeChanged` changed) under `@global`, except one that the
  source service overrides (edit JSON holds one entry per key: the service value is transferred). Secrets keep the `{"@kv": name, "value": null}` placeholder:
  type a value to create it, or remove `"value"` to link to the secret of that name in the target vault.
- `PushSource.Promote.BaseJson` = the target's export taken before the edit. With it the plan's base is that JSON restricted to the keys
  present in `Json`: a changed key is an `Update`, a key changed in Azure meanwhile is a conflict, a key removed in the editor is left alone and
  never deleted. Without it nothing changes.
- CLI: `promote --changed` and `promote --with-global` (the global confirmation is needed as usual). `--global` keeps its meaning and cannot be
  combined with `--with-global`; neither new flag works with `FROM = ENV@REMOTE` or `--delete`. With `--in` the base is exported at that moment.

### Consequences
- Renaming a secret key no longer creates a duplicate secret. Two unrelated secrets with the same value are linked by default; the plan shows it.
- `--json` consumers see only new optional fields and one new warning kind (`secretShared`).

## Amendment 3 (2026-12-23, 1.7.0): plan file
- B5: `promote --changed --in` still reads its base when it runs, so a change made after the export is not seen. The CLI warns and points to
  `promote --plan` + `push --in`, which are bound to the state the plan was made from (ADR 0024).
- New warning `plainValueReplaced` for every change of a plain value into a Key Vault reference (ADR 0024 D9). Not blocking.
