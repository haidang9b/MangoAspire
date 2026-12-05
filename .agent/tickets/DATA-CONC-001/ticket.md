---
id: DATA-CONC-001
kind: bug
status: completed
priority: high
createdUtc: 2026-12-04T17:25:00Z
updatedUtc: 2026-12-05T03:19:13Z
completedUtc: 2026-12-05T02:59:19Z
tags: [products, shopping-cart, orders, concurrency, migrations]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# DATA-CONC-001 — Add concurrency control on stock and indexes on user columns

Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md` §7. P1, severity High.
`status: awaiting_approval` = implemented on the branch, awaiting PR review.

## Plan
*The user asked for this ticket to be implemented directly, so the plan was written and work
continued without an approval pause (see Session Log).*

### Repro
- **Oversell.** Product P has `available_stock = 1`. Two checkouts reach `ReserveProductStock` at the
  same moment. Both read stock 1, both pass the `AvailableStock < requiredQty` check, both write
  `available_stock = 0` and both publish `StockReservedEvent`. Observed: two orders for one unit.
  Expected: one reservation succeeds; the other publishes `StockReservationFailedEvent` and the saga
  cancels its order.
- **Duplicate carts.** A user with no cart sends two add-to-cart requests at the same moment. Both
  `UpsertCart` handlers see no `cart_headers` row and both insert one. Observed: two carts for one
  user; later reads pick one arbitrarily (`FirstOrDefaultAsync` with no order). Expected: one cart
  holding both lines.
- **Slow user lookups.** `cart_headers.user_id` and `order_headers.user_id` have no index, so every
  by-user query (cart get/upsert/coupon/remove/checkout, `GetUserOrders`, `GetOrderById`) scans the
  table.

### Root cause
- `Product` had no concurrency token (the only tokens in the repo were ASP.NET Identity's), so the
  read-modify-write in `ReserveProductStock`, `ReleaseProductStock` and the admin `UpdateProduct` is
  a lost update under `TxBehavior`'s READ COMMITTED transaction.
- The ShoppingCart and Orders `Init` migrations create no index on `user_id`, and nothing enforces
  one cart per user.

### Fix
*Final state, review fixes included (see Decisions → Review fixes).*

1. **Products.API:** `Product.Version` (`uint`, `IsRowVersion()`) is mapped by Npgsql to the `xmin`
   system column, so every tracked `UPDATE`/`DELETE` of a product carries `WHERE xmin = @original`.
   - `ReserveProductStock`: detach tracked products at the start of every attempt. On
     `DbUpdateConcurrencyException`, wait a short jittered delay, then re-read, re-check and
     re-apply, up to 5 attempts. Still conflicting → publish the existing
     `StockReservationFailedEvent`, and the saga compensates. *Since the master merge
     (REL-OUTBOX-001):* the stock change is saved on its own, then `StockReservedEvent` is built,
     enqueued to the outbox and saved, in the same `TxBehavior` transaction; failure paths enqueue
     and save `StockReservationFailedEvent` (see Decisions → Merge with master). Each attempt's
     stock save runs after an explicit savepoint, rolled back on a conflict (Decisions →
     Merge-review fixes).
   - `ReleaseProductStock`: one atomic `ExecuteUpdateAsync` (`available_stock = available_stock + n`)
     per product, in product-id order. It cannot conflict, so it has no retry and no dead-letter
     path.
   - `UpdateProduct`: the optional `Version` from `ProductDto` (the version the admin form was
     opened at) is set as the token's original value. A stale form → `DataVerificationException`
     (400). Callers that omit it (Mango.Web) keep the old behaviour. The SPA admin form sends it.
   - `DeleteProduct`: a conflict → `DataVerificationException` (400) instead of a 500.
   - Migration `20261204174616_AddProductRowVersion`: model-only, emits no SQL.
2. **ShoppingCart.API:** unique index `ix_cart_headers_user_id`. Migration
   `20261204172822_AddUniqueCartUserIndex` first merges duplicate carts. Per user it keeps the cart
   with a coupon, then the one with most lines, then the lowest id. It moves the other carts' lines
   into the kept cart, collapses lines per product (counts summed, capped at 100), then deletes the
   empty headers. `UpsertCart` recovers from the `ix_cart_headers_user_id` unique violation of a
   concurrent first add by reloading the winning cart and applying the line to it.
3. **Orders.API:** non-unique index `ix_order_headers_user_id`
   (`OrderHeaderConfiguration`, migration `20261204172944_AddOrderHeaderUserIdIndex`).

### Regression test
- **Model tests** (Npgsql provider through each design-time factory, no connection):
  `ProductDbContextTests.ProductVersion_When_ModelBuiltWithNpgsql_Then_IsXminConcurrencyToken`,
  `ShoppingCartDbContextTests.CartHeaderUserIdIndex_When_ModelBuiltWithNpgsql_Then_IsUnique`,
  `OrdersDbContextTests.OrderHeaderUserIdIndex_When_ModelBuiltWithNpgsql_Then_ExistsAndIsNotUnique`,
  and `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse` in each of the
  three classes (migration and snapshot consistent).
- **Handler tests** with a `SaveChangesInterceptor` that commits a competing write through a second
  context and then fails the save as Postgres would (EF InMemory never changes `xmin` and ignores
  unique indexes):
  - `ReserveProductStockTests`: `..._When_ConcurrentReservationLeavesEnoughStock_Then_RetriesAndReservesFromFreshStock`,
    `..._When_ConcurrentReservationTakesLastUnit_Then_PublishesFailedEventAndDoesNotOversell`,
    `..._When_ConflictPersistsOnEveryAttempt_Then_PublishesFailedEventAfterMaxAttempts` (also asserts
    the context holds no pending changes afterwards).
  - `ReserveProductStockTests.HandleAsync_When_ReRunOnSameContextAfterTransientSaveFailure_Then_DecrementsStockOnce`
    (review fix 3): fails without the attempt-start detach — `await ReadStockAsync(productId) should be`
    6, `Failed: 1, Passed: 5`.
  - `UpdateProductTests`: `..._When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsReservation`,
    `..._When_FormVersionIsStale_Then_ThrowsDataVerificationExceptionAndKeepsStock`,
    `..._When_FormVersionIsCurrent_Then_UpdatesProduct`.
  - `DeleteProductTests.HandleAsync_When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsProduct`.
  - `UpsertCartTests`: `..._When_CartCreatedConcurrently_Then_AddsLineToThatCart`,
    `..._When_OtherUniqueConstraintViolated_Then_RethrowsDbUpdateException`.
  - `ReleaseProductStockTests` was removed (review fix 2): EF InMemory cannot run the atomic
    increment. Master's own release test against the new handler →
    `System.InvalidOperationException : The methods 'ExecuteUpdate' and 'ExecuteUpdateAsync' are not supported by the current database provider.`
    Release is proven against Postgres instead (Session Log); TEST-INT-001 should turn that harness
    into a test.
- Fails before / passes after (first round): with the `origin/master` handlers restored (plus a
  `MaxAttempts` stub so the tests compile), `dotnet test tests/Services/Products.API.Tests` →
  `Failed!  - Failed:     6, Passed:    15, Skipped:     0, Total:    21` (all six new handler
  tests then); with the fix → `Passed!  - Failed:     0, Passed:    21`.

#### Manual race test (real PostgreSQL; automate under TEST-INT-001)
1. Start Postgres with the migrations applied (AppHost, or a throwaway `pgvector/pgvector:pg18`
   container plus `MigrateAsync`).
2. `UPDATE products SET available_stock = 1 WHERE id = '<product>';`
3. Send two `ReserveProductStockCommand`s for that product, quantity 1, different `Id` and
   `CorrelationId`, at the same moment: either publish both to RabbitMQ back to back, or call
   `ISender.SendAsync(new ReserveProductStock.Command { ... })` from two tasks released by one
   `TaskCompletionSource`, through the real pipeline (Identified → Logging → Validation → Tx).
4. Expect exactly one `StockReservedEvent` and one `StockReservationFailedEvent`, `available_stock = 0`,
   and one log line `Stock reservation for … conflicted on attempt 1; retrying on fresh stock`.
5. Repeat with stock 10 and 30 parallel reservations: successes must equal `10 - available_stock`.
6. Cart: for a user with no cart, send 2–10 parallel `POST` add-to-cart requests. Expect all `200`,
   one `cart_headers` row for the user, every line present.

This was run once during the ticket against a throwaway container (scratch harness, not committed);
results are under Session Log.

### Risks and open questions
- **Orders snapshot merge with SEC-PCI-001.** That branch also adds an Orders migration, so
  `OrdersDbContextModelSnapshot.cs` will conflict or go stale at merge. Resolve by keeping both
  migrations and regenerating the snapshot (or re-adding the later migration).
  `OrdersDbContextTests.HasPendingModelChanges_...` fails if the merged snapshot is wrong. This
  migration only adds `ix_order_headers_user_id`.
- **Cart clean-up merges, does not reverse.** Duplicate carts' lines move into the kept cart. A
  merged line above 100 is capped at 100, and a coupon on a non-kept header is lost only when two
  duplicates hold different coupons. `Down` drops the index but does not split carts again.
- **Migration lock.** `AddUniqueCartUserIndex` takes `SHARE ROW EXCLUSIVE` on `cart_headers` and
  `cart_details` for the migration's transaction: cart writes wait during the deploy; reads continue.
- **Bounded reservation retries under-sell under heavy contention.** Reservation stays optimistic
  (lead's call). Every write to the row, releases included, moves `xmin`. Measured on Postgres:
  30 parallel reservations on stock 10 sold all 10 with 0 exhausted, but in 40-way mixed traffic
  (20 releases + 20 reservations of one product) 2–3 of 20 reservations exhausted their 5 attempts
  with stock available. Those orders are cancelled through `StockReservationFailedEvent`; nothing is
  oversold or lost. On the merged code (outbox, in-transaction `IdentifiedBehavior`): 2–6 of 20
  across 10 warm runs. If that matters, see the follow-up on an atomic conditional decrement.
- ~~**SPA shows a generic error on a stale-form refusal.**~~ Resolved by the master merge:
  SEC-XSS-001's `catch` shows the 400's `errorMessage`, so the stale-form message reaches the admin
  (spec AC-17, manual check still pending).
- **Merge overlap with SEC-XSS-001:** `UpdateProduct.cs` (this branch adds the `Version` property
  above the validator and changes the handler; the validator rules are untouched) and
  `ProductFormModal.tsx` (one line in the update payload, not the `catch`). `ProductFormHelpers.ts`
  is not touched.

### Follow-ups (recorded, not fixed here)
- `UpsertCart.AddOrIncrementLineAsync`: no unique `(cart_header_id, product_id)` and a
  read-modify-write count, so concurrent adds of the same product to an existing cart can create
  duplicate lines or lose an increment.
- ~~`IdentifiedBehavior` records processed messages after `TxBehavior` commits~~ — fixed on master
  by REL-OUTBOX-001 (inside the transaction, before the handler).
- ~~`IdentifiedBehavior` on a redelivered command throws `InvalidCastException`~~ — fixed on master
  by REL-OUTBOX-001 (typed default result).
- ~~`StockReservedEvent` is published before the transaction commits~~ — fixed on master by
  REL-OUTBOX-001 (outbox); adopted here at the merge.
- ~~Re-run the race harness on the merged code~~ — done 2026-12-05 (Session Log); the ACs are
  re-ticked.
- Recorded at the merge review, not fixed here (lead's call):
  - `ReleaseProductStock` has no automated test (EF InMemory cannot run `ExecuteUpdateAsync`) —
    TEST-INT-001.
  - Outbox de-duplication by event Id: `StockReservedEvent`/`StockReservationFailedEvent` get a
    fresh Id per handler run, so `EnqueueAsync`'s stored-Id check never fires for them — master's
    design (REL-OUTBOX-001 / REL-SAGA-001).
  - `.claude/rules/backend.md` behaviour order wording — not this ticket's.
  - ~~`UpsertCart` relies on EF's automatic savepoint after the unique violation; "a single-row
    insert, nothing else to undo"~~ — that reason was wrong. The failed batch carries the header,
    the line and any pending outbox row, and the real issue is that Postgres aborts the transaction
    on the violation. With `AutoSavepointsEnabled` off, the recovery's read failed with 25P02 and
    every concurrent first add-to-cart returned 500. Fixed in `5c408b0` (Decisions → Second review
    fixes).
- Recorded at the second review (`d05690a`), not fixed here:
  - Minor 2: no committed test exercises the savepoint branches, because EF InMemory has no
    transaction. TEST-INT-001 should run the two-product conflict (spec AC-22) and the cart race
    (AC-23) with `AutoSavepointsEnabled = false`.
  - `ReserveProductStock` builds `ToDictionary` over the items, so a command listing the same
    product twice throws, and the validator rejects neither duplicates nor quantities <= 0. The saga
    then never gets a stock event. This exists on master; it belongs with the cart-lines follow-up
    (`UpsertCart.AddOrIncrementLineAsync`).
- TEST-INT-001: commit the Postgres race harness (scratch, see Session Log) as integration tests:
  reserve race, release contention and replay, version round-trip, cart migration merge, and
  concurrent first add-to-cart.
- Optional: if contention under-selling matters, move reservation to an atomic conditional
  decrement (`UPDATE … SET available_stock = available_stock - n WHERE id = … AND available_stock >= n`)
  once TEST-INT-001 can test it.
- ~~SPA: surface the 400 `errorMessage` from the product form~~ — done by SEC-XSS-001's `catch`.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior — the six new handler tests fail on the
        master handlers (see Regression test).
  - [x] Identify root cause
  - [x] Write the fix plan above
  - [x] ~~Fix plan approved by the user~~ — skipped: the user asked for direct implementation
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s)
  - [x] Add or update a regression test that fails before the fix and passes after
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — after the review fixes:
        `dotnet test MangoAspire.sln` 357 passed, 0 failed; `pnpm --dir src/UI/mango-ui lint` and
        `build` exit 0 (Session Log); after the master merge: 438 passed, 0 failed; after the merge-review fixes: 494 passed, 0 failed
  - [x] Zero compiler warnings (fix-warnings) — no new warnings: 108 total, per-project counts
        identical to the baseline
- [x] **Step 4 — Documentation, memory and completion**
  - [x] ~~Sync `/docs` with the fix, if applicable~~ — skipped: no `/docs` page describes stock
        reservation internals, product update or cart upsert responses
  - [x] Conventional commit created
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious — "Stock
        concurrency" section in `checkout-saga.md`

## Links
- Branch: `fix/DATA-CONC-001-stock-concurrency`
- Commits (on `origin/master` 7629d78): `ec8f247` fix(products) stock concurrency · `a122178`
  fix(shopping-cart) unique cart per user · `d1b0946` perf(orders) user_id index · `46fdf14`
  docs(memory) ticket + memory · `7fa10a3` fix(products) regenerate migration after rebase ·
  `2233063` docs(ticket) evidence · `7fdac5c` fix(products) address review findings · the ticket
  commit after it
- PRs: PR #54 (squash-merged as `cf97aba`); CI test-order fix on `fix/DATA-CONC-001-orders-model-test-order`
- Merge with master (`3f28b2b`): merge commit `2f1e5ee`; follow-ups `2a968d2` docs(memory),
  `67b1afe` docs(specs), `e02fa89` docs(ticket)
- Merge-review fixes and master `bb6706f` (REL-SAGA-001): merge `51d248f`, `5792fec`
  test(eventbus) flaky span test, `28b2044` fix(products) explicit savepoint, `aa0093d`
  fix(shopping-cart) targeted detach, `5a48f64` docs(memory), `322bd3d` docs(specs), `d05690a`
  docs(ticket)
- Second review (`d05690a` approved, no Critical/Important): `5c408b0` fix(shopping-cart) first-cart
  savepoint, `75fe29c` refactor(products) pattern variable + routing key, `bc7635e` docs(memory),
  `53cd01e` docs(specs), and the ticket commit after it
- Files:
  - Products.API: `Entities/Product.cs`, `Dtos/ProductDto.cs`,
    `Data/EntityTypeConfigurations/ProductConfiguration.cs`,
    `Features/Products/{ReserveProductStock,ReleaseProductStock,UpdateProduct,DeleteProduct,GetProducts,GetProductById}.cs`,
    `Data/Migrations/20261204174616_AddProductRowVersion*.cs`, `ProductDbContextModelSnapshot.cs`
  - ShoppingCart.API: `Data/ShoppingCartDbContext.cs`, `Features/Carts/UpsertCart.cs`,
    `Data/Migrations/20261204172822_AddUniqueCartUserIndex*.cs`, `ShoppingCartDbContextModelSnapshot.cs`
  - Orders.API: `Data/EntityTypeConfigurations/OrderHeaderConfiguration.cs`,
    `Data/Migrations/20261204172944_AddOrderHeaderUserIdIndex*.cs`, `OrdersDbContextModelSnapshot.cs`
  - SPA: `src/UI/mango-ui/src/types/product.ts`, `src/api/productsApi.ts`,
    `src/pages/AdminProductsPage/ProductFormModal.tsx`
  - Tests: `tests/Services/Products.API.Tests/Data/{ProductDbContextTests,ConflictingWriteInterceptor}.cs`,
    `.../Features/Products/{ReserveProductStock,UpdateProduct,DeleteProduct}Tests.cs` (the
    `ReleaseProductStockTests.cs` file is deleted); `tests/Services/ShoppingCart.API.Tests/Data/ShoppingCartDbContextTests.cs`,
    `.../Features/Carts/UpsertCartTests.cs`; `tests/Services/Orders.API.Tests/Data/OrdersDbContextTests.cs`
- Docs: `specs/stock-concurrency/` (spec, acceptance criteria, test plan; added after implementation)
- Memory: `.agent/memory/domains/checkout-saga.md` (Stock concurrency), `.agent/memory/index.md`

## Decisions
- **Optimistic `xmin` token (option a), not an atomic `ExecuteUpdateAsync` (option b).** (a) also
  protects every other read-modify-write of a product (admin update, delete) and keeps the handlers
  on tracked entities. EF InMemory, which all current handler tests use, cannot run
  `ExecuteUpdateAsync`, so (b) would have deleted the existing Reserve/Release coverage until
  TEST-INT-001 lands. Rejected: (b) alone (no protection for admin edits), and a hybrid of (b) for
  stock plus (a) for admin edits (same test loss, two mechanisms).
- **5 attempts with jittered backoff (10–30 ms × attempt), not 3 plain attempts.** Measured against
  Postgres: with 3 un-jittered attempts, 30 parallel reservations on stock 10 sold only 6 (24
  exhausted with 4 units left), and 6 of 10 parallel releases were dead-lettered. All losers of a
  conflict retry together and collide again. With 5 jittered attempts: 10 of 10 sold, 0 exhausted,
  10 of 10 releases applied. The wait holds no row locks; the failed `UPDATE` matched no row.
- **Reserve out of attempts publishes `StockReservationFailedEvent` and returns a failure
  `ResultModel` rather than throwing.** That matches the handler's existing failure paths: a throw
  dead-letters the command and the saga never hears, so the order would hang instead of being
  cancelled. Release has no failure event, so it rethrew and the message was dead-lettered.
  *(Release part superseded by review fix 2.)*
- **`UpdateProduct` conflict → `DataVerificationException` (400)**, the existing business-error
  mapping, rather than a new 409 path in `GlobalExceptionHandler` (shared infrastructure, out of
  scope).
- ~~**Duplicate-cart clean-up keeps the cart with the smallest `age(xmin)`**~~ — *superseded by
  review fix 5*: `age(xmin)` wraps for frozen tuples and means nothing after a restore, and
  deleting lines lost data.
- **The clean-up uses temp tables (`ON COMMIT DROP`) and separate statements, not one statement with
  data-modifying CTEs**, so the keep/duplicate mapping is computed once and the `ON DELETE CASCADE`
  foreign key on `cart_details` never meets rows already changed in the same statement.
- **`LOCK TABLE … IN SHARE ROW EXCLUSIVE MODE`** at the start of that migration stops a running
  instance from inserting a duplicate cart or line between the merge and `CREATE UNIQUE INDEX`. It
  covers both `cart_headers` and `cart_details` since review fix 5.
- **Indexes are configured where each service already configures entities:** inline in
  `ShoppingCartDbContext.OnModelCreating`, and a new `OrderHeaderConfiguration` in Orders
  (`EntityTypeConfigurations/`, as Products and Orders do). `OrderHeader.cs` is untouched because
  SEC-PCI-001 edits it.
- **Model tests use each service's design-time factory** (`UseNpgsql(...).UseSnakeCaseNamingConvention()`),
  the configuration the migrations are generated from, and read `IDesignTimeModel`.

### Review fixes (code review approved; the lead decided these fixes, 2026-12-04)
1. **Admin edit overwrote reservations (Medium).** `ProductDto.Version` (from `GetProducts` /
   `GetProductById`) is round-tripped. `UpdateProduct.Command.Version` (`uint?`) is set as the
   token's original value, so a stale form → `DataVerificationException` "This product changed since
   you opened it. Reload it and try again." Absent → old behaviour (Mango.Web keeps working).
   - SPA: `Product.version?` and `UpdateProductRequest.version?`, and `ProductFormModal` sends
     `version: editing.version`.
   - **Deviation from the suggested SPA files:** `FormState` / `productToForm` in
     `ProductFormHelpers.ts` are not touched. The modal's `editing` prop already is the product as
     loaded, so its `version` is exactly the version the form opened at. `FormState` holds only
     input strings. This also leaves SEC-XSS-001's file alone.
   - `Version` is DTO-only. The products table still has no `version`/`xmin` column (harness), so the
     CDC payload is unchanged.
2. **A release could be lost after 5 conflicts (Medium).** It is now an atomic
   `ExecuteUpdateAsync` increment per product, ordered by product id so two multi-product releases
   lock rows in the same order. It still moves `xmin`, so stale admin edits and reservations still
   conflict.
   - No provider sniffing in production code. The InMemory release tests are deleted.
   - Reservation stays on the optimistic retry (tested; exhaustion compensates).
   - `ExecuteUpdateAsync` runs at once inside `TxBehavior`'s transaction. `IdentifiedBehavior` still
     records one processed message per release, and a redelivered Id is applied once (harness).
     Release publishes no events.
3. **Execution-strategy re-run could double-decrement (Low).** `ReserveProductStock` detaches
   tracked `Product` entries at the start of every attempt.
   - Checked first: `IdentifiedBehavior` only runs `AnyAsync` (no tracking) before the handler, and
     Logging/Validation/Tx add no entities.
   - Even so, only `Product` entries are detached; no blanket `ChangeTracker.Clear()`, so a future
     pending entity is not dropped.
4. **Delete racing a reservation → 500 (Low).** `DeleteProduct` maps `DbUpdateConcurrencyException`
   to `DataVerificationException`.
5. **Duplicate-cart clean-up could pick the wrong cart and lost lines (Low).** The migration (not
   yet merged, so edited in place) now merges instead of deleting lines:
   - It keeps the header with a coupon, then the one with most lines, then the lowest id.
   - It moves the other carts' lines over and collapses per product (sum, capped at
     `UpsertCart.MaxLineQuantity` = 100).
   - It then deletes the empty duplicate headers.
   - Rejected: copying a non-kept coupon onto the kept header (more SQL for a case that needs two
     duplicates with different coupons), and inserting only missing products (it would double-count
     when the kept cart already had duplicate lines).
6. **Unique-violation catch matched any constraint (Nit).** `UpsertCart` now also requires
   `ConstraintName == "ix_cart_headers_user_id"`. Real name verified on Postgres:
   `SqlState=23505 ConstraintName=ix_cart_headers_user_id`.

### Merge with master (2026-12-05; master `3f28b2b`: REL-OUTBOX-001, SEC-XSS-001, SEC-SPA-001)
Merged, not rebased (open PR). Conflicts: `ReserveProductStock.cs`, `UpdateProduct.cs` and their
tests. The lead asked for both designs to hold; choices below were mine.
- **Reservation: save the stock first, enqueue the event after.** Each attempt saves only the
  decremented products. Only once that save succeeds is `StockReservedEvent` built, enqueued
  (`IOutbox.EnqueueAsync`) and saved. Both saves are in `TxBehavior`'s transaction, so the event
  still commits with the stock change or not at all. A conflicting attempt has no outbox row to
  undo, and each run writes exactly one event.
  - Rejected: master's single save (enqueue, then one `SaveChangesAsync`) inside the loop. After a
    failed save EF keeps the `Added` outbox entry tracked; on Postgres the savepoint rollback
    removes only the row. The retry would then add a second `StockReservedEvent` (new Id), and the
    give-up path would write `StockReserved` next to `StockReservationFailed`. Red check: that
    order fails 4 of the 8 `ReserveProductStockTests` (`should have single item but had`).
  - Rejected: keep the single save and detach `OutboxMessage` entries on a conflict. The handler
    would reach into the outbox's tracked entities.
  - Cost: one more round trip per successful reservation, inside the same transaction.
- **Event Ids.** An event is built once per handler run, after the outcome is known, never in a
  failed attempt. An execution-strategy re-run of `TxBehavior` builds new ones on purpose: the
  failed attempt's transaction rolled back, so nothing was stored. If its commit did succeed,
  `IdentifiedBehavior` finds the processed message and never runs the handler.
- **Retries vs `TxBehavior` and `IdentifiedBehavior`.** The in-handler loop runs inside one
  execution-strategy attempt. `TxBehavior`'s `ChangeTracker.Clear()` runs before that attempt's
  transaction, before `IdentifiedBehavior` and the handler. `IdentifiedBehavior`'s processed-message
  insert is raw SQL issued before the handler. It therefore precedes the savepoint EF opens for each
  `SaveChanges`, and a conflicting save's rollback to that savepoint keeps it. The give-up path
  commits the processed message plus one `StockReservationFailedEvent`. The attempt-start detach of
  `Product`s stays as defence for re-runs on the same context. The detach after a conflict is still
  required: the failure path saves the same context.
- **Release:** unchanged. Master did not touch `ReleaseProductStock`. It publishes no event, and the
  processed message now commits in the same transaction as the increment.
- **`UpdateProduct`:** master's plain-text validator and this PR's `Version` check, with both `using`s.
  `ProductFormModal.tsx` auto-merged: master's `catch` shows the API's `errorMessage`, and this PR
  sends `version`. So a stale save shows "This product changed since you opened it…" (code path
  traced; spec AC-17 stays a manual check, as SEC-XSS-001's AC-7 does for the same `catch`).
- **Tests adapted, none deleted.** The four reservation concurrency tests now run the real
  `DbContextOutbox` and assert the stored outbox rows (exactly one event of the right type), not
  `IEventBus` calls. `ConflictingWriteInterceptor` now fails only saves that update or delete a
  `Product`, because an outbox-only INSERT carries no `xmin` check. Master's reservation and
  validator tests are kept as they are.
- **Model snapshots:** for Products, ShoppingCart and Orders I took master's snapshot, added a
  throwaway migration (`ThrowawaySnapshotSync`) and deleted its two files. Its `Up` held exactly
  this PR's three changes: `AddColumn xmin`, unique `ix_cart_headers_user_id`, and
  `ix_order_headers_user_id`. The regenerated snapshots are identical to git's auto-merge.
- **Migration order: keep this PR's migration ids**, which sort before master's
  `20261204181457/181500/181508` outbox migrations. EF applies every migration missing from
  `__EFMigrationsHistory`, in id order. This was checked through the real `NpgsqlMigrator`. They
  apply on an empty database, on one at master, and on a dev database that already ran this branch.
  The tables do not overlap with master's. The cart-merge SQL is untouched (same blob `16c59f3`).
  - Rejected: re-timestamping after master to keep the designers' chain linear. The AppHost
    Postgres is persistent (`ContainerLifetime.Persistent` plus a named volume), and the lead's e2e
    run applied these migrations under their current ids. Renamed copies would re-run `CREATE
    INDEX ix_order_headers_user_id` / `CREATE UNIQUE INDEX ix_cart_headers_user_id`, and service
    start-up would fail with 42P07.
  - Cost: master's `AddOutbox` designers do not contain this PR's model changes. EF diffs against
    the snapshot, which has both. A plain `dotnet ef migrations script <master's last id>` would
    skip these migrations; services migrate with `MigrateAsync()` at start-up, and
    `--idempotent` scripts guard each id.
