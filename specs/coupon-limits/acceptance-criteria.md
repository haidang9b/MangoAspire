# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks.

- [ ] AC-1: Given a cart without a coupon whose subtotal is zero, when the shopper checks out
  (`POST /api/carts/checkout`), then it is refused with 400 ("The order total must be greater than
  zero."), the cart is kept and no `CartCheckedOutEvent` is written.
- [ ] AC-2: Given a `CreatePaymentCommand` with an order total of zero or less, no payment token, or
  an empty order id, when Payments.API handles it, then it publishes `PaymentFailedEvent` with a
  reason naming the problem, logs no charge and returns without throwing, so the message is
  acknowledged rather than dead-lettered.
- [ ] AC-3: Given a checkout whose `CreatePaymentCommand` carries a zero total (sent straight to the
  broker, past the cart), when the saga runs, then it ends `PaymentFailed`, the order is cancelled
  and the product's stock returns to its value before the checkout.
- [ ] AC-4: Given a coupon whose `ExpiresAt` has passed, when anyone looks it up by code, then the
  payload is null (so the cart refuses to apply it); and when a cart that already holds it checks
  out, then checkout is refused with 400 ("has expired") and nothing is counted or published.
- [ ] AC-5: Given a coupon with `MaxUses` = N and N uses counted, when any shopper checks out with
  it, then checkout is refused with 400 ("fully redeemed"), no use is counted and no
  `CartCheckedOutEvent` is written. A coupon without `MaxUses` has no total limit. (OQ-2)
- [ ] AC-6: Given an admin, when they create or update a coupon with `minOrderAmount`, `expiresAt`,
  `maxUses` and `maxUsesPerUser` (each optional), then the values are saved and `GET /api/coupons`
  returns them with each coupon's number of counted uses; `maxUses` or `maxUsesPerUser` below 1, or
  `maxUsesPerUser` above `maxUses`, is refused with 400.
- [ ] AC-7: Given the `coupondb` and `orderdb` databases at master, when this branch's migrations run,
  then they only add nullable columns and new tables, and every existing coupon keeps working with
  no expiry, no minimum and no use limit.
- [ ] AC-8: Given `POST /api/coupon-redemptions`, when it is called without a token, then it answers
  401; and when it is called through the gateway, then the gateway has no route for it (404).
- [ ] AC-9: Given a cart holding a coupon whose discount is at least the cart subtotal (a "100%"
  coupon), when the shopper checks out, then it is refused with 400 ("covers the whole order"),
  the cart is kept, no use is counted and no `CartCheckedOutEvent` is written. (OQ-1)
- [ ] AC-10: Given a coupon with a `MinOrderAmount` of M, when a cart whose subtotal is below M checks
  out with it, then it is refused with 400 ("needs an order of at least"); and when the subtotal is at
  least M, then checkout succeeds. (OQ-1)
- [ ] AC-11: Given an admin creating or updating a coupon, when `minOrderAmount` is set to a value not
  greater than the discount, or with more than 2 decimal places, then it is refused with 400. (OQ-1)
- [ ] AC-12: Given a checkout with a valid coupon, when it succeeds, then exactly one use is counted
  for that shopper and cart before the checkout event is written; and when the same cart's
  redemption is sent again (an HTTP retry or a double submit), then it is still counted once. (OQ-2)
- [ ] AC-13: Given a counted use whose checkout's order is cancelled, when Coupons.API receives the
  `OrderCancelledEvent` carrying that cart id and coupon code, then the use is given back and no
  longer counts toward any limit; the same event delivered again changes nothing; and an event
  without a cart id or coupon code changes nothing. (OQ-2)
- [ ] AC-14: Given an order created from a `CartCheckedOutEvent`, when the saga cancels it, then
  Orders.API stores the event's cart id on the order and the `OrderCancelledEvent` it publishes
  carries that cart id and the order's coupon code. (OQ-2)
- [ ] AC-15: Given a cart whose coupon use was given back, when the same cart checks out again with
  that coupon, then the use is counted again, subject to the limits. (OQ-2)
- [ ] AC-16: Given a coupon with `MaxUsesPerUser` = M and a shopper with M counted uses, when that
  shopper checks out with it, then checkout is refused with 400 ("already used"); another shopper
  can still use it; and a coupon without `MaxUsesPerUser` has no per-shopper limit. (OQ-3)
- [ ] AC-17: Given an admin on `/admin/coupons`, when they create or edit a coupon, then the form
  offers minimum order, expiry date, maximum uses and maximum uses per customer, keeps the saved
  values when editing, and catches the AC-6 and AC-11 mistakes before sending; the list shows
  minimum order, uses (used of maximum) and expiry, and an expired coupon reads "Expired"; all in EN
  and VI. (OQ-4)
- [ ] AC-18: Given a `ReserveProductStockCommand` listing the same product twice, when Products.API
  handles it, then the summed quantity is reserved once; given a quantity of zero or less, or no
  items, then it publishes `StockReservationFailedEvent` without throwing; and given a
  `ReleaseProductStockCommand` listing the same product twice, then the summed quantity is
  released. (OQ-5)
- [ ] AC-19: Given the seeded coupons `10OFF`, `20OFF`, `30OFF` and `40OFF`, when this branch's
  migration runs, then each allows one use per customer, and their discount and active flag are
  unchanged. (OQ-6)

## Non-functional
- [ ] Security: no new endpoint reachable through the gateway; the redemption endpoint requires an
  authenticated caller and takes the shopper from the token, never from the body.
- [ ] Build: no new compiler warnings against the baseline (107); `dotnet format --verify-no-changes`
  clean; `pnpm --dir src/UI/mango-ui lint` and `build` clean.

## Out of scope (reminder)
- Saga timeout sweeper, cart restore on failure, later "Completed" (REL-SAGA-002); Payments
  idempotency (REL-PAY-001); auth policies on existing coupon routes and service identity
  (SEC-AUTH-002); percentage discounts; showing limits on the shopper's cart page.
