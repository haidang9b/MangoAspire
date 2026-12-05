# Stock concurrency and one cart per user

**Status:** in-review
**Owner:** Dang Phan
**Last updated:** 2026-12-05

> Written after implementation from the ticket's Plan, Decisions and verification evidence; the acceptance criteria record the behaviour as built.

## Problem

`Product` had no concurrency token, and `TxBehavior` runs every command in a READ COMMITTED
transaction. Every read-modify-write of a product's stock could therefore lose an update:

- **Oversell.** Two checkouts reach `ReserveProductStock` for the last unit at the same moment.
  Both read stock 1, both pass the stock check, both write 0 and both publish `StockReservedEvent`.
  Two orders exist for one unit.
- **Admin edits overwrite reservations.** An admin opens the product form, a checkout reserves
  stock, and the admin saves. The form writes back the stock it was opened with, silently undoing
  the reservation. A delete racing a reservation failed with a 500.
- **Lost releases.** Compensating releases (`ReleaseProductStock`) were the same read-modify-write
  and could overwrite each other or a reservation.
- **Duplicate carts.** A user with no cart sends two add-to-cart requests at once. Both
  `UpsertCart` handlers find no `cart_headers` row and both insert one. Later reads pick one cart
  arbitrarily, so items seem to vanish.
