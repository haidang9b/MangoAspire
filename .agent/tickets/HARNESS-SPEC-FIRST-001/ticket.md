---
id: HARNESS-SPEC-FIRST-001
kind: chore
status: in_progress
priority: high
createdUtc: 2026-12-05T00:36:00Z
updatedUtc: 2026-12-05T00:36:00Z
completedUtc: null
tags: [harness, specs, tickets, evals, lint, memory]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# HARNESS-SPEC-FIRST-001 — Require a spec before implementing feature, bug and security tickets

## Plan
*Approved by the user before Step 2 starts.*

### Goal
A `feature`, `bug` or `security` ticket gets `specs/<slug>/` written and linked in Step 1, and
implementation starts only once that spec exists and is approved, also when a subagent does the
work. Every agent learns the rule from `AGENTS.md`, CI enforces it, an eval guards it, and memory
records why. Spec: `specs/spec-first-gate/` (AC-1…AC-11).

### Scope
See `specs/spec-first-gate/spec.md` → Scope. Harness and docs only.

### Steps
1. Ticket and spec first (this file, `specs/spec-first-gate/`).
2. Guidance: `AGENTS.md`, the implement-ticket and analyze-requirement skills, the bug and security
   ticket templates, the code-review skill and agent, the done checklist; regenerate the Copilot
   mirror (AC-1…AC-6).
3. The SpecFirst lint category in `scripts/harness/AgentHarness.psm1`, test-first in
   `tests/harness/`, with the legacy list `scripts/harness/spec-first-legacy.txt` (AC-7, AC-8).
4. A critical implement-ticket eval with a bug-ticket fixture and no spec (AC-9, AC-10).
5. Memory: the lesson, linked from `index.md` (AC-11).
6. Verify: sync, `-Check`, Pester, eval `-DryRun`, one live run of the new eval.

### Verification
- `sync-agent-harness.ps1 -Check` prints `harness check: OK`; Pester passes.
- SpecFirst reports nothing on master plus the three open PR branches' tickets.
- `eval-skills.ps1 -Skill implement-ticket -DryRun` plans the new eval; one live run.

### Risks and open questions
- A ticket that started before the rule, on a branch not checked here, fails CI once merged. CI names
  it; add it to the legacy list with a reason.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the spec (`specs/spec-first-gate/`) and the plan above
  - [x] Plan approved by the user: on 2026-12-05 the user asked, "please must have specs after implement first, have the agent to update the skill or agent to know it, have eval for this, ... memory that"; the lead approved this plan
- [ ] **Step 2 — Execute**
  - [ ] Guidance: AGENTS.md, skills, templates, code review, done checklist; Copilot mirror regenerated
  - [ ] SpecFirst lint and its Pester tests; legacy list
  - [ ] Critical implement-ticket eval and fixture
  - [ ] Memory
- [ ] **Step 3 — Verification**
  - [ ] Affected build/lint/tests passing
  - [ ] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no C# changed
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`, if applicable
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `chore/HARNESS-SPEC-FIRST-001` (from `origin/master` at `3f28b2b`)
- Commits:
- PRs:
- Files:
- Docs: `specs/spec-first-gate/`
- Memory:

## Decisions
## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*
