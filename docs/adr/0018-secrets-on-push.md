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
