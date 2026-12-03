---
name: issue-orchestrator
description: Resolve a GitHub issue of AzCfg end to end by orchestrating subagents - read the issue, write an ADR as the contract, build the shared Core foundation yourself, then run parallel worktree agents per layer, merge, verify with an end-to-end CLI scenario. Use when asked to solve/orchestrate an issue (e.g. "resolve #40", "be the orchestrator for issue N").
argument-hint: <issue number> [extra acceptance criteria]
---

# Issue → working CLI (orchestrated)

## 0. Agent budget (applies to every step)
- The orchestrator (main session) keeps design, the ADR, the shared foundation, merges and review; it never delegates
  decisions. Agents only execute a fixed brief.
- **Count:** the smallest number that keeps files disjoint — usually 2–3 code agents per run, never more than 4 at
  once; one more only for docs. No agent for a task of a handful of tool calls: do it yourself.
- **Models:** code (Core/Infrastructure/CLI/UI, tests) → `model: "sonnet"`; docs-only edits (CHANGELOG, README,
  `docs/*.md`, csproj release notes, plan hand-off) → `model: "haiku"`; read-only searches → `Explore` with
  `model: "haiku"`. Opus only when the user asks.
- **Limited context:** the brief is self-contained and minimal — exact file paths to read (not "read the docs"), the ADR
  section numbers, exact signatures, files allowed/forbidden, verify commands, the report format. Do not paste
  conversation history or whole documents; reference `path:line` instead. No `fork` subagents (they inherit everything).
- **Short reports:** ask for ≤ 15 lines: branch, commit hash, public API added, test counts, anything not done. No diffs.
- Agents never push, open PRs or merge: they commit on their own branch; the orchestrator merges those branches.

## Merge rule (owner's decision, overrides any plan or protocol)
- **One pull request into `master` per run** — contract, every agent's work, integration fixes, docs and the release
  bump all go into one integration branch `feature/<id>-<slug>` from `origin/master`, then one PR into `master`.
- The PR description is short: what the run delivers (3–6 bullets), test count, what is not verified. No per-agent log.
- **Nobody merges into `master` except the owner.** The orchestrator opens the PR, waits for CI and asks; it never runs
  `gh pr merge`, never pushes to `master`, never enables auto-merge. Merging a `<Version>` change publishes to NuGet.

## 1. Understand (no agents yet)
- `gh issue view <N> --repo lordoleksiy/AzCfg` (always pass `--repo`; plain `gh issue view` may print nothing).
- Merge the issue with the user's own acceptance criteria from chat; the user's words win on conflicts.
- Read only: `CLAUDE.md`, the ADRs the issue touches, the Core types/ports on the path (`Model`, `Abstractions`,
  `Sync`, `UseCases`), the CLI commands involved and one CLI test as style sample.
- Baseline: `dotnet build AzCfg.slnx -v q --nologo` + `dotnet test AzCfg.slnx -v q --nologo`; note test counts.

## 2. Contract first
- Write `docs/adr/NNNN-<topic>.md` with `/adr`: decisions, new types with exact signatures, CLI surface,
  open questions with the default chosen. Agents read the ADR instead of re-deriving the design.
- Decide open questions of the issue yourself with the safest default and list them in the ADR and final report.

## 3. Foundation yourself
- Model/record changes every later step depends on (new properties, enums, warnings channel, port methods +
  fakes) — TDD in `tests/AzCfg.Core.Tests`, keep the solution compiling, commit on the integration branch and push it
  (no PR yet) so worktree agents branch from it.
- New list init-properties on result records default to `[]`; when empty, assign `Array.Empty<T>()` (a fresh
  empty `List` breaks record value equality in existing tests).
- Writing files from Bash heredocs can fail on quotes; use PowerShell `[IO.File]::WriteAllText` or the Write
  tool (the PostToolUse build hook reports red builds during TDD — expected).

## 4. Fan out
- One agent per layer/feature with **disjoint files** (`Agent`, `isolation: "worktree"`, run in parallel):
  Infrastructure adapter, Core use-case behavior, CLI commands. Two writers never share a file except
  `CliApp.cs` registrations (trivial merge).
- Worktree agents may start at the repo's default branch, not your HEAD: every brief starts with
  `git switch -c <agent-branch> <hash>` (the commit you want them on), then merge `<agent-branch>`.
- Each brief: ADR section to follow, exact signatures, files allowed/forbidden, tests expected, verify commands,
  commit message with the `Co-Authored-By` trailer, "do not push", short final report (branch, hash, API, counts).
- Interface additions break test stubs in `tests/AzCfg.Cli.Tests` — tell the agent to add members throwing
  `NotSupportedException`.
- CLI agents use `/add-cli-command`.

## 5. Merge and verify
- Into the integration branch (never `master`): `git merge --no-ff <agent-branch>` one by one; resolve `CliApp.cs`/stub conflicts by keeping both sides.
- Full build + test after each merge; then the end-to-end scenario test (`/cli-scenario-test`) covering the
  user's workflow (init → pull → ignore → push modes) in every mode the issue touches.
- `dotnet format AzCfg.slnx --verify-no-changes`; fix with `dotnet format AzCfg.slnx`.

## 6. Report
- What works now (commands), decisions taken for open questions, what is not verified against real Azure.
- Open the single PR into `master` (see *Merge rule*), wait for CI, give the link and ask the owner to merge.
