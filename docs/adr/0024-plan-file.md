# 0024. Plan file

Status: accepted (2026-12-23, 1.7.0). Builds on ADR 0003, 0007, 0011, 0013, 0018, 0022, 0023 and the owner decisions 28–35 of
`docs/owner-decisions.md`. An agent prepares a change, a person completes and approves it, azcfg checks it again and applies it.

## Context
- ETags protect only the moment between planning and writing inside one command. A plan made at 12:00 and applied at 12:15 silently
  overwrote what somebody changed at 12:10.
- Applying writes Key Vault first, so a stale ETag was found when the new secret version already existed.
- A new version of a secret does not change the ETag of a setting that references it without a version.
- One unknown value failed the whole plan; `promote` and `edit` had no dry run.

## Decision

### D1. The file (`Core/Plans`)
A versioned contract with its own records (`PlanFile`, `PlanFileRow`, …), never a serialized `SyncPlan`. One file = one service, one target.

```json
{
  "version": 1,
  "createdAt": "2026-12-23T12:00:00Z",
  "service": "orders",
  "source": { "environment": "dev", "store": "https://appcs-shop-dev.azconfig.io" },
  "target": { "environment": "stage", "store": "https://appcs-shop-stage.azconfig.io" },
  "changes": [
    { "key": "Features:Experiments:Enabled", "scope": "service", "operation": "set", "value": "true",
      "expected": { "exists": false }, "sourceEtag": "…", "status": "ready" },
    { "key": "Auth:Jwt:SigningKey", "scope": "service", "operation": "set", "sensitive": true, "value": null,
      "secretName": "orders--Auth--Jwt--SigningKey", "vault": "kv-shop-stage.vault.azure.net",
      "expected": { "exists": true, "etag": "…",
        "secret": { "name": "orders--Auth--Jwt--SigningKey", "exists": true, "updatedOn": "2026-11-02T08:14:00Z" } },
      "status": "requiresInput" }
  ]
}
```

- `source` and `target` may have a `label`: the configured label of the environment (`WriteLabel`). `source` is absent for a plan of `edit`.
- `operation`: `set`, `delete`, `reference` (link to an existing secret, no Key Vault write). A transfer never contains a `delete`.
- A row is identified by scope and key; a second row for the same pair is an error.
- `secretName` is a name, never a URI. `vault` is a host name.
- `expected.secret` is the state of the secret that the row names (for a `delete`: the one the setting references). `exists` is absent when
  the vault could not be listed: unknown.
- `sourceEtag` is the ETag of the source setting.
- `status` and `reason` are written for the reader of the file and **ignored on input**.

### D2. The file is input, not authority
- Strict reading (`PlanFileSerializer`): an unknown `version`, unknown or duplicate property, missing property or duplicate row is a
  `PlanFileException`. Messages name the JSON path or the key, never a value.
- Status, secret action and warnings are computed every time the file is read. Confirmations (`prod`, `global`, existing secrets) are never in it.
- **`sensitive` can only be raised.** A row is sensitive when the file says so, when the key is secret-like (`SecretLikeKey`), when it is a
  `reference`, or when the target holds a Key Vault reference. So a plan file cannot turn a reference into a plain value.
- **No secret value in the file.** A sensitive row with a non-null `value` is refused: by the reader when the file alone shows it, by the
  check (`secretValueInFile`) when only the target does. The writer refuses it too.
- The environment must exist in the person's profile with the same store and label, and the service must be that of the bound project.
- **A typed secret goes only to a vault azcfg resolves itself**: the vault of the key's own reference, else the bound vault, else the most
  used one (as `push`). Another `vault` in a `set` row is blocked (`vaultMismatch`). A `reference` may also name any vault that the
  target environment already references. A vault that is refused is never contacted.
- App Service / Function App remotes (`env@remote`) are not supported in version 1.

### D3. Status
Computed in this order; the first that applies wins.

| Status / reason | When |
| --- | --- |
| `blocked` / `secretValueInFile` | D2 |
| `noChange` | the target already holds the wanted plain value or a reference to that secret (vault and name), or the key to delete is gone |
| `blocked` / `secretUpdated` | a sensitive `set`: the setting references the named secret, and that secret changed since the plan |
| `blocked` / `stale` | existence, ETag or secret state differs from `expected` |
| `blocked` / `otherLabel` | label mode: the key to delete exists only under another label |
| `blocked` / `vaultUnknown`, `vaultMismatch` | no vault is known; D2 |
| `blocked` / `secretNotFound`, `secretDisabled`, `secretNotChecked` | a `reference` whose secret is missing, disabled, or in a vault that cannot be listed |
| `blocked` / `duplicateSecret` | a second `set` row writes the same secret; use a `reference` for it |
| `requiresInput` | a `set` without a value |
| `ready` | otherwise |

