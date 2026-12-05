---
id: SEC-REGISTER-001
kind: security
status: not_started
priority: high
createdUtc: 2026-12-04T17:00:00Z
updatedUtc: 2026-12-04T17:00:00Z
completedUtc: null
tags: [identity, auth, registration, roles]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-REGISTER-001 — Self-registration lets anyone choose the Admin role

## Plan
*Approved by the user before Step 2 starts.*

### Threat / goal
Both identity providers let an anonymous visitor pick their own role at registration, Admin
included. The resulting access token carries `role=Admin` and the `mango` scope, which satisfies
every server-side `Admin` policy. Severity **high**: since COUPON-ADMIN-001 an admin can create a
coupon, so anyone can register as Admin, create a coupon larger than their cart, apply it and check
out for nothing (`CheckoutHandler` floors the order total at 0).

- Duende, `src/Services/Identity.API/MainModule/Account/AccountController.cs`: the anonymous
  `Register` POST calls `AddToRoleAsync(user, model.RoleName)` and creates the role first if it does
  not exist. The role list (`"Admin"` among them) is offered to the view.
- OpenIddict, `src/Services/OpenIdentity.App/Controllers/AccountController.cs`: accepts any role that
  already exists (Admin is seeded), falling back to `Customer` only for unknown names.
- Both `Views/Account/Register.cshtml` render a role dropdown.

Goal: registration always assigns the default customer role; admins come only from seeding or an
admin-only path.

### Scope
- In: both registration actions, their view models and views; the role lists offered to them.
- Out: an admin UI for promoting users; product-admin endpoints in Products.API, which have no
  authentication at all (a separate gap).

### Steps
*To be written when the ticket starts. Read `.agent/memory/domains/identity.md` first.*

### Verification
*Tests showing a registration that posts `RoleName=Admin` ends up with the default role, under both
providers.*

### Risks and open questions
- The role dropdown may be a deliberate dev convenience for creating admin accounts. The seeded admin
  account still exists under both providers; confirm that is enough for local development.
- Accounts already registered as Admin keep the role; decide whether to audit or reset them.
- Duende also adds a hard-coded `role=User` claim alongside the selected role; check whether that is
  intended.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [ ] Write the plan above
  - [ ] Plan approved by the user
- [ ] **Step 2 — Execute**
  - [ ] Carry out the planned changes
- [ ] **Step 3 — Verification**
  - [ ] Affected build/lint/tests passing
  - [ ] Security check clean (scan/audit shows no new findings)
  - [ ] Zero compiler warnings (fix-warnings), if code changed
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`, if applicable
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch:
- Commits:
- PRs:
- Files: `src/Services/Identity.API/MainModule/Account/AccountController.cs`,
  `src/Services/OpenIdentity.App/Controllers/AccountController.cs`
- Docs:
- Memory: `.agent/memory/domains/identity.md`
- Found by: the code review of COUPON-ADMIN-001

## Decisions
## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-04
- Opened from the COUPON-ADMIN-001 review. User chose a separate ticket over fixing it in the coupon
  branch. Nothing changed in the identity services yet.
