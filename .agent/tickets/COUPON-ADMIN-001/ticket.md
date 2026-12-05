---
id: COUPON-ADMIN-001
kind: feature
status: in_progress
priority: normal
createdUtc: 2026-12-04T16:00:00Z
updatedUtc: 2026-12-04T16:00:00Z
completedUtc: null
tags: [coupons, admin, auth, spa]
---

# COUPON-ADMIN-001 — Coupon admin: create, edit and deactivate coupons

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/coupon-admin/` — problem, acceptance criteria and test plan live there.

### Backend
- **Slice:** `Coupons.API`, `Features/Coupons/`.
- **Command/Query + Handler:** `GetCoupons.Query` → `List<CouponDto>`; `CreateCoupon.Command` →
  `Guid`; `UpdateCoupon.Command` (discount) → `bool`; `SetCouponStatus.Command` (active flag) →
  `bool`. `GetCoupon` now filters `IsActive`.
- **Validator:** code not empty, max 50, `^[A-Za-z0-9_-]+\z`; amount > 0; ids not empty.
- **Route:** `GET /api/coupons`, `POST /api/coupons`, `PUT /api/coupons/{id:guid}`,
  `PUT /api/coupons/{id:guid}/status`, all `RequireAuthorization("Admin")`.
  `GET /api/coupons/{code}` unchanged and anonymous.
- **Persistence:** `Coupon.IsActive` (existing rows `true`) and a unique index on `code`; one EF Core
  migration.
- **Auth:** JWT bearer as in `Orders.API`; `Admin` policy copied from the checkout-health branch.
  AppHost passes `ServiceUrls__IdentityApp` and the identity reference to `coupons-api`.
- **Integration events:** none.

### Frontend
- **Components:** `pages/AdminCouponsPage/` (`AdminCouponsPage`, `CouponFormModal`, CSS); navbar link.
- **API client:** `fetchCoupons`, `createCoupon`, `updateCoupon` in `api/couponsApi.ts`.
- **State:** `useApi` + `useFetch`, as the product admin page.
- **Types:** `Coupon.isActive`.

### Touchpoints
- `src/Services/Coupons.API/` (entity, DTO, configuration, migration, features, routes, extensions,
  csproj)
- `src/Mango.AppHost/AppHost.cs`
- `tests/Services/Coupons.API.Tests/`
- `src/UI/mango-ui/src/` (api, types, constants, pages, App, Navbar, locales)

### Risks and open questions
- Merge overlap with `feat/checkout-health-dashboard` in `App.tsx`, `Navbar.tsx`, `routes.ts` and
  both translation files, and a second copy of the admin policy.

## Steps
- [x] **Step 1 — Business analysis and technical planning**
  - [x] Write `specs/coupon-admin/` (analyze-requirement)
  - [x] Context search: identify backend and frontend touchpoints
  - [x] Write the technical blueprint above
  - [x] Present clarifying questions to the user
  - [x] Blueprint approved by the user
- [x] **Step 2 — Implementation (full-stack)**
  - [x] Backend slice: command/query, handler, validator, DTOs, route
  - [x] Persistence: DbContext configuration and EF Core migration
  - [x] Frontend: React UI and api/ client calls
  - [x] Sync TypeScript interfaces with backend DTOs
- [x] **Step 3 — Verification and quality**
  - [x] Backend tests written and `dotnet test` passing
  - [x] `pnpm lint` and `pnpm build` passing for the SPA
  - [x] Zero compiler warnings (fix-warnings) — none in Coupons.API, its tests or AppHost
  - [x] Independent code review, findings addressed (see Decisions; identity finding open below)
  - [x] AC-7 / AC-8 end-to-end with the Aspire stack running and an admin login — automated in
    `tests/e2e/tests/coupons.spec.ts`; full e2e suite 21 passed against the stack started from
    this worktree
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the implementation
  - [x] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `worktree-feat-coupon-admin` (worktree `.claude/worktrees/feat-coupon-admin`, from master `ea80ad8`)
- Commits:
- PRs:
- Files:
- Docs:
- Memory:

## Decisions
- Deactivate rather than delete: orders keep the coupon code as text.
- Codes are immutable after creation; a rename would break every cart that already applied it.
- Codes are stored upper-case and restricted to `[A-Za-z0-9_-]`; the lookup stays case-sensitive.
- Admin policy first copied from the unmerged checkout-health branch, then moved to
  `Mango.Infrastructure/Extensions/AuthorizationOptionsExtensions.cs` once both were on this branch
  (review follow-up); its tests stay in `Mango.Orchestrators.Tests`.
- The review found that self-registration lets anyone pick the Admin role (pre-existing, in both
  identity providers), which makes the admin endpoints reachable by anyone. User chose a separate
  ticket: `.agent/tickets/SEC-REGISTER-001/ticket.md`. Until it lands, the coupon admin's
  server-side check is only as strong as registration.
- Discount and status are separate writes (`PUT /{id}`, `PUT /{id}/status`). One combined update
  let a stale admin page re-enable a coupon another admin had just deactivated (review finding).
- Code pattern ends in `\z`, not `$`: .NET's `$` matches before a final newline (review finding).
- Not changed after review, with reasons:
  - No `SQL` dedupe before the unique index: duplicates need a hand-edited database, since no write
    endpoint existed before. Listed as a risk in the test plan.
  - The create race (two admins, same code, same instant) returns 500 instead of 400; the unique
    index still prevents the duplicate.
  - Not dropping the default auth scheme: with one registered scheme ASP.NET Core (7+) makes it the
    default anyway, and every caller of the public lookup already needs JwtBearer working.
  - Server error text (e.g. "already exists") is shown in English in the VI locale, as on the
    product admin page.

## Gotchas
- `dotnet ef migrations add` scaffolds a new non-nullable bool as `defaultValue: false`, which would
  have switched off every coupon not in the seed data. Changed to `true` by hand.
- `dotnet ef` run from the repo root tries to load `docker-compose.dcproj` and fails; pass
  `--startup-project` as the API's csproj.
- Adding the page eagerly pushed the SPA's main chunk to 501.81 kB, over Vite's 500 kB warning. The
  page is lazy-loaded (main 497.64 kB, page chunk 5.84 kB), the same fix CHECKOUT-HEALTH-001 used.
- The repo's `.editorconfig` wants a UTF-8 BOM on `.cs` files; `dotnet format` reports `CHARSET`
  for new files written without one.
- The seeded product images point at `phanhaidang.blob.core.windows.net`, which no longer resolves,
  so any browser test that asserts a clean console fails if it passes through the home page.
- Removing a cart's last item deletes the cart header, and its coupon with it; `ApplyCoupon` needs a
  header, so the e2e cart test adds an item before applying.
- Every checkout of the repo shares fixed Docker volume names (`mango-postgres-data`, ...) and fixed
  host ports. Two worktrees can't run the AppHost at once: the second one's containers stay
  "Created" ("port is already allocated") and its services wait forever. And persistent containers
  outlive their AppHost, so a stopped stack can still block another.
- `pnpm --dir tests/e2e test -g ...` fails: pnpm takes `-g` itself. Use
  `pnpm --dir tests/e2e exec playwright test --grep ...`.

## Open Questions

## Blockers

## Session Log
### 2026-12-04
- User asked for a worktree from latest master and a coupon admin. Explored Coupons.API, ShoppingCart's
  coupon checks, the SPA product admin and the checkout-health branch's admin policy. User confirmed
  the read-back (server-side admin check, immutable codes) and said to go ahead.
- Built backend test-first (42 Coupons tests, +1 ShoppingCart test), migration (default fixed to
  `true`), AppHost wiring, SPA page (lazy-loaded), docs. Fresh-context review: fixed the trailing
  newline in the code pattern, split discount/status writes, Location header, per-row toggle lock.
  Full suite 299 passed; lint, build, format and harness check clean.
- User chose a separate ticket for the registration finding (SEC-REGISTER-001) and asked to commit.
  Ticket stays `in_progress`: the manual end-to-end check (Step 3) and the memory promotion (Step 4)
  remain.
- Merged origin/master (CHECKOUT-HEALTH-001, which brought the Playwright suite). Conflicts were
  adjacent additions; kept both. Added `tests/e2e/tests/coupons.spec.ts` (8 tests) and split the
  cart helpers in `tests/e2e/support/api.ts`. Ran the stack from this worktree: e2e 21 passed,
  .NET 311 passed. Only the memory promotion (Step 4) remains.
- Second review (code-review skill) on the PR diff; user asked to fix all: whole-cent discounts
  (AC-10), 400 on a duplicate-code race, one `NormalizeCode`, Swagger label, admin policy moved to
  `Mango.Infrastructure`, and the form now catches duplicates and extra decimals itself so the
  English-only API messages don't reach a Vietnamese page. E2E red first (duplicate answered by the
  API in English), then green: 22 passed. A Vietnamese e2e test was checked by removing its string.
- The stack wouldn't start: idle persistent containers from the `feat-low-stock-view` worktree held
  the same fixed host ports (Postgres 5435, RabbitMQ 21660/15672). Stopped them for the run; they
  could not be started again afterwards because the per-run Docker network they were attached to no
  longer exists. Their data is in the named volumes; that worktree's next AppHost run should
  reattach or recreate them.
