# S13 (1.5.0) — sprint cards

Approved by the owner on 2026-12-22. Scope and *Done when*: `docs/development-plan.md`, section S13. Deleted with that section at hand-off.

Order: S13-0 → (S13-1 → S13-2 → S13-3, agent S13a) in parallel with (S13-4 → S13-5, agent S13b) → S13-6.
All cards land in one integration branch; the owner gets **one release PR** into `master`.

## S13-0. Contract: ADR 0018 amendment 2 "Secret actions and transfer"
**Area:** `docs/adr/0018`, shared Core types. **Depends on:** nothing.
- `SecretAction { NewSecret, NewVersion, LinkExisting }` with vault and secret name on a plan change; additive `--json` fields
  `secretAction`, `vault`, `secretName`.
- Corrects amendment 1, A2 ("S13 replaces this with `SecretAction`"): the `secretExists` warning, `ExistingSecretNotConfirmed` and
  `--overwrite-secrets` stay and confirm `NewVersion`.
- Port: a secret's state is missing / enabled / disabled, never a value.
- Defines "known secret" for fingerprint matching: secrets referenced by this service or `global` in the target environment. The
  vault is never scanned for values.
- Names the `promote` flag that takes the source's `global` keys (proposal: `--with-global`).

**Done:** ADR amended, types compile, existing tests pass.

## S13-1. Secret actions in the push plan
**Area:** Core (`SyncService.PlanPushAsync`, `Change`), CLI `PlanView`. **Depends on:** S13-0.
- Every secret change is classified: the name does not exist → new; exists → new version with the warning; same fingerprint as a known
  secret → link only, no Key Vault write.
- A local delete plus a new key with the same fingerprint is reported as a rename pair; the delete stays explicit (decision 11).
- Plan text shows the action and `vault/secret`.

**Done:** Core tests per action, JSON regression test, canary test (no value in plan, log or `--json`).

## S13-2. Disabled secrets are not "missing"
**Area:** Core, Infrastructure (`KeyVaultSecretStore`, `InMemorySecretStore`). **Depends on:** S13-0.
- A push to the name of a disabled secret plans as *New version* and needs the confirmation.
- A reference to a disabled secret stays invalid; the health check result is unchanged.

**Done:** store, Core and scenario tests; the 1.4.2 `--overwrite-secrets` scenarios pass unchanged.

## S13-3. Transfer between environments: Core and `promote`
**Area:** Core (`ExportPromoteJsonAsync`), `PromoteCommand`, skill. **Depends on:** S13-1.
- Transfer of selected missing, changed and `global` keys: the target's edit JSON over its own export (`BaseJson`), through the existing
  plan and apply.
- `promote --changed` adds changed keys; the new flag takes the source's `global` keys; `--global` keeps its meaning.
- A secret value is never copied between vaults: link to a secret of the target vault, or a value the person types.

**Done:** dev → stage scenario with every secret action; README and skill recipe.

## S13-4. Compare and Matrix: link to an existing secret (#110)
**Area:** UI (`CompareMatrix`, `CompareInspector`, `CompareCopier`), `DraftService`. **Depends on:** S13-0.
- For a missing or different secret: *Link existing* (names from the target vault through `ISecretNameCatalog`) next to *Set secret value*.
- Disabled secrets cannot be picked; a vault that cannot be listed still allows typing a name.

**Done:** bUnit and application tests; checked in `azcfg ui --demo`; #110 closed by the release PR.

## S13-5. Larger Apply review with removable changes (#94)
**Area:** UI (`ApplyDialog`, Sync workflow). **Depends on:** S13-0; shows real actions after S13-1.
- A larger dialog (the list is limited to 240 px today); each secret row shows its action and `vault/secret`, with a switch between "create new"
  and "link to existing".
- A single change can be removed from this apply; it stays pending in Sync. Totals and the global / existing-secret confirmations follow
  the remaining changes; with none left Apply is disabled.

**Done:** bUnit tests, including confirmations after a removal; checked in `azcfg ui --demo`; #94 closed by the release PR.

## S13-6. Integration and release 1.5.0
**Area:** orchestrator. **Depends on:** all cards.
- Merge the branches, full build and tests, end-to-end scenario, demo check with screenshots.
- `<Version>`, release notes, `CHANGELOG.md`, README, `docs/architecture.md`, `docs/ui-mvp-plan.md`, plan hand-off to S14.

**Done:** CI is green and the release PR is open. The owner merges it, which publishes 1.5.0.
