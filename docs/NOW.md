# Now

Read this first; it answers "what is done, what is next, what waits for the owner". At most 40 lines, no history.
Every release PR updates it. Updated: 2026-12-23.

**Released:** 1.6.1 (two UI defects, Promote / Transfer entry point).

**Next:** S15, release 1.7.0 — the plan file: an agent prepares a change, a person completes it, a stale plan is refused.
Contract and agent split: `docs/development-plan.md`, section *S15*. Estimate: 7–9 agent tasks of about 40 minutes. Not started.

**Then:**
1. 1.7.x — use it on real Azure; fixes only.
2. S16, 1.8.0 — a simpler UI; the scope is decided after 1.7.x.

**Waits for the owner:**
- The owner experiment: an agent with only the shipped skill checks one real task (before S15 if possible).
- Protect `master` in the repository settings.
- Keep using the map and note what sends you back to the portal.

**Not verified:** on real Azure — the map, pushes to disabled and shared secrets, `promote --changed --with-global`; the launch shortcut
after a restart, on Linux and macOS. Full list: `docs/development-plan.md`, section *1.7.x*.

**Where to look**

| Question | File |
| --- | --- |
| Session scope and protocol | `docs/development-plan.md` |
| Owner decisions 1–35 (binding) | `docs/owner-decisions.md` |
| Deferred ideas | `docs/backlog.md` |
| UI behaviour and rules | `docs/ui-mvp-plan.md` (only the sections you change) |
| UI type contracts | `docs/ui-contracts.md` (search by type name, do not read whole) |
