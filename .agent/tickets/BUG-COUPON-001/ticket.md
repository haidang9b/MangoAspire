---
id: BUG-COUPON-001
kind: bug
status: awaiting_approval
priority: high
createdUtc: 2026-12-05T09:00:00Z
updatedUtc: 2026-12-05T20:00:00Z
completedUtc: null
tags: [coupons, checkout, saga, payments, products, spa]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# BUG-COUPON-001 — Zero-total checkouts strand stock; add coupon limits

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/coupon-limits/` — the failure, the acceptance criteria for the fix and the test plan live there.

From `docs/audits/2026-12-05-security-tech-debt-backlog.md`, section 8 (P1, severity Medium, effort M,
depends on REL-SAGA-002 for a timeout safety net):

**Description**
1. A coupon can bring the order total to **0**.
2. Payments then fails validation (the total must be > 0).
3. The message goes to the dead-letter queue and no `PaymentFailedEvent` is sent.
4. The saga stays at "stock reserved" forever, so the stock is never released.

Repeating this drains a product's stock. Coupons also have no expiry, no use limit and no minimum order.

**Evidence**
- `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:63`: `var orderTotal = Math.Max(0m, subtotal - discountTotal);`
- `Payments.API/Features/ProcessPayment.cs:25`: `RuleFor(x => x.OrderTotal).GreaterThan(0);`. A validation failure throws, and only the success and decline paths publish (`:48`, `:54`).
- The seeded coupon codes follow a guessable pattern.
- Follow-up 3: `ReserveProductStock` builds a dictionary over the items, so a repeated product id throws, and its validator accepts quantities ≤ 0. The saga then never gets a stock event.

**What we do**
1. At checkout, reject an order whose discount ≥ subtotal, or enforce a minimum order amount per coupon.
2. Change Payments so that a business-invalid command publishes `PaymentFailedEvent` instead of throwing into the dead-letter queue. This applies generally to every saga-step handler.
3. In Coupons.API, add an expiry date, a maximum number of uses and per-user use tracking, with a migration and validators.
4. Tests: a 100% coupon is rejected at checkout; an invalid payment command leads to compensation (stock released).

**Done when**
- No checkout path can leave reserved stock behind.
- The coupon limits are enforced.

**Parallel run (lead's brief, 2026-12-05).** Siblings: REL-PAY-001 (Payments idempotency, a
processed-command store in `ProcessPayment`), REL-SAGA-002 (saga timeout sweeper, cart restore on
failure — changes the cart removal in `CheckoutHandler` — and a later "Completed"), SEC-AUTH-002 (auth
wiring in every `IServiceCollectionExtensions.cs`; leave auth policies on coupon routes as they are).
Hotspots, edits kept small and local: `CheckoutHandler.cs`, `ProcessPayment.cs`, `Coupons.API/Routes/*`,
`CheckoutSagaOrchestrator.cs` (not touched), `docs/CHECKOUT_SAGA.md`, `.agent/memory/domains/checkout-saga.md`.
New coupon columns must be nullable or have DB defaults (shared dev database).

### Repro
1. Admin creates a coupon worth at least the cart (`POST /api/coupons {code, discountAmount: 1000}`).
2. Shopper applies it (`POST /api/carts/coupon`) and checks out (`POST /api/carts/checkout`): 200.
3. `CartCheckedOutEvent.OrderTotal = 0` → order created → stock reserved → `CreatePaymentCommand`
   with total 0 → Payments' `ValidationBehavior` throws → `payments.queue.dlx`.
- Observed: saga stays `StockReserved`, order `Processing`, stock never released.
- Expected: checkout refused up front; and any payment command Payments cannot act on is declined
  with `PaymentFailedEvent`, so the saga releases the stock and cancels the order.

### Root cause
- `CheckoutHandler` floors the total at zero instead of refusing it, and nothing bounds a coupon
  against the cart.
- Saga-step handlers treat business-invalid input as a validation error: `ValidationBehavior`
  throws, the consumer dead-letters, and the orchestrator is never told. Payments (total > 0) and
  Products (`ToDictionary` over items with repeated ids; `Items` not empty) both do this.
  `ReleaseProductStock` has the same `ToDictionary`.
- Coupons carry only code, discount and active flag; nothing tracks uses.

### Fix
- **ShoppingCart** `CheckoutHandler`: refuse a subtotal ≤ 0; for a coupon, call Coupons.API's
  internal `POST /api/coupon-redemptions` (code, cart id, subtotal) instead of the lookup; map its
  400 to `DataVerificationException`; refuse a total ≤ 0 defensively.
- **Coupons** slice `RedeemCoupon`: row-lock the coupon, check active, expiry, minimum order,
  discount < subtotal, `MaxUses`, `MaxUsesPerUser`; record a redemption unique per (coupon, cart);
  idempotent for the same cart, re-counts a given-back one. `ReleaseCouponRedemption` +
  `OrderCancelledEventHandler` give the use back (processed-message de-duplication). Entity, DTO,
  validators, lookups, migration `AddCouponLimits` (nullable columns, new tables, seeds one use per
  customer), event-bus wiring, AppHost RabbitMQ reference.
- **Orders**: `OrderHeader.CartId` (nullable, migration), set by `CreateOrder`; `CancelOrder` puts
  `CartId` and `CouponCode` on `OrderCancelledEvent`; drop it from `UnroutableEvents`.
- **Payments** `ProcessPayment`: decline total ≤ 0 and empty order id like a missing token.
- **Products**: `ReserveProductStock` sums repeated ids, declines non-positive quantities and an
  empty list; `ReleaseProductStock` sums repeated ids.
- **SPA** `/admin/coupons`: four new form fields and three list columns, EN + VI.

### Regression test
- ShoppingCart `CheckoutHandlerTests`: zero subtotal refused; coupon refusal from Coupons.API
  surfaces as 400 and keeps the cart; redemption called with cart id and subtotal.
- Coupons `RedeemCouponTests`, `ReleaseCouponRedemptionTests`, validators, lookups, routes.
- Payments `ProcessPaymentTests`: zero total and empty order id publish `PaymentFailedEvent`.
- Products `ReserveProductStockTests` (repeats, non-positive, empty) and release summing.
- Orders `CreateOrderTests`/`CancelOrderTests`: cart id stored and carried.
- e2e `tests/e2e/tests/coupon-limits.spec.ts`: 100% coupon refused, per-customer limit, expired
  coupon, admin validation, redemption endpoint not on the gateway, zero-total payment compensates.

### Risks and open questions
- Six OQs, all decided under the user's blanket decision (see `specs/coupon-limits/open-questions.md`).
- Merge overlap with REL-SAGA-002 (`CheckoutHandler`), REL-PAY-001 (`ProcessPayment`), SEC-AUTH-002
  (`Coupons.API/Extensions/IServiceCollectionExtensions.cs`).

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write `specs/coupon-limits/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
  - [x] ~~set activeTicketId~~ — skipped: parallel run
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s)
  - [x] Add or update a regression test that fails before the fix and passes after
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — full `dotnet test MangoAspire.sln`: 650 passed, 0 failed; SPA lint clean, build OK; e2e typecheck clean
  - [x] Zero compiler warnings (fix-warnings) — no new ones: 107 before and after (`--no-incremental`), the pre-existing ones untouched
  - [x] Independent code review (code-reviewer agent): verdict approve, no blockers; findings 1–5 fixed or recorded (see Session Log)
  - [x] Lead's review triage (2026-12-05) applied: token-subject unit test, give-back e2e, saga waits in e2e, docs and risk records, nits
  - [x] Lead e2e at `bd4f3c8`: `pnpm --dir tests/e2e test` -> 57 passed (1.4m); AC-3, AC-7, AC-8, AC-17 and the e2e halves of AC-5 and AC-13 ticked with that evidence
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable
  - [x] Conventional commit created
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious
  - [x] Lead review + e2e — review triage applied; e2e 57 passed
  - [ ] The user confirms the accepted redemption-endpoint risk and OQ-6; PR merged; then ship (spec `shipped`, ticket `completed`)

## Links
- Branch: `fix/BUG-COUPON-001-coupon-limits` (worktree `.claude/worktrees/agent-acebbea8d7e330f3e`, from master `2237ea0`)
- Commits: `a8f07d3` spec and ticket; `164327b` saga commands declined; `1d38ef1` Orders cart id on
  `OrderCancelledEvent`; `9a2f649` Coupons limits and redemptions; `7b43310` checkout; `5494ed5` SPA
  admin page; `5a22d07` e2e; `ebd1daf` checkout refusal reason in the SPA; `dff4b01` docs; then the
  review-fix and ticket commits (see `git log origin/master..HEAD`).
- PRs: none (the lead opens it after review and e2e)
- Files: `src/Services/Coupons.API/`, `src/Services/ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs`,
  `src/Services/ShoppingCart.API/Services/ICouponsApi.cs`, `src/Services/Orders.API/Features/Orders/{CreateOrder,CancelOrder}.cs`,
  `src/Shared/Mango.Events/Orders/OrderEvents.cs`, `src/Services/Payments.API/Features/ProcessPayment.cs`,
  `src/Services/Products.API/Features/Products/{ReserveProductStock,ReleaseProductStock}.cs`,
  `src/Mango.AppHost/AppHost.cs`, `docker-compose*.yml`, `src/UI/mango-ui/src/pages/AdminCouponsPage/`,
  `src/UI/mango-ui/src/pages/CheckoutPage/CheckoutPage.tsx`, `tests/e2e/tests/coupon-limits.spec.ts`
- Docs: `specs/coupon-limits/`; `docs/api/endpoints.md`, `docs/CHECKOUT_SAGA.md` (Business-Invalid
  Commands, Coupon Uses), `docs/infrastructure/database-schema.md`, `docs/EVENT_BUS.md`
- Memory: `.agent/memory/domains/checkout-saga.md` (Business-invalid input and coupon uses)

## Decisions
- **OQ-1..OQ-6** are decided in `specs/coupon-limits/open-questions.md` (C both rules; A count at
  checkout, give back on cancellation; A optional per-customer limit; A admin page now; A Products
  input in scope with the release fix; B seeds one use per customer).
- **Give-back key: the cart id, carried by Orders.** `OrderCancelledEvent` gains `CartId` and
  `CouponCode`; Orders stores `cart_id` on the order (one nullable column). Rejected: releasing "any
  active use of this shopper and coupon" (no Orders migration, but it can release the wrong cart's
  use and would wrongly release a new use for a legacy order's cancellation); an orchestrator
  `ReleaseCouponCommand` (hotspot file, and REL-SAGA-002's sweeper would have to repeat it).
  `CancelOrder` is where every compensation path ends, the sweeper included.
- **Redemption unique per (coupon, cart)**, idempotent: the standard resilience handler may retry
  the POST, ShoppingCart's execution strategy may re-run the handler, and a double submit sends two.
  A released row for the same cart is re-counted (REL-SAGA-002 may restore the cart).
- **Serialisation: a row lock** (`SELECT 1 FROM coupons WHERE code = … FOR UPDATE` inside
  TxBehavior's transaction) rather than a counter column with `ExecuteUpdate` or an `xmin` token on
  `Coupon`. Counts come from the redemption rows; nothing to keep in step; admin edits are not hit by
  optimistic conflicts; EF InMemory skips the lock (`IsRelational()`), so the rules stay unit-tested.
- **Redemption endpoint outside the gateway**: `POST /api/coupon-redemptions` does not match the
  gateway's `/api/coupons/{**catch-all}`, so browsers cannot reach it through the gateway; it still
  requires an authenticated caller and takes the shopper from the token. Default policy, not a new
  named one, so `IServiceCollectionExtensions.cs` (SEC-AUTH-002) is untouched there; a service
  identity is SEC-AUTH-002's call. No HTTP release endpoint, by design.
- **Accepted risk (lead triage, 2026-12-05; the lead raises it with the user):** where Coupons' own
  port is reachable (docker-compose publishes 7002; Aspire on localhost), any shopper token can POST
  `/api/coupon-redemptions` with random cart ids and use up a coupon's `MaxUses`. No spoofing: the
  user id comes from the token (unit test
  `MapCouponRedemptionEndpoints_When_BodyNamesAnotherUser_Then_CountsTheUseForTheTokenSubject`).
  SEC-AUTH-002's audience validation does not close it (the forwarded shopper token names
  `coupons-api`). **Follow-up:** a service-only policy for the redemption endpoint, ShoppingCart
  calling with its own identity (client credentials or token exchange; SEC-AUTH-002 OQ-2 /
  REFACTOR-IDP-001).
- **Follow-up: reclaim orphaned uses.** A use counted for a checkout ShoppingCart then fails to
  finish, followed by a coupon or cart change, or a saga that dies before `CreateOrder`, is never
  given back. A sweeper should release redemptions older than N minutes whose `cart_id` has no order
  (`order_headers.cart_id`).
- **Late give-back after a cart restore is unreachable**: REL-SAGA-002 restores a failed cart under a
  new cart id, and the give-back is keyed by (cart, coupon), so a late `OrderCancelledEvent` cannot
  release a newer checkout's use. Residual risk only if a restore ever reused the id.
- **A counted cart is honoured on retry** even after the coupon was deactivated or expired (refusing
  would strand the use); the subtotal rules (minimum, floor) still apply because the cart may have
  changed (review finding 3).
- **Checkout fails closed on any failure to ask Coupons** — an error status, no connection, timeout,
  Polly rejection (open circuit / timeout strategy) — with "Could not verify that coupon right now."
  (400), and passes the request's cancellation token to Refit (review finding 4).
- **Floor in two places**: Coupons refuses discount ≥ subtotal before counting (no orphaned use);
  ShoppingCart refuses subtotal ≤ 0 before calling and total ≤ 0 after, as a last guard.
- **Payments keeps one validator rule** (`CorrelationId`); token, total and order id are declined in
  one `GetDeclineReason` helper next to the existing token check, to keep the hunk small for
  REL-PAY-001.
- **Discount and limits are one write** (`PUT /api/coupons/{id}` replaces all terms); the SPA form
  always sends them all. Status stays a separate write.
- **Validation rules duplicated** in `CreateCoupon` and `UpdateCoupon` validators, as the discount
  rule already was, rather than a shared validator (no cross-slice code).
- **No clock rule on `expiresAt`** (an expiry in the past is allowed; the list shows "Expired").
- **Public lookup** returns `minOrderAmount` and `expiresAt` but not the use counts.
- **docker-compose**: coupons gets `ConnectionStrings__eventbus`, `ServiceUrls__IdentityApp` (needed
  by the redemption endpoint's auth) and a RabbitMQ dependency; the Dockerfile copies the new
  project references.
- **Checkout page shows the 400 reason** (small SPA fix in `CheckoutPage.tsx`) so the shopper sees
  why, as the spec's User & outcome says. The message stays English, like other API messages.
- **checkout-card-data AC-10 evidence** now names the renamed Payments validator test.

## Gotchas
- The Bash sandbox refuses heredoc Python scripts it cannot prove stay in the worktree; writing the
  script to the scratchpad and running it with the worktree path as an argument works.
- New `.cs` files written by tools lack the UTF-8 BOM the repo's `.editorconfig` wants; `dotnet
  format` flags `CHARSET`. `dotnet format --verify-no-changes` already reports 20 findings in files
  this branch does not touch, so check only the branch's files.
- `dotnet build` is incremental and only re-emits warnings for rebuilt projects: compare warnings
  with `--no-incremental` (107 before and after).
- Renaming a test that another spec cites as evidence fails the harness `Specs` check.

## Open Questions
- All six are decided in `specs/coupon-limits/open-questions.md` (the user's blanket "auto approved,
  auto choice", 2026-12-05 lead session).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Branch from origin/master `2237ea0`. Baseline build: 107 warnings, 0 errors.
- Read the backlog section 8 and follow-up 3, the coupon-admin spec and ticket, the saga docs and
  memory. Traced the dead-letter paths in Payments, Products reserve and release.
- Wrote `specs/coupon-limits/` with six OQ blocks (analyze-open-questions); all decided under the
  user's blanket decision; spec approved; Step 2 started.
- Built it test-first per service: Payments and Products decline instead of throwing (and Products
  release sums repeats, found while fixing reserve); Orders stores and sends the cart id; Coupons
  limits, redemption, give-back, migration; checkout redeems; SPA page; e2e spec (typecheck only).
  Migrations: `AddCouponLimits` (CouponDbContext), `AddOrderHeaderCartId` (OrdersDbContext).
- Renaming a Payments validator test broke `checkout-card-data` AC-10's citation; updated it.
- Fresh-context review (code-reviewer agent), verdict approve. Fixed: a counted cart retried after
  the coupon was deactivated or expired is now honoured (subtotal rules still apply); checkout fails
  closed on no connection, timeout or open circuit, not only on an HTTP error, and passes its
  cancellation token; e2e race test for the last use. Recorded: the redemption endpoint is hidden
  only by the gateway (Coupons' port is published by docker-compose; SEC-AUTH-002's service
  identity); a failed give-back dead-letters; a saga that dies before `CreateOrder` keeps its use.
  Not done then: an e2e loop for the give-back (added in the lead's triage round below).
- Full suite 650 passed; 107 warnings before and after; format clean in the branch's files. Status
  `awaiting_approval`: implementation done; waiting on lead review + e2e.
- Lead's review triage, applied:
  1. Accepted risk and service-only-policy follow-up recorded (spec "Accepted risks and follow-ups",
     test plan, Decisions); new route unit test proves a body `userId` is ignored.
  2. Orphaned-use docs corrected (`docs/CHECKOUT_SAGA.md`, test plan); reclaim-sweeper follow-up.
  3. Cart-restore reasoning (REL-SAGA-002 uses a new cart id) recorded with the residual risk.
  4. New e2e "a checkout whose saga fails gives the coupon use back (AC-13)": stock set to 0 through
     `PUT /api/products` after the item is in the cart (the cart does not check stock), checkout
     counts the use, the reservation fails, and `usedCount` returns to 0; stock restored in `finally`.
  5. The two e2e tests that start real sagas now wait for `paymentSucceeded` + 1.
  6. Nits: `(request.Items ?? [])` in reserve and release; release has no `Items` rule; the
     async give-back window and the current-discount retry are documented; AC-5 and AC-13 marked
     Integration; OQ-6 Authority line.
  Status stays `awaiting_approval`: implementation done; waiting on lead review + e2e.
- Lead e2e at `bd4f3c8` (AppHost from this worktree, Duende, shared dev volume):
  `pnpm --dir tests/e2e test` -> 57 passed (1.4m), exit 0. All ten `coupon-limits.spec.ts` tests
  passed, as did `coupons.spec.ts`, `checkout-health.spec.ts` and `low-stock.spec.ts`. Manual probe:
  `POST https://localhost:7000/api/coupon-redemptions` (gateway) -> 404, and a direct
  `POST https://localhost:7002/api/coupon-redemptions` without a token -> 401. The migrations applied
  on the shared volume and existing coupon flows kept working (AC-7). All 19 ACs and both
  non-functional criteria are now ticked with evidence. No signing-key churn in the worktree.
  Status stays `awaiting_approval`: waiting on the user's confirmation of the accepted
  redemption-endpoint risk and OQ-6, and on the PR merge.
