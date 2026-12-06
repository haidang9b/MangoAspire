# Coupon limits and zero-total checkouts

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-05

## Problem
**Repro (observed).** An admin creates a coupon worth as much as the cart, or more (say `100OFF`
on a $15.99 cart). A shopper applies it and checks out.

1. `CheckoutHandler` floors the total at zero (`Math.Max(0m, subtotal - discountTotal)`) and
   publishes `CartCheckedOutEvent` with `OrderTotal = 0`.
2. The saga creates the order, reserves the stock and sends `CreatePaymentCommand`.
3. Payments' validator requires `OrderTotal > 0`. The validation error is thrown, the consumer
   dead-letters the message, and no `PaymentFailedEvent` is sent.
4. The saga stays in `StockReserved` for ever: the stock is never released and the order stays
   `Processing`. Repeating it drains a product's stock.

The same dead-letter path exists one step earlier: `ReserveProductStock` builds a dictionary over
the items, so a repeated product id throws, and its validator rejects an empty item list; either
way the saga never hears back. `ReleaseProductStock` has the same dictionary, so a release with a
repeated product id would strand stock that was reserved.

Coupons also have no expiry, no use limit and no minimum order, and the seeded codes (`10OFF` to
`40OFF`) are guessable.

**Expected.** No checkout can reach Payments with a total of zero or less; a payment or stock
command the service cannot act on is answered with a failure event, so the saga compensates; and
coupons can expire, run out, be limited per customer and require a minimum order.

Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, section 8 (BUG-COUPON-001) and
follow-up 3.

## User & outcome
- **Shoppers** see a clear refusal at checkout (coupon covers the whole order, below its minimum,
  expired, used up, already used by them) instead of an order that hangs in "Processing".
- **Admins** set an expiry date, a total use limit, a per-customer limit and a minimum order on
  `/admin/coupons`, and see how many uses each coupon has.
- **The business** stops losing stock to orders that never pay: every failed checkout releases
  what it reserved.

## Scope
### In
- ShoppingCart checkout refuses a total of zero or less, and records the coupon use through
  Coupons.API before it publishes the checkout (OQ-1, OQ-2).
- Coupons.API: `ExpiresAt`, `MaxUses`, `MaxUsesPerUser`, `MinOrderAmount` on `Coupon` (all
  optional); a `coupon_redemptions` table; an internal `POST /api/coupon-redemptions` that checks
  every rule and counts the use in one transaction; validators for the new fields; the public
  lookup hides expired coupons.
- Coupons.API gives a use back when the checkout's order is cancelled: it subscribes to
  `OrderCancelledEvent`, de-duplicated by the processed-message store (OQ-2).
- Orders.API stores the checkout's cart id on the order and puts the cart id and coupon code on
  `OrderCancelledEvent` (OQ-2).
- Payments.API declines a business-invalid `CreatePaymentCommand` (total ≤ 0, no token, no order
  id) with `PaymentFailedEvent` instead of throwing.
- Products.API: `ReserveProductStock` sums repeated product ids and declines non-positive
  quantities or an empty list with `StockReservationFailedEvent`; `ReleaseProductStock` sums
  repeated product ids (OQ-5).
- SPA `/admin/coupons`: the four new fields in the form, and min order, uses and expiry in the
  list, EN + VI (OQ-4).
- The four seeded codes become one use per customer (OQ-6).

### Out
- The saga timeout sweeper, restoring the cart on failure and the later "Completed" (REL-SAGA-002).
- Payments idempotency (REL-PAY-001).
- Auth wiring and policies on existing coupon routes (SEC-AUTH-002); a service identity for
  ShoppingCart → Coupons calls.
- Percentage discounts, per-product coupons, coupon stacking.
- Showing the minimum order or the remaining uses on the shopper's cart page; checkout is where
  the rules are enforced and explained.
- Translating Coupons.API and ShoppingCart error messages (English only, as today).
- The cart-line race that creates repeated product ids (follow-up 2); this ticket only makes the
  stock handlers cope with them.

## Constraints & assumptions
- **Shared dev database.** Every worktree's AppHost uses one Postgres volume, so the migrations add
  only nullable columns and new tables. Existing coupons read as "no limit, no expiry, no minimum".
- **One decision point per use.** ShoppingCart sends the coupon code, its cart id and the server
  subtotal; Coupons.API locks the coupon row (`SELECT … FOR UPDATE` inside the command's
  transaction), checks active, expiry, minimum order, discount < subtotal, total uses and the
  shopper's uses, then records the redemption. Two checkouts racing for the last use are
  serialised by the row lock. The redemption is unique per `(coupon, cart)`, so an HTTP retry or a
  double submit of the same cart counts once.
- **Order of writes.** The use is recorded before ShoppingCart commits the cart removal and the
  outbox row. If that commit fails, the use stays counted for that cart; a retry of the same cart
  reuses it. There is deliberately no HTTP endpoint that gives a use back: a shopper could call it
  after a completed order and use a coupon again.
- **Give-back signal.** `OrderCancelledEvent` is published by Orders.API's `CancelOrder`, which
  every compensation path ends in (stock failure, payment failure, token-less sagas), and which
  REL-SAGA-002's sweeper is expected to reuse. A saga that never created an order does not cancel
  one, so its use stays counted (see Risks in the test plan). Orders created before this change
  have no cart id; their cancellation gives nothing back, which is right because nothing was
  counted for them.
