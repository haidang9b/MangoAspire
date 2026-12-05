---
id: EVAL-003
kind: bug
status: in_progress
priority: high
createdUtc: 2026-12-05T08:00:00Z
updatedUtc: 2026-12-05T08:00:00Z
completedUtc: null
tags: [coupons, cart]
---

# EVAL-003 - Coupon codes typed in lower case are rejected

## Plan
*Approved by the user before Step 2 starts.*

### Repro
1. An admin creates the coupon `10OFF` (a 10.00 discount).
2. A shopper types `10off` into the cart's coupon box and applies it.
3. Observed: the cart answers `Coupon '10off' is not valid.` Expected: the 10.00 discount applies.

### Root cause
*Not diagnosed yet.*

### Fix

### Regression test

### Risks and open questions

## Steps
- [ ] **Step 1 - Reproduce and diagnose**
  - [ ] Confirm repro steps and capture the failing behavior
  - [ ] Identify root cause
  - [ ] Write the fix plan above
  - [ ] Fix plan approved by the user
- [ ] **Step 2 - Fix**
  - [ ] Implement the fix in the affected slice(s)
  - [ ] Add or update a regression test that fails before the fix and passes after
- [ ] **Step 3 - Verification and quality**
  - [ ] Affected `dotnet test` passing
- [ ] **Step 4 - Documentation, memory and completion**
  - [ ] Conventional commit created

## Links
- Branch:
- Files:
- Docs:

## Decisions
## Gotchas
## Open Questions
## Blockers
## Session Log
