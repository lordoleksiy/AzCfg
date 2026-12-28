# Now

Read this first; it answers "what is done, what is next, what waits for the owner". At most 40 lines, no history.
Every release PR updates it. Updated: 2026-12-28.

**Released:** 1.7.0 (S15, plan file: an agent prepares a change, a person completes it, a stale plan is refused), once its PR is merged.

**Next:** 1.7.x — use 1.7.0 on real Azure for real tasks; fixes only. What to check: `docs/development-plan.md`, section *1.7.x*.

**Then:** S16, 1.8.0 — a simpler UI; the scope is decided after 1.7.x, inside the boundary of owner decisions 36–40.

**Waits for the owner:**
- The owner experiment: an agent with only the shipped skill checks one real task.
- Protect `master` in the repository settings.
- Keep using the map and note what sends you back to the portal.

**Not verified:** on real Azure — everything new in 1.7.0, the map, pushes to disabled and shared secrets, `promote --changed --with-global`; the launch shortcut
after a restart, on Linux and macOS. Full list: `docs/development-plan.md`, section *1.7.x*.

**Where to look**

| Question | File |
| --- | --- |
| Session scope and protocol | `docs/development-plan.md` |
| Owner decisions 1–40 (binding) | `docs/owner-decisions.md` |
| Deferred ideas | `docs/backlog.md` |
| UI behaviour and rules | `docs/ui-mvp-plan.md` (only the sections you change) |
| UI type contracts | `docs/ui-contracts.md` (search by type name, do not read whole) |