- **Identity.** The shopper is the token's `sub` (`ClaimTypes.NameIdentifier`), the same id the
  cart is keyed by, under both identity providers. ShoppingCart already forwards the shopper's
  token to Coupons.API.
- **Exposure.** `/api/coupon-redemptions` is outside the gateway's `/api/coupons/{**catch-all}`
  route, so browsers cannot reach it through the gateway; it still requires an authenticated
  caller. That hides it only where Coupons.API's own port is not reachable: docker-compose
  publishes it (7002) and Aspire exposes it on localhost. Anyone with a shopper token who reaches
  the port can count uses against random cart ids, so a coupon with `MaxUses` and no
  `MaxUsesPerUser` can be used up by one account. Accepted for this ticket; see Accepted risks and
  follow-ups.
- **Time.** `ExpiresAt` is stored in UTC (`timestamptz`); a coupon is valid while now < `ExpiresAt`.
- **Payments.** A command without a `CorrelationId` still fails validation (nobody to tell); every
  other invalid command is declined with a reason.

### Technical impact
- **Coupons.API** — entity `Coupon` (+4 nullable columns), new entity `CouponRedemption`, processed
  messages; migration `AddCouponLimits`. Slices: `CreateCoupon`, `UpdateCoupon` (discount and
  limits are the coupon's terms, one write), `GetCoupon` (hides expired), `GetCoupons` (+ uses),
  new `RedeemCoupon`, new `ReleaseCouponRedemption`. Route file `Routes/CouponRedemptionEndpoints.cs`.
  Integration handler `OrderCancelledEventHandler`. Event bus wiring in `Program.cs`; AppHost
  references RabbitMQ.
- **ShoppingCart.API** — `ICouponsApi.RedeemCouponAsync`; `CheckoutHandler` calls it instead of the
  lookup and refuses a total ≤ 0.
- **Orders.API** — `OrderHeader.CartId` (nullable) + migration `AddOrderHeaderCartId`; `CreateOrder`
  sets it; `CancelOrder` puts `CartId` and `CouponCode` on the event; `OrderCancelledEvent` leaves
  `EventBus:UnroutableEvents` because it now has a subscriber.
- **Mango.Events** — `OrderCancelledEvent` gains optional `CartId` and `CouponCode`.
- **Payments.API** — `ProcessPayment` declines instead of validating the total and order id.
- **Products.API** — `ReserveProductStock`, `ReleaseProductStock`.
- **SPA** — `types/coupon.ts`, `api/couponsApi.ts`, `AdminCouponsPage`, `CouponFormModal`, EN/VI.

## Accepted risks and follow-ups
Recorded at the lead's review triage (2026-12-05); the lead raises the first one with the user.

1. **Direct calls to the redemption endpoint (accepted risk).** Any shopper token that reaches
   Coupons.API directly (docker-compose publishes port 7002; Aspire exposes it on localhost) can
   `POST /api/coupon-redemptions` with random cart ids and use up a coupon's `MaxUses`. The shopper
   cannot be impersonated: the user id comes from the token, never the body. SEC-AUTH-002 adds
   audience validation but keeps forwarding the shopper's token, which names `coupons-api`, so it
   does not close this. **Follow-up:** a service-only policy on the redemption endpoint, with
   ShoppingCart calling under its own identity (client credentials or token exchange; SEC-AUTH-002
   OQ-2 / REFACTOR-IDP-001).
2. **Orphaned uses.** A use stays counted with no order behind it when Coupons.API counts it but
   ShoppingCart then fails (a lost response, a timeout, a failed cart save) and the shopper removes
   the coupon or empties the cart (the next cart gets a new id), or when a saga dies before
   `CreateOrder`. With a once-per-customer coupon, such as the seeded codes, the shopper loses their
   only use. **Follow-up:** a sweeper (alongside REL-SAGA-002's) that releases redemptions older than
   N minutes whose `cart_id` has no order (`order_headers.cart_id` exists since this ticket).
3. **Late give-back after a cart restore.** The give-back is keyed by (cart, coupon). REL-SAGA-002
   restores a failed checkout's cart under a **new** cart id, so a late `OrderCancelledEvent` can
   never release a newer checkout's use of the same cart. Residual risk: if a restore ever reused the
   cart id, a re-checkout before the cancellation arrives could lose that one count.
4. **Retry answers with today's discount.** A retry of an already-counted cart returns the coupon's
   current `DiscountAmount`, which an admin may have changed since the use was counted.

## Open questions
- [x] OQ-1: Refuse a coupon whose discount is at least the subtotal, add a per-coupon minimum order, or both? — owner: PO
- [x] OQ-2: When is a coupon use counted (at checkout or when the saga succeeds), and how does a failed or compensated checkout give it back? — owner: PO
- [x] OQ-3: What does the per-user limit mean? — owner: PO
- [x] OQ-4: Does the `/admin/coupons` page get the new fields in this ticket? — owner: PO
- [x] OQ-5: Is the Products stock-reservation input (follow-up 3) in scope? — owner: PO
- [x] OQ-6: What do we do about the guessable seeded codes? — owner: security lead

## Related
- Ticket: `.agent/tickets/BUG-COUPON-001/ticket.md`
- Earlier coupon work: [specs/coupon-admin/](../coupon-admin/spec.md)
- Saga: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
