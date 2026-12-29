---
id: TICKET-ID
kind: bug
status: not_started
priority: normal
createdUtc: 1970-01-01T00:00:00Z
updatedUtc: 1970-01-01T00:00:00Z
completedUtc: null
tags: []
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# TICKET-ID — One-line title, no markdown

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/<slug>/` — the failure, the acceptance criteria for the fix and the test plan live there.

### Repro
*Exact steps, inputs, and environment that reproduce the failure. Observed vs. expected behavior.*

### Root cause
*What is actually wrong, traced link by link to the specific code/config responsible, with the proof. A full RCA report goes in `artifacts/rca.md` beside this file.*

### Fix
*The minimal change that addresses the root cause. Note the affected slice(s)/file(s).*

### Regression test
*What test proves this stays fixed, and where it lives.*

### Risks and open questions
*What else could be affected, and what needs a decision from the user.*

## Steps
- [ ] **Step 1 — Reproduce and diagnose**
  - [ ] Build a command that goes red on the reported symptom, and minimise it (diagnose-bug, phases 1-2)
  - [ ] Prove the root cause (diagnose-bug, phases 3-4)
  - [ ] Write `specs/<slug>/` (analyze-requirement)
  - [ ] Write the fix plan above
  - [ ] Fix plan approved by the user
- [ ] **Step 2 — Fix**
  - [ ] Add a regression test and watch it fail on the unfixed code (tdd)
  - [ ] Implement the fix in the affected slice(s); the regression test passes
  - [ ] Search for the same mistake elsewhere and report what turns up
- [ ] **Step 3 — Verification and quality**
  - [ ] Affected `dotnet test` / `pnpm lint`+`build` passing
  - [ ] Zero compiler warnings (fix-warnings)
  - [ ] No Critical review findings (code-review)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` with the fix, if applicable
  - [ ] Conventional commit created
  - [ ] Promote the root cause below to `.agent/memory/domains/`, if non-obvious

## Links
- Branch:
- Commits:
- PRs:
- Files:
- Docs:
- Memory:

## Decisions
## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*