- **Spec ACs:** harness-only ACs on a path the merge changed are unticked until the harness is
  re-run: AC-2, AC-7, AC-9, AC-10 and the first Performance item. AC-6 waits for e2e on the merged
  branch. AC-8 now cites master's `IdentifiedBehavior` tests. AC-17 is reworded to the API message
  and is still open. A new data-integrity item covers migration order.

### Merge-review fixes (review of `e02fa89` approved with findings; lead decided the scope, 2026-12-05)
- **Second master merge (`bb6706f`, REL-SAGA-001):** only `.agent/memory/domains/checkout-saga.md`
  conflicted (both added a section after Compensation); kept REL-SAGA-001's Idempotency section,
  then Stock concurrency. Build and all tests green before committing the merge (`51d248f`).
- **Flaky `RabbitMQEventBusTests.OnMessageReceived_When_MessageHandled_Then_ReceiveSpanOmitsCardData`
  (master's test):** its `ActivityListener` recorded every span of the process-wide
  `EventBusRabbitMQ` source into a plain `List`, and `RabbitMQEventBusPublishTests` runs in parallel
  emitting `"{routingKey} publish"` spans. Chosen: keep only `CardPaymentRequestedTestEvent receive`
  (the receive span of the file's own test event) and add under a lock. Rejected: a shared
  `[Collection("RabbitMQTelemetry")]`. It only protects against classes someone remembers to put
  in the collection, and it serialises the slow publish tests. It is the only span listener in
  `tests/`. Not reproduced in 20 local runs before the fix; a deterministic check (a foreign
  `"StockReservedTestEvent publish"` span emitted during the test) fails the old listener and passes
  the new one.
- **Explicit savepoint around the reservation's stock save.** With several products, one `UPDATE`
  can match while another's `xmin` misses. Only a savepoint rollback undoes the matched decrement
  (and releases its row lock); otherwise the retry re-reads its own uncommitted decrement. This
  held only through EF's automatic savepoint. The handler now calls
  `CurrentTransaction.CreateSavepointAsync("reserve_product_stock")` before each attempt's save and
  `RollbackToSavepointAsync` on `DbUpdateConcurrencyException`, when a transaction that supports
  savepoints is open. Without one (EF InMemory) `SaveChanges` is atomic on its own.
  - Clean with `TxBehavior`: its transaction is the one used; an execution-strategy retry discards
    it with all savepoints.
  - Clean with EF's own savepoint: EF nests `__EFSavePoint` inside ours and rolls back to it first;
    ours then rolls back to the same state.
  - The savepoint is not released after success: Postgres frees it at commit, and a `RELEASE` would
    add a round trip while the row lock is held.
  - Rejected: a comment only. The behaviour would still hang on a context option nobody sets
    explicitly.
  - Proven on Postgres. Before (no explicit savepoint, EF auto-savepoints off):
    `A=8 (expect 9)` in 5/5 rounds. After: `A=9, B=8` in 5/5 rounds, with auto-savepoints on and off.
- **Comments:** the handler and the re-run test now say the two saves rely on `TxBehavior`'s
  transaction (rollback and a cleared tracker on retry), and the `Product` detach is extra defence.
- **`UpsertCart`:** `ChangeTracker.Clear()` → detach only `CartHeader` and `CartDetails` entries.
  Since master added an outbox to ShoppingCart, a blanket clear would drop any pending outbox
  message on the context. New unit test is red with the old clear.
- **Measured contention on the merged code:** mixed 20+20 load exhausted 2–6 of 20 reservations
  across 10 warm runs, the same range as the pre-fix handler on a warm container (2–5) and close to
  pre-merge (2–3). The first cold run on a fresh container gave 14–16; I treat it as start-up noise,
  not a regression. Nothing was oversold or lost in any run.

### Second review fixes (review of `d05690a` approved with no Critical/Important findings, 2026-12-05)
- **Minor 1, `UpsertCart` explicit savepoint.** I used the same pattern as `ReserveProductStock`: when
  `CurrentTransaction` supports savepoints, create `upsert_cart_first_cart` before the first-cart
  save. In the `ix_cart_headers_user_id` catch, roll back to it before detaching and re-reading.
  Postgres aborts the transaction on the unique violation, and only a savepoint rollback makes it
  usable again. Previously only EF's automatic savepoint did that.
  - Proven on Postgres with auto-savepoints off. Before, 25P02 and 0/10 rounds for both cart races.
    After, 10/10 rounds on and off.
- **Exact detach:** `UpsertCart` detaches exactly the two rejected instances
  (`dbContext.Entry(newDetails)`, `dbContext.Entry(cartHeader)`), so the code matches its comment.
  The every-cart-entity helper is removed.
  `HandleAsync_When_CartCreatedConcurrently_Then_KeepsOtherPendingChanges` stays green.
- **Pattern variable:** `savepointTx = CurrentTransaction is { SupportsSavepoints: true } tx ? tx : null`
  replaces the bool plus `!` in both handlers.
- **Savepoint comment:** `ReserveProductStock` now notes that each conflicting attempt nests another
  savepoint with the same name, which is harmless: Postgres uses the newest, and commit drops them
  all.
- **Routing key:** `RabbitMQEventBusTests` builds the delivery's routing key from
  `nameof(CardPaymentRequestedTestEvent)`, the same name as its span filter.
- **Spec:** new AC-23 covers the cart race with auto-savepoints off. AC-6 is not ticked; the lead
  re-runs e2e after this push.

## Gotchas
- *(Before the master merge; REL-OUTBOX-001 moved `IdentifiedBehavior` inside the transaction, before
  the handler, with a raw-SQL insert. The detach is still needed: the failure paths now save the
  same context to write the outbox event.)* `IdentifiedBehavior` runs outside `TxBehavior` and calls `SaveChangesAsync` on the same scoped
  `ProductDbContext` after the handler returns, to record the processed message. The first real-
  Postgres run of the retry exposed this: on the exhausted path the stale, decremented products were
  still tracked, so `IdentifiedBehavior` replayed the stale write outside the transaction and threw
  `DbUpdateConcurrencyException`. The fix detaches the products on every conflict. The unit test
  asserts `ChangeTracker.HasChanges()` is false afterwards. EF InMemory could not have shown it.
- Npgsql's convention wins over `UseSnakeCaseNamingConvention()`: the `Version` property maps to
  column `xmin` (type `xid`), not `version`. The generated migration contains
  `AddColumn<uint>("xmin", …)`, but the Npgsql SQL generator skips system columns; the script holds
  only the history row. The seed `HasData` rows gained `Version = 0u` in the snapshot but produced no
  `UpdateData`.
- In `UpsertCart`, catching the unique violation and continuing inside `TxBehavior`'s transaction
  works because EF wraps the header + line batch in a savepoint and rolls back to it. Otherwise
  Postgres would abort the transaction (25P02). Verified against Postgres (Race 3/4 below).
- Under READ COMMITTED, a concurrent `UPDATE … WHERE xmin = @old` waits for the other writer to
  commit, re-checks the row, matches nothing and reports 0 rows. That is the conflict; there is no
  serialization error, so the transaction remains usable for the retry.

## Open Questions
- ~~Should the admin product form round-trip `Version`?~~ — resolved by review fix 1 for the SPA.
  Mango.Web's admin form still omits it (old behaviour).
- Saga-state concurrency (the backlog's "and to the saga state") is REL-SAGA-001's, per the brief.
- Follow-up: `OrdersDbContext.OnModelCreating` sets the process-wide `Npgsql.EnableLegacyTimestampBehavior`
  switch, but EF's Npgsql type mapping reads it before `OnModelCreating` runs. EF therefore maps
  `DateTime` with the switch off (as the snapshot does), while the Npgsql ADO layer may see it on.
  Decide on purpose: drop the switch, or set it at startup and add a migration for the column types.

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-04
- Ticket created from backlog §7. The user asked for direct implementation, so the plan above was
  written and work continued without the approval pause; `.agent/state/current.json` is left
  untouched because parallel branches would conflict on it. Lead instructions mid-task: decide
  choices without asking (recorded under Decisions); do not start the AppHost or run e2e.
- Baseline on `origin/master` (194aba7): `dotnet build` 0 errors, 108 warnings (Identity.API 82,
  Mango.Web 16, Products.API.Tests 5, Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1,
  Orders.API.Tests 1). `dotnet ef migrations has-pending-model-changes` clean for Products,
  ShoppingCart and Orders.
- Migrations generated with `dotnet ef migrations add` (dotnet-ef 10.0.5, runtime 10.0.15). Key SQL
  from `dotnet ef migrations script`:
  - Products `AddProductRowVersion`: no DDL, only
    `INSERT INTO "__EFMigrationsHistory" … ('20261204174616_AddProductRowVersion', '10.0.15')`.
  - ShoppingCart `AddUniqueCartUserIndex`: `LOCK TABLE cart_headers IN SHARE ROW EXCLUSIVE MODE;`
    → `CREATE TEMP TABLE duplicate_cart_headers ON COMMIT DROP AS SELECT id FROM (… ROW_NUMBER() OVER
    (PARTITION BY h.user_id ORDER BY LEAST(age(h.xmin), (SELECT MIN(age(d.xmin)) FROM cart_details d
    WHERE d.cart_header_id = h.id)), h.id) AS rn FROM cart_headers h) ranked WHERE rn > 1;` →
    `DELETE FROM cart_details WHERE cart_header_id IN (SELECT id FROM duplicate_cart_headers);` →
    `DELETE FROM cart_headers WHERE id IN (SELECT id FROM duplicate_cart_headers);` →
    `CREATE UNIQUE INDEX ix_cart_headers_user_id ON cart_headers (user_id);`
  - Orders `AddOrderHeaderUserIdIndex`: `CREATE INDEX ix_order_headers_user_id ON order_headers (user_id);`
- Real-Postgres check (throwaway `pgvector/pgvector:pg18` container on 127.0.0.1:55439, removed
  afterwards; scratch harness drives the real handlers through Identified → Logging → Validation →
  Tx). Final run, after the fixes below:
  - `products columns: id, name, price, description, category_name, image_url, available_stock, catalog_brand_id, catalog_type_id`
    → no physical `xmin`/`version` column, so the CDC payload is unchanged.
  - `[PASS] exactly one of two succeeded, stock 0, one StockReserved + one StockReservationFailed in 25/25 rounds`
    (25 conflicts hit and retried).
  - `successes=10 finalStock=0 conflictsRetried=62 exhausted=0` → `[PASS] no oversell`.
  - `released=10 rethrown=0 stock=10` → `[PASS] no lost release`.
  - Migration over seeded duplicates: `[PASS] one cart per user, the most recently written one kept`,
    `[PASS] the kept carts' lines survive; the deleted carts' lines are gone`,
    `CREATE UNIQUE INDEX ix_cart_headers_user_id ON public.cart_headers USING btree (user_id)`.
  - `[PASS] all 10 requests succeeded, one cart, 10 lines in 10/10 rounds`;
    `[PASS] both requests succeeded, one cart, total count 2 in 10/10 rounds`. `ALL CHECKS PASSED`.
- The first harness run found the `IdentifiedBehavior` stale-write bug (Gotchas) and the lockstep
  retry starvation (Decisions); both fixed and re-measured as above.
- `origin/master` advanced during the work (7629d78, LOW-STOCK-001, adds the Products migration
  `20261204150654_AddSettings`). Rebased onto it. Only `ProductDbContextModelSnapshot.cs` overlapped,
  and it merged cleanly. The row-version migration was regenerated with `dotnet ef migrations add`
  so its designer includes `Setting`, renamed from `20261204172747_` to `20261204174616_`. The
  regenerated snapshot was byte-identical to the merged one. `dotnet ef migrations script
  20261204150654_AddSettings AddProductRowVersion` → history row only;
  `has-pending-model-changes` → `No changes have been made to the model since the last migration.`
- Verification on the final (rebased) tree:
  - `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`; per project
    Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2, ShoppingCart.API 1,
    ShoppingCart.API.Tests 1, Orders.API.Tests 1 (identical to the baseline).
  - `dotnet test MangoAspire.sln` → Products.API.Tests `Passed: 51`, ShoppingCart.API.Tests
    `Passed: 20`, Orders.API.Tests `Passed: 8`, Coupons.API.Tests `Passed: 43`, ChatAgent.App.Tests
    `Passed: 217`, Mango.Orchestrators.Tests `Passed: 11`, EventBus.RabbitMQ.Tests `Passed: 3`,
    Payments.API.Tests `Passed: 2`: 355 passed, 0 failed (after the rebase onto 7629d78; 325 before it).
  - `dotnet format --verify-no-changes MangoAspire.sln --include <the 25 changed .cs files>` → exit
    code 0. The three touched Products test files had no BOM on master (`CHARSET`); fixed with
    `dotnet format whitespace` on those files only.
- **Review fixes.** Code review approved with findings; the lead decided the six fixes and the
  follow-ups (Decisions → Review fixes; Risks → Follow-ups). No rebase (the branch already contains
  master 7629d78).
  - Real-Postgres harness re-run: throwaway `pgvector/pgvector:pg18` container named
    `dataconc001-review-26916` on random host port 127.0.0.1:46448, removed afterwards. Command:
    `RACE_PG_PORT=46448 dotnet run --no-build` in the scratch `racecheck` project. Output lines:
    - `[PASS] products table has no physical xmin/version column (CDC payload unchanged)`
    - `[PASS] exactly one of two succeeded, stock 0, one StockReserved + one StockReservationFailed in 25/25 rounds`
    - `successes=10 finalStock=0 conflictsRetried=51 exhausted=0` → `[PASS] no oversell`
    - Release (atomic increment), 30 parallel: `errors=0 stock=30 processedMessagesRecorded=30` →
      `[PASS] every release applied` and `[PASS] IdentifiedBehavior recorded one processed message per release`
    - Replay of one release Id: `stock=2; second delivery: InvalidCastException (pre-existing IdentifiedBehavior bug)`
      → `[PASS] a redelivered release (same Id) is applied once`
    - Mixed 20 releases + 20 reservations, stock 10, three runs:
      `releaseErrors=0 reserved=18 stock=12 exhausted=2`, then `reserved=17 stock=13 exhausted=3` twice;
      every run `[PASS] stock == 10 + releases - successful reservations` and
      `[PASS] reservation events match outcomes`. Failure reason in all cases: `Stock changed
      concurrently; reservation could not be applied` (see Risks).
    - Multi-product releases in opposite orders, 20 parallel: `errors=0 stocks=[20,20] deadlocksLogged=0`
    - Version round-trip: `form opened: stock=10 version=1985 (products.xmin=1985)` →
      `[PASS] ProductDto.Version is the row's xmin`; after a checkout reserved 3:
      `save stale form with version: refused: This product changed since you opened it. Reload it and try again.; stock 7`;
      `save reloaded form (version 1987): ok; stock 15`;
      `save without version (Mango.Web-style caller): ok; stock 9`.
    - Cart migration merge: `headers: user-a:a10 | user-b:b20(SAVE10) | user-c:c10 | user-d:d10 | user-e:e10`,
      `lines: a10/a11x1 | a10/a12x5 | a10/a22x1 | b20/b11x3 | b20/b12x1 | b20/b13x1 | c10/c11x3 | c10/c12x1 | e10/e11x100`
      → `[PASS] one cart per user: coupon first, then most lines, then lowest id`,
      `[PASS] duplicates' lines merged into the kept cart (counts summed per product, capped at 100); other carts untouched`;
      `CREATE UNIQUE INDEX ix_cart_headers_user_id ON public.cart_headers USING btree (user_id)`.
    - `duplicate insert: SqlState=23505 ConstraintName=ix_cart_headers_user_id`.
    - `[PASS] all 10 requests succeeded, one cart, 10 lines in 10/10 rounds`;
      `[PASS] both requests succeeded, one cart, total count 2 in 10/10 rounds`; `ALL CHECKS PASSED`.
  - `dotnet ef migrations script 20260808105625_AddCdcReplayFenceAndStreamOffsets AddUniqueCartUserIndex`
    → `LOCK TABLE cart_headers, cart_details IN SHARE ROW EXCLUSIVE MODE;` →
    `CREATE TEMP TABLE duplicate_cart_headers ON COMMIT DROP AS SELECT id, keep_id …` →
    `UPDATE cart_details d SET cart_header_id = dch.keep_id …` →
    `CREATE TEMP TABLE merged_cart_lines ON COMMIT DROP AS SELECT DISTINCT ON (d.cart_header_id, d.product_id) …` →
    `UPDATE cart_details d SET count = LEAST(m.total, 100) …` → `DELETE FROM cart_details d USING merged_cart_lines m …` →
    `DELETE FROM cart_headers WHERE id IN (SELECT id FROM duplicate_cart_headers);` →
    `CREATE UNIQUE INDEX ix_cart_headers_user_id ON cart_headers (user_id);`
  - Verification on the review-fix tree:
    - `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`; per project
      Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2, ShoppingCart.API 1,
      ShoppingCart.API.Tests 1, Orders.API.Tests 1 (unchanged).
    - `dotnet test MangoAspire.sln` → Products.API.Tests `Passed: 52`, ShoppingCart.API.Tests
      `Passed: 21`, Orders.API.Tests `Passed: 8`, Coupons.API.Tests `Passed: 43`,
      ChatAgent.App.Tests `Passed: 217`, Mango.Orchestrators.Tests `Passed: 11`,
      EventBus.RabbitMQ.Tests `Passed: 3`, Payments.API.Tests `Passed: 2`: 357 passed, 0 failed.
    - `dotnet format --verify-no-changes MangoAspire.sln --include <the 29 .cs files changed vs origin/master>`
      → exit code 0.
    - `dotnet ef migrations has-pending-model-changes` for Products.API, ShoppingCart.API and
      Orders.API → `No changes have been made to the model since the last migration.` (each).
    - `pnpm install --dir src/UI/mango-ui --frozen-lockfile`, then `pnpm --dir src/UI/mango-ui lint`
      → `eslint .`, exit 0; `pnpm --dir src/UI/mango-ui build` → `✓ built in 261ms`, exit 0.
    - `./scripts/sync-agent-harness.ps1 -Check` → `harness check: OK`, exit code 0.

### 2026-12-05
- Spec added after implementation: `specs/stock-concurrency/` (spec, acceptance criteria, test
  plan). implement-ticket Step 1 asks non-feature tickets for a spec when they change user-facing
  behaviour, and this one does; that step was missed. The ACs record the behaviour as built and cite
  the evidence above plus fresh unit runs: `dotnet test` on Products.API.Tests -> `Passed: 52`,
  ShoppingCart.API.Tests -> `Passed: 21`, Orders.API.Tests -> `Passed: 8`, and the lead's
  `pnpm --dir tests/e2e test` -> `47 passed` for the uncontended checkout (AC-6). 20 of 21 ACs are
  ticked. AC-17 (the SPA form sends `version`; a stale save shows the generic error) still needs a
  manual check. So does the Performance item "by-user queries use the new indexes" (`EXPLAIN`).
- **Merge with master** (`origin/master` `3f28b2b`, after REL-OUTBOX-001 #52, SEC-XSS-001 #57,
  SEC-SPA-001 #56 and docs #58). The lead asked to merge, not rebase, and not to start the AppHost,
  Docker or Playwright. `git merge origin/master`: conflicts in `ReserveProductStock.cs`,
  `UpdateProduct.cs`, `ReserveProductStockTests.cs` and `UpdateProductTests.cs`. Resolved as recorded
  under Decisions → Merge with master. Merge commit `2f1e5ee`.
  - Snapshots: `dotnet ef migrations add ThrowawaySnapshotSync` on master's snapshot for each of the
    three services, then deleted the two files each time. The regenerated snapshots are identical to
    git's auto-merge.
  - `dotnet ef migrations has-pending-model-changes --project X --startup-project X` → Products.API,
    ShoppingCart.API and Orders.API each `No changes have been made to the model since the last migration.`
  - Migration order: `dotnet ef migrations list --no-connect` → `20261204174616_AddProductRowVersion`
    then `20261204181500_AddOutbox`; `20261204172822_AddUniqueCartUserIndex` then
    `20261204181457_AddOutbox`; `20261204172944_AddOrderHeaderUserIdIndex` then
    `20261204181508_MoveIntegrationEventLogToOutbox`. A scratch probe (not committed) called the real
    `NpgsqlMigrator.PopulateMigrations`. Output:
    `[Products] database at master (20261204181500_AddOutbox applied, ours not): to apply = 20261204174616_AddProductRowVersion`,
    `[ShoppingCart] … to apply = 20261204172822_AddUniqueCartUserIndex`, `[Orders] … to apply =
    20261204172944_AddOrderHeaderUserIdIndex`. An empty database applies all of them in id order. A
    database that already ran this branch applies only master's migration.
    `dotnet ef migrations script` per service generated without errors. Products has only the history
    row for `AddProductRowVersion`. ShoppingCart has `LOCK TABLE cart_headers, cart_details IN SHARE ROW
    EXCLUSIVE MODE;` … `CREATE UNIQUE INDEX ix_cart_headers_user_id ON cart_headers (user_id);`
    before `CREATE TABLE outbox_messages`. Orders has `CREATE INDEX ix_order_headers_user_id ON
    order_headers (user_id);`.
  - `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`. Unique warnings
    per project: Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2,
    ShoppingCart.API 1, ShoppingCart.API.Tests 1, Orders.API.Tests 1. That matches master's baseline
    in REL-OUTBOX-001 and this branch's earlier counts, and no warning is in a file the merge
    resolution touched.
  - `dotnet test MangoAspire.sln` → all `Passed!`: Products.API.Tests `Passed: 83`,
    ShoppingCart.API.Tests `Passed: 23`, Orders.API.Tests `Passed: 11`, Mango.Infrastructure.Tests
    `Passed: 35`, EventBus.RabbitMQ.Tests `Passed: 11`, Mango.Orchestrators.Tests `Passed: 13`,
    Coupons.API.Tests `Passed: 43`, ChatAgent.App.Tests `Passed: 217`, Payments.API.Tests
    `Passed: 2`. Total 438 passed, 0 failed.
  - Red check (reverted): enqueueing `StockReservedEvent` before the stock save made
    `dotnet test … --filter ReserveProductStockTests` fail with `Failed!  - Failed:     4, Passed:     4`
    (`should have single item but had`); restored → `Passed!  - Failed:     0, Passed:    83`.
  - `dotnet format MangoAspire.sln --verify-no-changes --include <the 29 .cs files changed vs origin/master>`
    → exit 0.
  - `pnpm install --dir src/UI/mango-ui --frozen-lockfile`; `pnpm --dir src/UI/mango-ui lint` →
    `eslint .`, exit 0; `pnpm --dir src/UI/mango-ui build` → `✓ built in 356ms`, exit 0.
  - `./scripts/sync-agent-harness.ps1 -Check` → `harness check: OK`, exit 0 (before and after the
    spec edits).
  - `git diff --name-only origin/master...HEAD -- 'src/Services/*/Routes' src/Gateway src/Mango.AppHost | wc -l` → `0`.
  - Not run (per the lead): the race harness (needs Docker), the AppHost and e2e. The lead runs e2e
    on this branch afterwards (spec AC-6). The harness ACs are listed under Decisions → Merge with
    master → Spec ACs.
- **Merge-review fixes** (review of `e02fa89` approved with findings; master moved to `bb6706f`).
  - `git merge origin/master` → conflict only in `.agent/memory/domains/checkout-saga.md`, resolved
    to both sections. `dotnet build` 0 errors; `dotnet test` all `Passed!` (Orchestrators now 68).
    Merge `51d248f`.
  - Flaky span test: 20 runs of `dotnet test tests/EventBus.RabbitMQ.Tests/...` before the fix →
    `BEFORE FIX: runs=20 passed=20 failed=0` (not reproduced locally). Deterministic check with a
    foreign publish span: old listener → `should have single item but had` / `Failed: 1`; new →
    `Passed: 1`. After the fix → `AFTER FIX: runs=20 passed=20 failed=0`. Commit `5792fec`.
  - `UpsertCart` targeted detach: `HandleAsync_When_CartCreatedConcurrently_Then_KeepsOtherPendingChanges`
    red with `ChangeTracker.Clear()` (`System.InvalidOperationException : Sequence contains no elements`,
    `Failed: 1, Passed: 6`), green after (`Passed: 7`). Commit `aa0093d`.
  - Real PostgreSQL: throwaway container `dataconc-check-29384616` (`pgvector/pgvector:pg18`) on
    127.0.0.1:50940, removed afterwards (`docker ps -a --filter name=dataconc-check` → none). The
    AppHost, port 5435, `mango-*` containers and volumes were not touched. The old scratch `racecheck`
    project had been overwritten by another task, so I rebuilt a harness: scratch project
    `dataconc-racecheck-merged`, not committed. It drives the real handlers through each service's
    own `AddServices` pipeline and counts events as `outbox_messages` rows. Command:
    `RACE_PG_PORT=50940 dotnet run --no-build`.
    - Before (handler without the explicit savepoint), two products, the second changed between
      read and save. EF auto-savepoints on → `[PASS] no double decrement: A=9, B=8, one
      StockReservedEvent in 5/5 rounds`. Auto-savepoints off → `round 1: conflictsRaised=1
      result=reserved A=8 (expect 9) B=8 (expect 8: 1 competing + 1 ours) StockReservedEvent rows=1`
      → `[FAIL] no double decrement: A=9, B=8, one StockReservedEvent in 0/5 rounds`. Reproduced
      twice.
    - After (`28b2044` + `aa0093d`), final run → `ALL CHECKS PASSED`:
      - Race 1: `[PASS] exactly one of two succeeded, stock 0, one StockReserved + one StockReservationFailed outbox row in 25/25 rounds`.
      - Race 2: `successes=10 finalStock=0 conflictsRetried=76 exhausted=0 reservedRows=10 failedRows=20`.
      - Releases: `errors=0 stock=30 processedMessagesRecorded=30`.
      - Replay: `stock=2; first delivery Data=True; second delivery: returned Data=False IsError=False`.
      - Mixed, five runs: `reserved=18 stock=12 exhausted=2`, `reserved=14 stock=16 exhausted=6`,
        `reserved=15 stock=15 exhausted=5`, `reserved=17 stock=13 exhausted=3` twice, all `[PASS]`.
      - Multi-product releases: `errors=0 stocks=[20,20] deadlocksLogged=0`.
      - Two products: `[PASS] no double decrement: A=9, B=8, one StockReservedEvent in 5/5 rounds`
        with auto-savepoints on and off.
      - Carts: `[PASS] all 10 requests succeeded, one cart, 10 lines in 10/10 rounds`,
        `[PASS] both requests succeeded, one cart, total count 2 in 10/10 rounds`.
      - Migration order on a database at master: `products pending at master:
        20261204174616_AddProductRowVersion`, `shoppingcart pending at master:
        20261204172822_AddUniqueCartUserIndex` (then `duplicate-cart user carts=1 total=5; CREATE
        UNIQUE INDEX ix_cart_headers_user_id …`), `orders pending at master:
        20261204172944_AddOrderHeaderUserIdIndex`, each `[PASS]`.
      - The 200 error log lines are all the expected cart unique violations: `100 x
        Microsoft.EntityFrameworkCore.Update: DbUpdateException` plus their failed commands.
  - Verification on `aa0093d`:
    - `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`, per project
      unchanged (Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2,
      ShoppingCart.API 1, ShoppingCart.API.Tests 1, Orders.API.Tests 1).
    - `dotnet test MangoAspire.sln` → all `Passed!`: Products 83, ShoppingCart 24, Orders 11,
      Mango.Infrastructure 35, EventBus.RabbitMQ 11, Orchestrators 68, Coupons 43, ChatAgent 217,
      Payments 2. Total 494, 0 failed.
    - `dotnet format --verify-no-changes --include <the 5 changed .cs files>` → exit 0.
    - `has-pending-model-changes` (Products.API, ShoppingCart.API, Orders.API) → `No changes have
      been made to the model since the last migration.` each.
    - `pnpm --dir src/UI/mango-ui lint` → exit 0; `build` → `✓ built in 264ms`.
    - `./scripts/sync-agent-harness.ps1 -Check` → `harness check: OK`.
- **Second review fixes** (review of `d05690a` approved; the lead's e2e on `d05690a` → 47 passed,
  both saga checkout tests included).
  - Real PostgreSQL: throwaway container `dataconc-check-343918188` (`pgvector/pgvector:pg18`) on
    127.0.0.1:42779, removed afterwards (`docker ps -a --filter name=dataconc-check` → none). Port
    5435, the `mango-*` containers and their volumes, and the AppHost were not touched. The scratch
    harness `dataconc-racecheck-merged` was extended with the cart races at EF auto-savepoints on and
    off, plus a `cart` mode.
    - Before (`UpsertCart` at `d05690a`), `RACE_PG_PORT=42779 dotnet run --no-build -- cart`:
      - Auto-savepoints on: Race 3 `[PASS] … 10/10 rounds`, Race 4 `[PASS] … 10/10 rounds`.
      - Auto-savepoints off, Race 3: `round 1: errors=9 carts=1 lines=1`, `errors: 90; first:
        PostgresException SqlState=25P02: 25P02: current transaction is aborted, commands ignored
        until end of transaction block` → `[FAIL] all 10 requests succeeded, one cart, 10 lines in
        0/10 rounds`.
      - Auto-savepoints off, Race 4: `errors: 10; first: PostgresException SqlState=25P02` →
        `[FAIL] both requests succeeded, one cart, total count 2 in 0/10 rounds`.
    - After (`5c408b0` + `75fe29c`), full run `RACE_PG_PORT=42779 dotnet run --no-build` →
      `ALL CHECKS PASSED`:
      - Both cart races `[PASS] … 10/10 rounds` with auto-savepoints on and off.
      - Two-product reservation `[PASS] no double decrement: A=9, B=8, one StockReservedEvent in 5/5
        rounds`, on and off.
      - Race 1 25/25; Race 2 `successes=10 finalStock=0 conflictsRetried=81 exhausted=0`.
      - Releases `errors=0 stock=30 processedMessagesRecorded=30`; replay `stock=2`.
      - Mixed `exhausted` 3, 5, 6, 4, 4 of 20, all `[PASS]`; multi-product
        `errors=0 stocks=[20,20] deadlocksLogged=0`.
      - Migration order `[PASS]` for all three services.
      - 400 error log lines: `200 x Microsoft.EntityFrameworkCore.Update: DbUpdateException` plus their
        failed commands, all expected cart unique violations, now over two cart passes.
  - Verification on `75fe29c`:
    - `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`, per project
      unchanged (Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2,
      ShoppingCart.API 1, ShoppingCart.API.Tests 1, Orders.API.Tests 1).
    - `dotnet test MangoAspire.sln` → all `Passed!`: Products 83, ShoppingCart 24, Orders 11,
      Mango.Infrastructure 35, EventBus.RabbitMQ 11, Orchestrators 68, Coupons 43, ChatAgent 217,
      Payments 2. Total 494, 0 failed.
    - `dotnet format --verify-no-changes --include <the 3 changed .cs files>` → exit 0.
    - `./scripts/sync-agent-harness.ps1 -Check` → `harness check: OK`.
- 2026-12-05 (lead): CI's `.NET build & test` failed on #54 and then on master `cf97aba`:
  `OrdersDbContextTests.HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse`
  was `True` on GitHub only. Root cause: `OrdersDbContext.OnModelCreating` sets the process-wide
  `Npgsql.EnableLegacyTimestampBehavior` switch, and the provider's type mapping reads it before
  `OnModelCreating` runs. When an InMemory Orders test builds the model first, the switch is already on
  for the first Npgsql model, `DateTime` maps differently and the snapshot comparison reports changes.
  Proof (scratch probe): Npgsql model first -> `pending=False`; switch set first -> `pending=True`;
  switch set then reset -> `pending=False`. Fix (test only): the model tests run in a non-parallel
  collection (after the parallel ones) and reset the switch to what the service and dotnet-ef see.
  Red: with only the collection, the test failed 3/3 locally with CI's exact failure; green: 22/22 in
  5 runs, and 2/2 alone. PR #54 merged as `cf97aba`; status completed, spec shipped. AC-17 (the stale
  admin form message) is still a manual browser check.
