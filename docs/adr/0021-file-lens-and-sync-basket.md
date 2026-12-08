# 0021. File lens and Sync basket

Status: accepted, implemented in 1.4.0 (owner decisions 2026-12-04 and 2026-12-07; session S8). Deviations of the
shipped code are listed under *Implementation in 1.4.0*.
Extends ADR 0011 (AD-6 rule 7, AD-10 cross-feature flows), ADR 0019 (stamps, one read per view), ADR 0020 (key model, file set).

## Context
Browse shows local files only as a synthesized "Local JSON": the user does not see the real file — its comments, order and
the keys azcfg does not manage — so it is hard to tell what a structural operation will touch. Sync shows every change of
a lane at once; a user who wants to push three keys has to untick all the others in the review, and the choice is lost when
they switch modes.

## Decision

### D1. File lens
- Browse presentation: **Tree | File | JSON (Azure)**. File replaces the synthesized "Local JSON"; it shows one file of the
  project file set (ADR 0020 D2: bound targets and included files) as its real text, read-only, never filtered.
- Monaco, read-only. Gutter decorations come from the key model (ADR 0020 D1) joined by key: A/M/D sync state, ⇣ pull,
  `!` conflict, unmanaged, overridden, global, duplicate, problem, draft. A click on a decorated line selects the key in
  the shared inspector; selecting a key elsewhere reveals its line. "Open in IDE" uses `IFileOpener` (disabled for user-secrets).
- Explorer file rows open the File lens on that file.
- No free-text editing: changes go through the existing structural operations (format-preserving patch, ADR 0019).

### D2. `ILocalFileText` port (Core)
`ILocalFileText.ReadAsync(LocalTargetBinding file, ProjectBinding binding, CancellationToken ct) → LocalFileText`:
- `LocalFileText(string? Text, IReadOnlyList<LocalValueSpan> Spans, LocalFileStamp Stamp, string? Unreadable)`.
  `LocalValueSpan(string Key, int Start, int Length, int Line, bool IsMasked)`: the span of the key's **value** in `Text`
  (char offset and length, 1-based line), key in configuration form (`A:B`; for `local.settings.json` the `Values` key as-is).
