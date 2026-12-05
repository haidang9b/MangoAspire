---
id: BUG-COUPON-001
kind: bug
status: in_progress
priority: high
createdUtc: 2026-12-05T09:00:00Z
updatedUtc: 2026-12-05T09:00:00Z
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
- [ ] **Step 2 — Fix**
  - [ ] Implement the fix in the affected slice(s)
  - [ ] Add or update a regression test that fails before the fix and passes after
- [ ] **Step 3 — Verification and quality**
  - [ ] Affected `dotnet test` / `pnpm lint`+`build` passing
  - [ ] Zero compiler warnings (fix-warnings)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` with the fix, if applicable
  - [ ] Conventional commit created
  - [ ] Promote the root cause below to `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `fix/BUG-COUPON-001-coupon-limits` (worktree `.claude/worktrees/agent-acebbea8d7e330f3e`, from master `2237ea0`)
- Commits:
- PRs:
- Files: `src/Services/Coupons.API/`, `src/Services/ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs`,
  `src/Services/ShoppingCart.API/Services/ICouponsApi.cs`, `src/Services/Orders.API/Features/Orders/{CreateOrder,CancelOrder}.cs`,
  `src/Shared/Mango.Events/Orders/OrderEvents.cs`, `src/Services/Payments.API/Features/ProcessPayment.cs`,
  `src/Services/Products.API/Features/Products/{ReserveProductStock,ReleaseProductStock}.cs`,
  `src/Mango.AppHost/AppHost.cs`, `src/UI/mango-ui/src/pages/AdminCouponsPage/`
- Docs: `specs/coupon-limits/`
- Memory:

## Decisions

## Gotchas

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
