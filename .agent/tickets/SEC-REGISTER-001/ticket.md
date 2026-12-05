---
id: SEC-REGISTER-001
kind: security
status: abandoned
priority: high
createdUtc: 2026-12-04T17:00:00Z
updatedUtc: 2026-12-05T07:10:00Z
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
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] ~~Write the plan above~~ — skipped: superseded by SEC-AUTH-001
  - [x] ~~Plan approved by the user~~ — skipped: superseded by SEC-AUTH-001
- [x] **Step 2 — Execute**
  - [x] ~~Carry out the planned changes~~ — skipped: done by SEC-AUTH-001 commit `80b1cfb`
- [x] **Step 3 — Verification**
  - [x] ~~Affected build/lint/tests passing~~ — skipped: superseded; see Decisions for what remains
  - [x] ~~Security check clean (scan/audit shows no new findings)~~ — skipped: superseded
  - [x] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no code here
- [x] **Step 4 — Documentation, memory and completion**
  - [x] ~~Sync `/docs`, if applicable~~ — skipped: SEC-AUTH-001 documented it (`46d1d1d`)
  - [x] ~~Conventional commit created~~ — skipped: no code here
  - [x] ~~Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious~~ — skipped:
        `identity.md` → Roles already records it

## Links
- Branch:
- Commits:
- PRs:
- Files: `src/Services/Identity.API/MainModule/Account/AccountController.cs`,
  `src/Services/OpenIdentity.App/Controllers/AccountController.cs`
- Docs:
- Memory: `.agent/memory/domains/identity.md`
- Found by: the code review of COUPON-ADMIN-001
- Superseded by: `.agent/tickets/SEC-AUTH-001/ticket.md`, commit `80b1cfb` ("fix(identity): stop
  self-registration from granting the Admin role"). It reaches master through SEC-AUTH-002's PR
  (`.agent/tickets/SEC-AUTH-002/ticket.md`, branch `fix/SEC-AUTH-002-token-audience`)

## Decisions
- Abandoned 2026-12-05 (lead review triage of SEC-AUTH-002): superseded by SEC-AUTH-001, which lands
  via SEC-AUTH-002's PR. `80b1cfb` makes both providers always assign `Customer` on registration,
  drops `RoleName` from both register view models and the role picker from both views, and adds
  `Mango.Core/Auth/AuthRoles.cs`. Admin accounts come only from `SeedUsers`. Not marked completed:
  the verification asked for here was not done in this ticket.
- What remains:
  - Tests showing that a registration posting `RoleName=Admin` ends up `Customer`, under both
    providers. Neither `Identity.API` nor `OpenIdentity.App` has a test project, so these belong to
    TEST-INT-001.
  - Auditing accounts that registered as Admin before the fix, in both identity databases. This is
    an operator step after merge (backlog item 0, step 7, and SEC-AUTH-002's ticket).
  - Duende's hard-coded `role: User` claim on registration: inert, left as is (SEC-AUTH-001 →
    Gotchas).

## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-04
- Opened from the COUPON-ADMIN-001 review. User chose a separate ticket over fixing it in the coupon
  branch. Nothing changed in the identity services yet.

### 2026-12-05
- Abandoned as superseded by SEC-AUTH-001 (`80b1cfb`), per the SEC-AUTH-002 review triage. See
  Decisions for what remains.
