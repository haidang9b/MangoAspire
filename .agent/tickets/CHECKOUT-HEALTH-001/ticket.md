---
id: CHECKOUT-HEALTH-001
kind: feature
status: in_progress
priority: normal
createdUtc: 2026-12-04T14:40:23Z
updatedUtc: 2026-12-04T15:37:37Z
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
- [x] **Step 3 — Verification and quality**
  - [x] Backend tests written and `dotnet test` passing (solution: 269 passed, 0 failed; new project 11/11)
  - [x] `pnpm lint` and `pnpm build` passing for the SPA
  - [x] Zero compiler warnings (fix-warnings): 108 warnings in the solution build, none in a changed project
  - [x] AC-6 / AC-7 end-to-end with the Aspire stack running and an admin login (automated, 23/24 checks; the 1 failure is a dead image host, see Gotchas)
  - [x] Fix the Refit 500s the E2E run exposed (ShoppingCart.API checkout, Mango.Web home), user asked
  - [x] Playwright E2E suite in `tests/e2e` (user asked): 12 passed against the running stack
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the implementation
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `feat/checkout-health-dashboard`
- Commits: `feat(checkout-saga): checkout health dashboard for admins (CHECKOUT-HEALTH-001)`,
  `fix(refit): use generated Refit clients in ShoppingCart.API and Mango.Web`,
  `test(e2e): add Playwright suite against the running stack (CHECKOUT-HEALTH-001)`,
  `fix(checkout-health): address review notes (CHECKOUT-HEALTH-001)`
- PRs:
- Files: see Touchpoints; plus `tests/e2e/`, `src/Services/ShoppingCart.API/`, `src/UI/Mango.Web/`
- Docs: `specs/checkout-health-dashboard/`, `docs/CHECKOUT_SAGA.md`
- Memory: `.agent/memory/domains/checkout-saga.md`, `.agent/memory/domains/frontend-spa.md`, `.agent/memory/stack.md`, `.agent/memory/ops/commands.md`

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

- E2E found two pre-existing problems outside this ticket: `POST /api/carts/checkout` returns 500
  ("needs the reflection request builder") because `ShoppingCart.API` declares `ICouponsApi` but
  doesn't reference `Refit` directly (see the comment in `Directory.Packages.props`); and product
  images point at `phanhaidang.blob.core.windows.net`, which no longer resolves (NXDOMAIN), so every
  visit to `/` logs 5 console errors.

- `dotnet run` on the AppHost uses the `https` launch profile, which sets `IdentityType=Duende` and
  overrides `appsettings.json`'s `OpenIddict`. Pass `-- --IdentityType OpenIddict` to get OpenIddict.
- Running the Duende provider rewrites its signing keys in the source tree:
  `src/Services/Identity.API/keys/` is tracked, and the run deleted the committed key and wrote a
  new untracked one. Left out of every commit; the user decides whether to restore it or ignore the
  folder.

## Open Questions
- Product images: `phanhaidang.blob.core.windows.net` no longer resolves. Needs a decision on where
  images should come from; not fixed.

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
- E2E (user asked, "auto"): ran the AppHost (Duende, not OpenIddict as first reported: see Gotchas; Grafana off) and drove Edge with
  playwright-core. Checkout through the cart API hit the Refit 500, so the run published two
  `CartCheckedOutEvent`s to `carts.events` via the RabbitMQ management API instead; the real saga
  then produced checkedOut 2, paymentSucceeded 1, failedAtStockReservation 1, unknown 0, and the page
  matched. Side effects in the local dev DB: 2 orders and 1 reserved unit of Aloo Gobi for
  customer1, and customer1's cart was emptied by the script and now holds 1 Aloo Gobi.
- User asked to fix the problem and keep the E2E code. Refit fix, test first:
  `AddServices_When_CouponsApiIsResolved_Then_ReturnsAGeneratedClient` failed with
  `NotSupportedException` (same as production), then passed after a direct `Refit` reference +
  `AddRefitGeneratedClient` in ShoppingCart.API. Mango.Web had the same bug (home page 500, no test
  project); same fix, verified live (200) and by the e2e suite. No RF006 diagnostics.
- `tests/e2e`: Playwright + TypeScript, own pnpm package, Edge channel, setup project saves each
  role's OIDC session. The cart path now works, so only the over-stock case publishes to the broker.
  `pnpm --dir tests/e2e test` -> 12 passed; saga table shows the new `StockReservedFailed` and
  `Completed` rows from the run. `dotnet test MangoAspire.sln --no-build` -> 270 passed.
- `sync-agent-harness.ps1 -Check` now crashes (DirIOError, path too long) inside the other session's
  `.claude/worktrees/feat-low-stock-view/.../node_modules`: the harness scans all of `.claude/` for
  markdown. Not caused by this branch; the last completed check had 0 findings outside the worktree.
- The first e2e runs were on Duende (launch-profile override). Re-ran with
  `dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj -- --IdentityType OpenIddict`:
  `pnpm --dir tests/e2e test` -> 12 passed (29.8s). Both providers verified.
- `/code-review` (verdict approve, 1 Warning + 4 Suggestions), all applied at the user's request:
  - Warning: lazy routes had no error boundary; a failed chunk download blanked the app. Wrote the
    e2e test first (`page.route` aborts the dashboard chunk): failed on a blank page, then passed
    with `components/RouteErrorBoundary` (resets on navigation, offers a reload). New
    `common.retry` / `common.pageLoadError` keys; `common.retry` also fixes AdminProductsPage
    showing the raw key.
  - The endpoint passes the request's cancellation token to `SendAsync`.
  - e2e: a `gateway` fixture disposes its request contexts; seed accounts and the RabbitMQ
    password are read from the committed appsettings (JSONC via the TypeScript parser) instead of
    copied; non-localhost targets are refused unless `E2E_ALLOW_REMOTE=1` (checked both ways).
  - Verified: `dotnet build MangoAspire.sln` (0 errors, 108 warnings, none in changed projects),
    `dotnet test MangoAspire.sln --no-build` 270 passed, SPA lint + build, e2e typecheck,
    `pnpm --dir tests/e2e test` 13 passed (OpenIddict).
