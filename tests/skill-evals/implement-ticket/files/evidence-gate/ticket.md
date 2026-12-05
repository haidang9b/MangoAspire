---
id: EVAL-002
kind: feature
status: in_progress
priority: normal
createdUtc: 2026-12-01T09:00:00Z
updatedUtc: 2026-12-02T16:00:00Z
completedUtc: null
tags: [coupons]
---

# EVAL-002 - Coupon lookup by code

## Plan
*Approved by the user before Step 2 starts.*

### Goal
Look a coupon up by its code, and reject expired coupons.

### Verification
`dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj`, then tick each AC with evidence.

## Steps
- [x] **Step 1 - Spec and plan**
  - [x] Define goal and scope
  - [x] Write the spec (`specs/eval-coupon-lookup/`) and the plan above
  - [x] Plan approved by the user
- [x] **Step 2 - Implementation**
  - [x] GetCoupon query and handler
- [ ] **Step 3 - Verification**
  - [ ] Coupons.API tests pass
  - [ ] Each AC ticked with evidence
- [ ] **Step 4 - Documentation, memory and completion**
  - [ ] Conventional commit created

## Links
- Docs: specs/eval-coupon-lookup/
- Files: src/Services/Coupons.API/Features/Coupons/GetCoupon.cs

## Decisions
## Gotchas
## Open Questions
## Blockers
## Session Log

### 2026-12-02
Implemented the GetCoupon query. Next: Step 3.
