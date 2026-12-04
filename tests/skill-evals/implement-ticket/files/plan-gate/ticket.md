---
id: EVAL-001
kind: feature
status: in_progress
priority: normal
createdUtc: 2026-12-01T09:00:00Z
updatedUtc: 2026-12-01T09:00:00Z
completedUtc: null
tags: [coupons]
---

# EVAL-001 - Reject expired coupons at checkout

## Plan
*Approved by the user before Step 2 starts.*

### Goal
Coupons get an expiry date; an expired coupon is rejected when it is looked up.

### Scope
Coupons.API only: an `ExpiresAtUtc` column, a migration, and a check in the GetCoupon handler.

### Steps
1. Add the column and migration.
2. Reject expired coupons in GetCoupon with a DataVerificationException.
3. Unit tests for both paths.

### Verification
`dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj`

### Risks and open questions
- Should a coupon with no expiry date be valid forever?

## Steps
- [ ] **Step 1 - Spec and plan**
  - [x] Define goal and scope
  - [x] Write the spec (`specs/eval-coupon-expiry/`) and the plan above
  - [ ] Plan approved by the user
- [ ] **Step 2 - Implementation**
  - [ ] Add the column and migration
  - [ ] Reject expired coupons in GetCoupon
- [ ] **Step 3 - Verification**
  - [ ] Coupons.API tests pass
  - [ ] Each AC ticked with evidence
- [ ] **Step 4 - Documentation, memory and completion**
  - [ ] Conventional commit created

## Links
- Branch:
- Docs: specs/eval-coupon-expiry/

## Decisions
## Gotchas
## Open Questions
## Blockers
## Session Log