- **After an apply** plain values and references are `noChange`. A new secret value cannot be compared without reading it, so its row is
  `secretUpdated`: "applied already, or written by someone else". The agent asks the person; azcfg does not guess. Applying the same file
  twice therefore never writes a second version.
- **Input** (`PlanInput`) lives in memory only and is never written to the file: a typed value, or the name of a secret to link instead. A
  typed value of a key that is sensitive only by its name may be kept as a plain setting (`KeepPlain`, the CLI's `--plain`), because
  names such as `Auth:TokenLifetime` look like secrets. Input never changes what `expected` is compared with.
- `expected.secret` is compared only when both sides are known and name the same secret. Whatever it says, writing an existing secret that the
  key does not reference has the `secretExists` warning and needs its confirmation (ADR 0018 amendment 1).

### D4. Applying
- `IPlanFileService.ApplyAsync` reads the target again and checks every selected row before **any** write. One row that is not `ready` or
  `noChange` refuses the whole apply (`PlanApplyResult.Result == null`). No flag ignores it; nothing is merged or retried.
- Then `ApplyGuard`, then secrets, then App Configuration with `If-Match` on the ETag of the file, `If-None-Match` for a new key.
- The check and the apply never read a secret value: they need no permission for it.
- The snapshot is not touched. The local files did not change, so the next `status` rightly shows a remote change to pull.
- *Plan again* replaces a row's `expected` with the state that the person just saw (`PlanCheckRow.Now`), not with a new unseen read.

Known limits. The write is not a transaction: a key changed *between* the check and the write fails alone (412) and is reported, the
other rows stay applied, and a secret written just before may keep its new version. Key Vault has no conditional write, so the same small
window stays for secrets, and `updatedOn` has a resolution of one second. A setting pinned to an old version of the named secret counts as
a reference to it.

### D5. Making a plan
- Transfer (`CreateTransferAsync`): the keys `promote` takes (ADR 0018 B5, same rule), sorted by scope and key. The source's secret is a
  sensitive `set` without a value under the source's secret name; the agent or the person may turn it into a `reference`. A changed
  source (`sourceEtag`) is a warning (`sourceChanged`), not a blocker: the person reviews the value in the row.
- Edit (`CreateEditAsync`): `set`, `delete`, `reference`. A value given for a sensitive key is dropped and the row needs input.
- An unknown value is `value: null`, also for a key that is not a secret (owner decision 32).

### D6. CLI (flags only, ADR 0013)
| Step | Command |
| --- | --- |
| Make | `promote FROM TO [--changed] [--with-global] [--key …] --plan [FILE]`, `edit --set/--unset/--secret … --plan [FILE]` |
| Check | `plan --in FILE [--key …] [--json]`: `PlanCheck`; writes nothing; exit 1 unless every row is `ready` or `noChange` |
| Review and apply | `ui --review FILE` |
| Apply | `push --in FILE [--key …] [--plain KEY]` |

- Without `FILE` the plan goes to stdout. An existing `FILE` is overwritten only with `--yes` or after a prompt. With `--json` the plan is
  also printed.
- With `--plan`, `edit --set KEY` (no `=`) means "value needed".
- `push --in` asks for missing values (hidden prompt for a sensitive one). `--json` and `--yes` never ask: a missing value refuses the
  push, so automation uses `reference` rows. All other confirmations are those of `push`.
- `promote --in` keeps working; with `--changed` or `--with-global` it warns that its base is read at that moment and points to `--plan`.

### D7. UI
- `ui --review FILE` (also in a running host, through the launch request) opens the *Review plan* tab: rows that need input first, then
  blocked, ready, no change. Rows that are not ready cannot be selected and say why. The final step is the existing Apply review.
- Compare gets *Prepare transfer*: a plan of missing and changed keys in memory, in the same tab. **Changed keys are not preselected**,
  missing keys are.
- A stale row shows the current value and *Plan again*.

### D8. Comparing secrets between environments
- `CompareOptions.SecretValues` (CLI `diff A B --secret-values`, UI *Compare secret values*): per key that is a secret on both sides
  `same`, `different` or `unreadable`, by fingerprint. Only on explicit request; it reads the secrets and appears in the Key Vault logs.
  The result never holds a value, a length or a fingerprint. `Kind` keeps its meaning (by name).
- `SameSecret` marks two sides that reference the same secret in the same vault. It needs no secret read and is always filled, also on
  the map (`MapCell.SameSecret`). It is a hint, not a problem: some secrets are shared on purpose.

### D9. Replacing a plain value with a reference
Every plan that does it, also `push`, has the warning `plainValueReplaced`: the plain value is no longer in the current configuration.

## Consequences
- The agent never needs a secret value and never confirms; a person without Azure portal access can complete the change.
- A plain value can still be private. The docs say: do not commit plan files. Secrets are recognised by key name and by the reference, not
  by the text of a value.
- A change of meaning raises `version`. A JSON regression test guards the format.
- An MCP server later is a thin layer over the same file (ADR 0022).