- A missing file: `Text = ""`, no spans, `Stamp.Hash = null`.
- Masking happens inside the implementation, before the text leaves it (AD-6 rule 7, ADR 0018 D5 "one local secrecy
  rule"): every value for which `LocalSecrecy.IsMaskedInText(key, file, binding)` is true is replaced by `"***"` and its span
  points at the mask. That rule is `LocalSecrecy.IsMasked` plus: a file of kind `UserSecrets` is masked whole, whatever its
  role. A `"value"` inside a `{ "@kv": … }` object is always masked. Objects and arrays under a masked key are masked leaf by leaf.
- Comments, whitespace, order and unmanaged keys are kept as they are; only masked values change.
- A file that cannot be parsed (`JsonSyntaxParser` refuses it): `Unreadable` carries the value-free reason, `Spans` is
  empty, and `Text` is the raw text **only when no value of the file could be masked** (the file is not the secrets target
  and not user-secrets); otherwise `Text = null`.
- `Stamp` is the stamp of the bytes read (ADR 0019 D3), so a later structural operation from the lens can pass it as
  `ExpectedStamp`.
- **Reveal (developer tool, owner 2026-12-07):** a masked value can be revealed one key at a time, as AD-6 rules 1–2 do for
  remote secrets: a click on a masked span (or Reveal in the inspector) asks `ILocalFileText.RevealAsync(file, key, ct) →
  SecretString` for that key only; the value is shown in the inspector's `SecretValue` field, never written into the Monaco
  model (AD-6 rule 7 stays), and hidden after 30 s, on tab change and on `Dispose`. A `{ "@kv": name }` reference without
  `"value"` reveals through the existing remote Reveal (`ISecretStore.GetAsync`). No "unmask the whole file" switch.
- The UI reads it per file and caches it in the view's local cache (dropped by `LocalWrite`, `Binding`, `Refresh`).

### D3. Sync basket (owner decisions 4, 5)
- Lanes (`SyncLane`): `Push` (⇡ local → active environment), `Edits` (✎ the existing draft → its environment), `Pull`
  (⇣ active environment → local). Migrate stays its own two-step view, outside the basket.
- The basket is a **selection for the next sync**, not a trash: it never holds deleted keys or values, and removing a key from
  it restores nothing. Tracking and restoring deletions is a separate feature (deletion journal, `docs/development-plan.md`
  §S9, postponed by the owner 2026-12-08).
- The basket holds **keys only** (no values), per environment (OrdinalIgnoreCase) and lane, keys ordinal (as sync). It
  lives in `ProjectSession` for the session's lifetime: it survives mode switches, environment switches and every
  `Invalidate` cause, like drafts.
- Keys enter from the File lens gutter, the Tree and the inspector ("Add to push" / "Add to pull" / "Add to edits").
- Review always re-plans in Core and intersects the plan with the basket (`PlanSelection.Select`, `PullSelectedAsync`); no
  plan is cached in the basket. Basket keys the new plan no longer changes are listed as "no longer changed". The changes
  outside the basket are counted: "N more changes outside the basket [Add]".
- **Empty basket = 1.3.0 behaviour** (every change of the lane preselected). A non-empty basket preselects only its keys.
- "Remove from basket" changes nothing on disk or in Azure; "Discard change" undoes the change (push lane: pull the key
  from Azure; edits lane: revert the draft key) and then removes the key from the basket.
- A key in two lanes of the same environment gets a warning on both review rows (`ProjectSession.LanesOf`); not a blocker.
- After apply: applied keys leave the basket; keys that failed (412 etag conflict, refused write) stay and are marked
  failed until they are applied or removed; a re-add clears the mark.
- Cross-feature entry: `IBasketFlow.AddAsync(projectId, environment, lane, keys)` in `AzCfg.Ui/Shared` (the AD-10 pattern
  of `IActivationFlow`). The default `NoOpBasketFlow` returns `false` and changes nothing; the Sync feature replaces it
  (it validates the lane — Push and Pull only for the active environment, AD-8 — adds the keys and shows a toast).

### D4. Contracts shared by the agents (step 0 PR)
Core: `ILocalFileText` (`ReadAsync`, `RevealAsync`), `LocalFileText`, `LocalValueSpan`, `LocalSecrecy.IsMaskedInText`.
Ui.Application: `SyncLane`, `SyncBasket` (immutable: `Keys`, `Failed`, `Add`, `Remove`, `AfterApply`), `ProjectSession`
basket members (`BasketFor`, `AddToBasket`, `RemoveFromBasket`, `CompleteBasket`, `LanesOf`, `BasketCount`).
Ui: `IBasketFlow`, `NoOpBasketFlow` (registered with `TryAdd`). Behaviour is S8a's (port implementation, File lens) and
S8b's (Sync review), rendering likewise.

## Consequences
- No CLI or `--json` change; `azcfg` push/pull keep their key filters.
- New security invariant tests (S8a): no secret value in the lens text for user-secrets, a secrets target and a shared
  `local.settings.json`; comments of the real file visible; the text is never filtered.
- Owner confirmed 2026-12-07: the lens text of an unparseable secrets file is withheld rather than shown raw; a basket key that
  no plan changes stays in the basket until the user removes it; masked values are revealed per key (D2), not per file.
  The basket is per environment (a key added for `dev` is not in `stage`'s review).

## Implementation in 1.4.0
Shipped by PR #102 (step 0), #103 (owner answers) and #104 (release). Where the code differs from the decision above:
- **Entry points (D3):** keys enter the basket from the File lens and the inspector ("Add to push" / "Add to pull" /
  "Add to edits"); the Tree context-menu entry is not added.
- **Reveal (D2):** a click on any marked line of the lens, masked or not, selects the key; the value is revealed with the
  inspector's Reveal, which reads the key through `ISecretRevealService.RevealLocalAsync` (bound targets), shown in
  `SecretValue` and hidden after 30 s or on tab change. `ILocalFileText.RevealAsync` is implemented by
  `LocalFileTextReader` but the UI does not call it yet. The security rule is unchanged: no value enters the Monaco model.
- **Demo:** a target without a file (the in-memory demo user-secrets) is rendered from its values, masked by the same rule.
These are recorded as known gaps in `docs/development-plan.md`; closing them needs no new decision.
