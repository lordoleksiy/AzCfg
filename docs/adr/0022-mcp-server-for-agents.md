# 0022. MCP server for AI agents with human confirmation

Status: proposed (owner 2026-12-08: draft for a future release, not scheduled). The Agent Skill `skills/azcfg/SKILL.md`
shipped first as documentation; this ADR is the next step and needs the owner's decision before any code.
Builds on ADR 0003 (Core never prompts), ADR 0007 (secret safety), ADR 0011 (UI secret safety), ADR 0013 (command budget,
`--json`), ADR 0018 (secrets on push).

## Context
- AI coding agents already can drive azcfg: every command has `--json`, `--json` never prompts, secrets are `"***"`.
  The skill tells them how. Two gaps remain that guidance alone cannot close:
  1. **Confirmation is forgeable.** The typed confirmation of a protected environment is `--confirm <ENV>`, and `--yes`
     skips the rest. An agent can type both; the person may not see the command.
  2. **Discovery.** A skill is found only where it is installed. Agents find tools through MCP servers (the MCP Registry,
     NuGet `McpServer` packages run with `dnx`, client tool lists), with typed parameters and read-only / destructive hints.
- MCP *elicitation* (spec 2026-07-28) lets a server ask the person directly in the client UI during a tool call; the model
  does not see or answer the form. That is the missing human confirmation.
- `edit --set/--unset/--secret` has no dry run in `--json` (it needs `--yes` and applies); an agent cannot show the
  person the exact plan of an edit first.

## Decision

### D1. Hosting
- New client `azcfg mcp`: an MCP server over stdio in the same dotnet tool, like `azcfg ui` (ADR 0016). Project
  `src/AzCfg.Mcp` (MCP tools over Core + Infrastructure, no Spectre), hosted by a CLI command; package
  `ModelContextProtocol` (official C# SDK) via `Directory.Packages.props`.
- stdout belongs to the protocol; logs go to stderr. Auth stays `DefaultAzureCredential` (may open the browser sign-in
  on the person's machine, as the CLI does).
- Discovery: `.mcp/server.json` in the NuGet package (package type `McpServer`, argument `mcp`) and an entry in the
  official MCP Registry. The skill gains one line: prefer the MCP tools when the server is configured.

### D2. Tools
Results are the same use-case records the CLI writes with `--json` (`CliJson` contract), so the skill, CI and MCP read
one shape.

| Tool | Hint | Maps to |
|---|---|---|
| `status`, `check` | read-only | `status`, `status --check` |
| `diff`, `missing_keys` | read-only | `diff [a] [b]`, `diff --missing --all` |
| `plan_push` | read-only | `plan [--key] [--delete]` |
| `plan_edit` | read-only | **new**: the plan of `edit --set/--unset/--secret [--global]` without applying |
| `plan_promote` | read-only | the plan of `promote FROM TO [--key] [--global]` |
| `export` | read-only | `edit --json` (references only) |
| `config_list`, `ignore_list` | read-only | `config list`, `ignore list` |
| `pull`, `use` | destructive (local files) | `pull`, `use` |
| `push`, `edit`, `promote` | destructive (Azure) | apply of the plans above |

- No tool has a `confirm`, `yes` or `force` parameter. `force` and `delete` are booleans the person confirms (D3).
- No `ignore add/remove`, `config set`, `init`, `ui` or migration step 2 (`promote --delete`) in the first version.

### D3. Human confirmation (elicitation)
- Every destructive tool recomputes its plan and, before applying, sends a form-mode elicitation: environment, counts by
  kind, the keys (values of secrets never; plain values as `plan` shows them), conflicts, `touchesGlobal`, `force` /
  `delete` when set. Only `accept` applies; `decline` / `cancel` return a refusal record, nothing written.
- Protected environment: the form has a required text field "type `<env>` to apply"; it must match (as the CLI prompt).
- Global keys: a separate required checkbox in the same form (the CLI's global confirmation).
- The plan is applied with the etags it was computed with; a changed key fails (412) as in the CLI.
- **Client without elicitation:** read-only tools work; destructive tools on non-protected environments rely on the
  client's own tool approval (destructive hint); protected environments, `force`, `delete` and global keys are refused
  with the CLI command the person runs themselves.

### D4. Secret safety (unchanged rules, enforced at the tool boundary)
- No parameter accepts a secret value; secret references only by name (`--secret` semantics, ADR 0018).
- `edit` with `set` on a secret-like key (`SecretLikeKey`, the rule behind `SecretLikeKeyInTrackedFile`) is refused with the reference alternative.
- No result contains a secret value: only `SecretString` (`"***"`) and fingerprints; no reveal tool.
- `pull` / `use` write secrets to the local targets as the CLI does and return counts only.

## Open questions (default decisions)
- Same package or `AzCfg.Mcp` package? — same package with argument `mcp`, unless the `McpServer` package type requires
  a dedicated package; then a thin `AzCfg.Mcp` package.
- URL-mode elicitation that opens the plan in `azcfg ui` (Sync review, ADR 0021 basket) instead of a form? — deferred;
  form mode first.
- `plan_edit` also as a CLI dry run (`edit --set … --plan --json`)? — yes, same Core call; closes the CLI gap for the skill.
- Which clients support elicitation today — checked at implementation; the fallback in D3 covers the rest.

## Consequences
- Agents find azcfg without a skill and call typed tools; the person, not the model, confirms protected writes.
- One more client surface to keep in step with the CLI (tests: tool → record parity with `--json`).
- The skill stays the guidance for agents that use the shell; it is a convention, this ADR is the enforcement.

## Amendment 1 (2026-12-23): the plan file comes first
`plan_edit` and `plan_promote` exist as `edit --plan` and `promote --plan` (ADR 0024). A later MCP server returns that file and hands it to the
person; it does not need its own plan format. Still not scheduled (owner decision 34).