- **Slow user lookups.** `cart_headers.user_id` and `order_headers.user_id` had no index, so every
  by-user cart and order query scanned the table.

Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md` §7 (P1, severity High).

## User & outcome

- **Shoppers.** When two people buy the last unit, exactly one reservation succeeds. The other
  checkout gets `StockReservationFailedEvent`, which the saga already handles by cancelling that
  order, instead of both getting an order for one unit. Many buyers at once never drive stock below
  zero. Adding items from two tabs, or with a fast double click, before a cart exists leaves one
  cart holding every item.
- **Admins.** Saving a product form that is out of date (stock was reserved or released since it
  was opened) is refused with "This product changed since you opened it. Reload it and try
  again." instead of overwriting the reservation. Deleting a product that changed during the
  request answers 400 instead of 500. Mango.Web's admin form, which sends no version, saves as
  before.
- **Operators.** Cart and order lookups by user have an index. Existing duplicate carts are merged
  into one per user when the migration runs, without losing lines.

## Scope

### In
- **Products.API**
  - `Product.Version` (`uint`, `IsRowVersion()`), mapped by Npgsql to the `xmin` system column, so
    every tracked `UPDATE`/`DELETE` of a product carries `WHERE xmin = @original`.
  - `ReserveProductStock`: on a conflict, wait a short jittered delay, re-read, re-check and
    re-apply, up to 5 attempts. Still conflicting → publish the existing
    `StockReservationFailedEvent`. Tracked products are detached at the start of every attempt.
    Since the master merge, events go through REL-OUTBOX-001's outbox: the stock change is saved
    first, and only then is `StockReservedEvent` built, enqueued and saved, in the same
    `TxBehavior` transaction. A conflicting attempt leaves no outbox row, and each run writes
    exactly one event. Each attempt's stock save runs after an explicit savepoint that a conflict
    rolls back, so a multi-product reservation never re-reads its own uncommitted decrement.
  - `ReleaseProductStock`: one atomic `ExecuteUpdateAsync` per product
    (`available_stock = available_stock + n`), in product-id order.
  - `ProductDto.Version` returned by `GetProducts` and `GetProductById`. `UpdateProduct` takes an
    optional `Version` and refuses a stale one with `DataVerificationException`.
  - `DeleteProduct` maps a concurrency conflict to `DataVerificationException`.
  - Migration `20261204174616_AddProductRowVersion` (model only, no SQL).
- **ShoppingCart.API**
  - Unique index `ix_cart_headers_user_id`.
  - Migration `20261204172822_AddUniqueCartUserIndex`, which merges existing duplicate carts before
    building the index.
  - `UpsertCart` recovers from a unique violation on that index (a concurrent first add) by adding
    the line to the cart that won.
- **Orders.API:** non-unique index `ix_order_headers_user_id` (migration
  `20261204172944_AddOrderHeaderUserIdIndex`).
- **SPA:** `Product.version` and `UpdateProductRequest.version`; `ProductFormModal` sends the
  version of the product the form was opened with.

### Out
- Saga-state concurrency (REL-SAGA-001).
- An atomic conditional decrement for reservations
  (`UPDATE … SET available_stock = available_stock - n WHERE … AND available_stock >= n`).
- Duplicate lines inside an existing cart when the same product is added concurrently
  (`UpsertCart.AddOrIncrementLineAsync`).
- Any SPA change to show the API's stale-form message. Since the master merge, SEC-XSS-001's
  `catch` in the product form shows the API's `errorMessage`, so the stale-form message reaches
  the admin with no change here (AC-17).
- Sending `version` from Mango.Web's admin form.
- A 409 status or any change to `GlobalExceptionHandler`.
- `IdentifiedBehavior` fixes (processed-message record outside the transaction; the
  `InvalidCastException` on a redelivered command): done on master by REL-OUTBOX-001.
- Publishing `StockReservedEvent` only after commit: done on master by REL-OUTBOX-001; this PR
  only adapts the reservation's retry loop to it.
- Reversing the cart merge: `Down` drops the index only.

## Constraints & assumptions
- **Row version is `xmin`.** Npgsql maps a `uint` row version to the `xmin` system column, so no
  physical column is added and the products migration emits no DDL. Debezium captures the
  `products` table, so its CDC payload must not change; it does not.
- **READ COMMITTED.** A conflicting `UPDATE … WHERE xmin = @old` waits for the other writer, then
  matches no row: EF raises `DbUpdateConcurrencyException`. Postgres raises no serialization error,
  so the transaction stays usable for the retry.
- **Reservation stays optimistic** (lead's decision). Every write to the row, releases included,
  moves `xmin`. 5 attempts with a 10–30 ms × attempt jittered wait. Running out publishes
  `StockReservationFailedEvent` and returns a failure result rather than throwing: a throw would
  dead-letter the command and the saga would never hear.
- **Release cannot conflict.** It is an atomic increment, so it has no retry. It runs at once
  inside `TxBehavior`'s transaction and still moves `xmin`, so stale reservations and admin edits
  still detect it.
- **Business errors** are `DataVerificationException`. `GlobalExceptionHandler` answers them with
  HTTP 400 and a `ResultModel<string>` body (`isError: true`, `errorMessage`).
- **`version` is optional** on `PUT /api/products`. Without it, the update compares against the
  version read within the same request, as before.
- **Migration lock.** `AddUniqueCartUserIndex` takes `SHARE ROW EXCLUSIVE` on `cart_headers` and
  `cart_details` for its transaction: cart writes wait during the deploy; reads continue.
- **Cart merge rule.** Per user it keeps the cart with a coupon, then the one with most lines, then
  the lowest id. It moves the others' lines into it, sums counts per product (capped at
  `UpsertCart.MaxLineQuantity` = 100), then deletes the empty headers. A coupon on a non-kept header
  is lost only when two duplicates hold different coupons.
- **Test limits.** EF InMemory never changes `xmin`, ignores unique indexes and cannot run
  `ExecuteUpdateAsync`. Handler tests simulate conflicts with a `SaveChangesInterceptor`. Release,
  the cart migration and the real races were proven against PostgreSQL with a scratch harness
  (ticket Session Log), not by committed tests. After the master merges a rebuilt scratch harness
  re-ran them against the merged code (outbox and in-transaction `IdentifiedBehavior` in the loop),
  plus a two-product conflict and the migration order on a database at master.
- **Savepoint per stock save.** In `TxBehavior`'s READ COMMITTED transaction, one product's `UPDATE`
  can match while another's `xmin` check misses. The handler rolls back to its own savepoint
  (`reserve_product_stock`) on a conflict instead of relying on EF's automatic savepoint, so the
  retry reads committed stock and holds no row locks while it waits.
- **Savepoint before a first cart.** The unique violation of a concurrent first add-to-cart aborts
  the Postgres transaction. `UpsertCart` rolls back to its own savepoint (`upsert_cart_first_cart`)
  before recovering, so the recovery does not depend on EF's automatic savepoint either.
- **Migration order.** This PR's three migrations keep their ids, which sort before master's
  `20261204181457/181500/181508` outbox migrations. EF applies every migration whose id is not in
  `__EFMigrationsHistory`, in id order, so they apply on an empty database, on a database at master,
  and on a dev database that already ran this branch. Each touches different tables from master's.
- Vertical Slice: every change sits in an existing slice; no new endpoint or route.

## Open questions
- [ ] Under heavy mixed load, reservations can under-sell. In a 40-way run (20 releases + 20
  reservations of one product), 2–3 of 20 reservations exhausted their 5 attempts with stock
  available before the master merge, and 2–6 of 20 on the merged code; those orders are cancelled. Is that acceptable, or should reservation move to an atomic
  conditional decrement? — owner: Dang Phan
- [ ] `UpsertCart.AddOrIncrementLineAsync` has no unique `(cart_header_id, product_id)` and a
  read-modify-write count, so concurrent adds of the same product to an existing cart can create
  duplicate lines or lose an increment. Needs its own ticket. — owner: Dang Phan
- [ ] Postgres-backed tests: turn the scratch race harness into committed integration tests (reserve
  race, release contention and replay, version round-trip, cart migration merge, concurrent first
  add-to-cart, the two-product conflict of AC-22). `ReleaseProductStock` has no automated test
  until then. The harness was re-run on the merged code on 2026-12-05 (scratch, not committed).
  — owner: TEST-INT-001
- [ ] The cart-merge migration was verified by hand on a throwaway PostgreSQL with seeded duplicates,
  not by e2e (the e2e stack starts from an empty database, so it has no duplicates to merge). Should
  it be rehearsed on a copy of real data before deploy? — owner: Dang Phan
- [x] ~~The SPA shows the generic error when a stale product form is refused~~ — resolved by the
  master merge: SEC-XSS-001's `catch` shows the API's `errorMessage` (AC-17, manual check pending).
- [x] ~~A redelivered `ReleaseProductStock` is dead-lettered by `IdentifiedBehavior`'s
  `InvalidCastException`~~ — resolved by the master merge: REL-OUTBOX-001 returns the command's
  typed default result.

## Related
- Ticket: `.agent/tickets/DATA-CONC-001/ticket.md`
- Pull request: #54
- Project memory: [.agent/memory/domains/checkout-saga.md](../../.agent/memory/domains/checkout-saga.md) (Stock concurrency), [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
