# Test plan

## Coverage strategy
Handlers and validators are unit-tested with xUnit + Moq + Shouldly against EF Core InMemory, in each
service's `tests/Services/<Area>.API.Tests` project: Coupons (redeem, release, create, update,
lookups, routes), ShoppingCart (checkout), Payments (decline), Products (reserve, release summing)
and Orders (cart id on the order and on the cancellation event). The row lock that serialises
redemptions only runs on a relational provider, so its race is covered by the e2e suite, not by a
unit test. The SPA has no test runner: its AC maps to lint/build and the Playwright
suite. "Integration" below is `tests/e2e/tests/*.spec.ts`, run by the lead against the live AppHost
(`pnpm --dir tests/e2e test`); this branch only typechecks it.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |              |      x      |            |        |
| AC-4  |      x       |      x      |            |        |
| AC-5  |      x       |      x      |            |        |
| AC-6  |      x       |      x      |            |        |
| AC-7  |      x       |             |            |   x    |
| AC-8  |      x       |      x      |            |        |
| AC-9  |      x       |      x      |            |        |
| AC-10 |      x       |             |            |        |
| AC-11 |      x       |      x      |            |        |
| AC-12 |      x       |      x      |            |        |
| AC-13 |      x       |      x      |            |   x    |
| AC-14 |      x       |             |            |        |
| AC-15 |      x       |             |            |        |
| AC-16 |      x       |      x      |            |        |
| AC-17 |              |      x      |     x      |        |
| AC-18 |      x       |             |            |        |
| AC-19 |      x       |             |            |        |

## Scenarios
- Priority 1 (main flow): a checkout with a valid coupon counts one use and publishes the event; a
  100% coupon is refused at checkout; a zero-total payment command is declined and the saga
  releases the stock.
- Priority 2 (validation): expiry, minimum order, total cap, per-customer cap; admin validators for
  the four new fields; the minimum must exceed the discount.
- Priority 3 (unhappy / edge): the same cart redeemed twice counts once; a given-back cart is
  counted again; a cancellation event without a cart id or code does nothing; a duplicate
  cancellation event does nothing; repeated product ids in reserve and release; non-positive or no
  items; anonymous redemption call; redemption not exposed by the gateway.
- Priority 4 (UI): new form fields and list columns on `/admin/coupons`, "Expired" status, EN + VI.

Manual checks for the lead (running stack):
- AC-7: start the AppHost on a database that master already migrated; the Coupons and Orders
  services start, and the seeded and existing coupons still apply.
- AC-13 (the e2e test "a checkout whose saga fails gives the coupon use back" covers the stock
  failure path): optionally set `PaymentOptions__PaymentSucceeded=false` on `payments-api`, check out
  with a coupon that has `maxUsesPerUser = 1`; after the saga fails, the admin list shows 0 uses and
  the same shopper can use the coupon again.

## Risks
- The redemption row lock (`SELECT … FOR UPDATE`) cannot run on EF InMemory; two checkouts racing for
  the last use are covered by the e2e test "two shoppers racing for the last use" only.
- **Accepted risk:** `/api/coupon-redemptions` is hidden only by the gateway. Where Coupons.API's
  port is reachable (docker-compose publishes 7002; Aspire on localhost), any shopper token can count
  uses against random cart ids and use up a coupon that has `MaxUses` but no `MaxUsesPerUser`. The
  shopper id cannot be spoofed (unit test `MapCouponRedemptionEndpoints_When_BodyNamesAnotherUser_Then_CountsTheUseForTheTokenSubject`).
  SEC-AUTH-002's audience validation does not close it, since the forwarded shopper token names
  `coupons-api`. Follow-up in spec.md (Accepted risks and follow-ups): a service-only policy.
- `ReleaseCouponRedemption` failing (for example the database is down) dead-letters the
  `OrderCancelledEvent` on the first exception; the use stays counted until an operator replays it
  from `coupons.queue.dlx`.
- `ReleaseProductStock` runs `ExecuteUpdate`, which EF InMemory cannot run; only its summing helper
  is unit-tested.
- A saga that fails before Orders creates the order (for example `CreateOrder`'s validator throws
  and the command is dead-lettered) never publishes `OrderCancelledEvent`, so its use stays counted;
  with a one-use-per-customer coupon (the seeded codes) the shopper loses that use. REL-SAGA-002's
  sweeper and failure event are the place to give it back too.
- **Orphaned uses:** a use counted for a checkout that ShoppingCart then fails to finish (a lost
  response, a timeout, a failed cart save) is reused only if the same cart checks out again. If the
  shopper removes the coupon or empties the cart (the next cart gets a new id), it stays counted for
  good. Follow-up in spec.md: a sweeper that releases redemptions with no order for their cart.
- A retry of an already-counted cart answers with the coupon's **current** `DiscountAmount`, which an
  admin may have changed since the use was counted.
- The give-back is asynchronous: for a few seconds after a failed saga, a once-per-customer shopper
  with a new cart is told "already used".
- The e2e suite needs the Aspire stack and creates `E2E…` coupons and real orders each run. The
  give-back test sets a product's stock to 0 for a moment and restores it in `finally`.
