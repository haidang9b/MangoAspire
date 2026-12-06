# Delegating ticket work to subagents

What a delegated agent knows, and what was lost when that was forgotten. The rule itself is in
`AGENTS.md` → Specs and tickets; don't restate it here.

## What a subagent sees

- `AGENTS.md` (through `CLAUDE.md`) and its brief. Nothing else is guaranteed.
- A user-only workflow such as `.claude/skills/implement-ticket/SKILL.md` is not loaded unless the
  brief says to read it. Path-scoped rules load only when the agent touches a matching file.
- So a subagent follows only the steps its brief or `AGENTS.md` names. A step that lives only in a
  skill is skipped silently.

## Parallel agents share one scratchpad (2026-12-06)

- Subagents of one session get the same scratchpad directory. REFACTOR-CONFIG-001's
  `baseline-build.log` was overwritten by a sibling's file of the same name. Each agent should write
  under its own subfolder (or prefix) and say so in its brief.

## Lesson: the skipped spec step (2026-12-04)

- Six backlog tickets of kind `bug` and `security` were implemented by parallel subagents with no
  `specs/<slug>/`. SEC-XSS-001, SEC-SPA-001, SEC-PCI-001 and DATA-CONC-001 got specs written
  after implementation, so they record the code instead of shaping it; REL-SAGA-001 and
  REL-OUTBOX-001 have none.
- Causes: implement-ticket required a spec only for `feature` tickets, the bug and security
  templates had no spec task, the lead's briefs never named the step, and nothing checked it.
- Fix (HARNESS-SPEC-FIRST-001): the rule moved into `AGENTS.md`, the templates and skills; the
  SpecFirst lint fails a started ticket without a linked spec; implement-ticket eval
  `spec-first-for-bug` guards it. Pre-rule tickets are listed in
  `scripts/harness/spec-first-legacy.txt`, a closed list: the lint checks each entry's
  `createdUtc` and Pester pins its IDs, so an agent can't turn CI green by adding a ticket.
- Generalisation: when a step matters, put it where every agent reads it (`AGENTS.md` or the
  brief) and back it with a deterministic check. A skill alone doesn't reach a delegated agent.
