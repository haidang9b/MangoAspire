---
id: CHECKOUT-HEALTH-001
kind: feature
status: in_progress
priority: normal
createdUtc: 2026-12-04T14:40:23Z
updatedUtc: 2026-12-04T15:00:33Z
completedUtc: null
tags: [checkout-saga, orchestrator, admin, spa, dashboard]
---

# CHECKOUT-HEALTH-001 — Checkout health dashboard for admins

## Plan
*The user said to build it without a review round (2026-12-04); the spec stays `in-review` until
they read it.*

### Requirement
Spec: `specs/checkout-health-dashboard/` — problem, acceptance criteria and test plan live there.

### Backend
- **Slice:** `Mango.Orchestrators/Features/CheckoutHealth/GetCheckoutHealth.cs`
- **Query + Handler:** `GetCheckoutHealth.Query` → `ResultModel<CheckoutHealthDto>`; one grouped
  count by `StatusId`, folded into step / in-progress / failure counts in memory.
- **Validator:** none; the query has no input (validators are required for commands only).
- **Route:** `Routes/CheckoutHealthEndpoints.cs`, `GET /api/checkout-health`, admin policy.
- **Auth:** JWT bearer (same as `Orders.API`) plus an `Admin` policy: `mango` scope and the
  `role` claim equal to `admin`, ignoring case.
- **Saga writes:** stock failure → `StockReservedFailed`; payment failure → new `PaymentFailed`
  (appended to the enum, int column, no migration).
- **Persistence:** no schema change.
- **Integration events:** none.

### Frontend
- **Components:** `pages/AdminCheckoutHealthPage/` (CSS bar charts), navbar link for admins.
- **API client:** `api/checkoutHealthApi.ts`, exposed through `useApi`.
- **State:** none new; `useFetch` + `AdminRoute`.
- **Types:** `types/checkoutHealth.ts` → `CheckoutHealthDto`.

### Touchpoints
- `src/Services/Mango.Orchestrators/`: `Enums/CheckoutStatus.cs`, `Sagas/CheckoutSagaOrchestrator.cs`,
  `Extensions/*.cs`, new `Features/`, `Routes/`, `Dtos/`, `GlobalUsings.cs`, `.csproj`.
- `src/Gateway/Mango.Gateway/appsettings.json`, `src/Mango.AppHost/AppHost.cs`.
- New `tests/Services/Mango.Orchestrators.Tests/`, `MangoAspire.sln`.
- `src/UI/mango-ui/src/`: `api/`, `hooks/useApi.ts`, `types/`, `constants/`, `pages/`, `App.tsx`,
  `components/Navbar/Navbar.tsx`, `locales/en|vi/translation.json`.
- `docs/CHECKOUT_SAGA.md`, `.agent/memory/domains/checkout-saga.md`.

### Risks and open questions
- End-to-end needs the full Aspire stack (Docker); otherwise verified by tests, config review and
  SPA lint/build.

## Steps
- [x] **Step 1 — Business analysis and technical planning**
  - [x] Write `specs/checkout-health-dashboard/` (analyze-requirement)
  - [x] Context search: identify backend and frontend touchpoints
  - [x] Write the technical blueprint above
  - [x] Present clarifying questions to the user
  - [x] ~~Blueprint approved by the user~~ — skipped: the user asked to build it straight away; spec left `in-review`
- [x] **Step 2 — Implementation (full-stack)**
  - [x] Backend slice: command/query, handler, validator, DTOs, route (no validator: the query has no input)
  - [x] ~~Persistence: DbContext configuration and EF Core migration~~ — skipped: no schema change; `PaymentFailed` is a new value in an int column
  - [x] Frontend: React UI and api/ client calls
  - [x] Lazy-load the admin pages to keep the main chunk under Vite's 500 kB warning (user asked)
  - [x] Sync TypeScript interfaces with backend DTOs
- [ ] **Step 3 — Verification and quality**
  - [x] Backend tests written and `dotnet test` passing (solution: 269 passed, 0 failed; new project 11/11)
  - [x] `pnpm lint` and `pnpm build` passing for the SPA
  - [x] Zero compiler warnings (fix-warnings): 108 warnings in the solution build, none in a changed project
  - [ ] AC-6 / AC-7 end-to-end with the Aspire stack running and an admin login (manual)
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the implementation
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `feat/checkout-health-dashboard`
- Commits: `feat(checkout-saga): checkout health dashboard for admins (CHECKOUT-HEALTH-001)`
- PRs:
- Files: see Touchpoints
- Docs: `specs/checkout-health-dashboard/`, `docs/CHECKOUT_SAGA.md`
- Memory: `.agent/memory/domains/checkout-saga.md`, `.agent/memory/domains/frontend-spa.md`

## Decisions
- Record the failure step going forward instead of inferring it: today's data cannot tell a stock
  failure from a payment failure. Legacy `Failed` rows are shown as "step unknown".
- `PaymentFailed` is appended to the end of the enum so existing integer values keep their meaning.
- Server-side admin check, unlike the product admin endpoints, which rely on the SPA's `AdminRoute`.
- CSS bars instead of a chart library: four bars and three numbers don't justify a dependency.

## Gotchas
- The enum in `Enums/CheckoutStatus.cs` is named `OrderStatus`, not `CheckoutStatus`.
- The saga creates the order **before** reserving stock.
- The orchestrator's `UseApiPipeline` called `UseAuthorization()` twice and never
  `UseAuthentication()`.
- The SPA main chunk was ~494 kB on master; this page plus its strings took it to 501.65 kB, past
  Vite's 500 kB warning. Fixed by lazy-loading both admin pages: main `index` 294.86 kB + shared
  `components` 196.06 kB; the admin pages are 4.76 kB and 8.29 kB chunks.
- Lazy-loading moves a page's CSS out of the global bundle. `.text-center` lived only in
  `AdminProductsPage.css` but `OrderDetailsPage` uses it too, so it (and `.text-right`) moved to
  `index.css`. The duplicate `@keyframes shimmer` in that file and `ProductsPage.css` are identical,
  so their new load order changes nothing.
- `dotnet format --verify-no-changes MangoAspire.sln` already fails on master (25 findings, mostly
  CHARSET, all in projects this ticket doesn't touch); the changed projects verify clean.
- `sync-agent-harness.ps1 -Check` also scans `.claude/worktrees/` (another session's worktree):
  all 241 findings came from there, none from this branch.

## Open Questions

## Blockers

## Session Log
### 2026-12-04
- Context gathered; user asked to build an admin-only page without a review round. Branched
  `feat/checkout-health-dashboard` from `master` at `ea80ad8` (already up to date with origin).
- Built test-first: watched the 7 behaviour tests fail against stubs (one at first for a bad
  fixture: `ContextData = "{}"` fails `CartCheckedOutEvent` deserialization), then pass.
- Dark-mode bar colours `#6a9bf2` / `#e3617a` picked with the dataviz palette validator (theme
  pastels fail its lightness band); light mode uses the theme accents. Rendered both themes with
  sample data in headless Edge and checked the layout.
- User asked to lazy-load and commit. Lazy-loaded both admin routes; found and fixed the
  `.text-center` dependency by diffing every class in `AdminProductsPage.css` against the other
  pages' markup. Lint + build green, no chunk over 500 kB.
