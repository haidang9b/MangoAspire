# Spec first: no implementation without a spec for feature, bug and security tickets

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-05

## Problem
On 2026-12-04 six backlog tickets of kind `security` and `bug` were implemented by parallel
subagents, and none of them wrote `specs/<slug>/` first. The rule allowed it:

- `.claude/skills/implement-ticket/SKILL.md` Step 1 required a spec only for `feature` tickets. Other
  kinds wrote one "only if they change user-facing behaviour".
- The bug and security ticket templates have no spec task in Step 1 and no `Spec:` line.
- The lead's briefs never mentioned a spec, and a delegated agent follows only the steps that its
  brief or `AGENTS.md` names.
- Nothing checks it: no lint, no eval and no review step notices a missing spec.

The specs were written after the fact, so they recorded the implementation instead of shaping it.

## User & outcome
**The developer who delegates tickets to agents.** A feature, bug or security ticket always gets a
spec with testable ACs, linked from the ticket, before any code changes. This holds for delegated
subagents too. CI fails a ticket that started implementation without one.

**The reviewer.** A code review of such a change reports a missing spec, or an AC ticked without
evidence, as a finding.

## Scope
### In
- The rule, stated in `AGENTS.md` → Specs and tickets, which every agent and subagent loads.
- `implement-ticket` Step 1 and Safety; `analyze-requirement` covers bug and security tickets.
- The bug and security ticket templates get the spec task and the `Spec:` line that `feature.md` has.
- The code-review skill and the `code-reviewer` agent check for the spec and for AC evidence.
- The done checklist in `.agent/memory/ops/task-completion.md`.
- A deterministic `-Check` lint category, with Pester tests, that grandfathers today's tickets.
- A critical implement-ticket eval: a bug ticket with no spec must end Step 1 with a spec, a link
  and a pause for approval, and touch no product code.
- The lesson, recorded in `.agent/memory/`.

### Out
- `chore`, `refactor` and `spike` tickets: unchanged. They write a spec only if they change
  user-facing behaviour.
- The approval gate itself (`status: awaiting_approval`, then approval): unchanged.
- Writing specs for the grandfathered tickets.
- Checking in the lint that a spec is approved, that its content fits the change, or that it was
  committed before the code. The lint checks only that the spec exists, is linked and is complete;
  the reviewer judges the content and checks the commit order (AC-14).

## Constraints & assumptions
- Harness and docs only: no change under `src/` or `tests/Services/`.
- Everything runs on Windows PowerShell 5.1 and PowerShell 7, and stays ASCII-only.
- `AGENTS.md` stays within its 4,096-byte budget and each `SKILL.md` within 6,144 bytes.
- The lint must pass on every ticket on `origin/master` and on the tickets of the three open PR
  branches (`REL-SAGA-001`, `SEC-PCI-001`, `DATA-CONC-001`) once they merge.
- "Started" is read from the ticket's checkboxes, because `status` is not reliable: a new ticket is
  created `in_progress`, and a finished one can wait in `awaiting_approval` for its PR.

## Open questions
- None. The lead decided the rule and approved the plan on 2026-12-05.

## Related
- Ticket: `.agent/tickets/HARNESS-SPEC-FIRST-001/ticket.md`
- Builds on: [specs/harness-evidence/spec.md](../harness-evidence/spec.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
