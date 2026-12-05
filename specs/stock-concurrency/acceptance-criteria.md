# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"Race harness" below is the real-PostgreSQL scratch harness from the ticket's Session Log
(2026-12-04, review re-run): a throwaway `pgvector/pgvector:pg18` container, the real handlers
driven through Identified → Logging → Validation → Tx, run with `RACE_PG_PORT=46448 dotnet run --no-build`.
It is not committed (TEST-INT-001). Unit test runs were repeated for this spec on 2026-12-05.

**After the master merges (2026-12-05, `2f1e5ee`, then REL-SAGA-001 in `51d248f`):** the race
harness above ran on the branch *before* REL-OUTBOX-001 merged; its lines are marked "pre-merge".
Since the merge, every reservation also writes its event to `outbox_messages` in a second save, and
`IdentifiedBehavior` inserts the processed message inside the transaction before the handler.

"Merged-code harness" is a rebuilt scratch harness (not committed; scratch project
`dataconc-racecheck-merged`), run on 2026-12-05 against tree `aa0093d`. It drives the real handlers
through each service's own `AddServices` pipeline (Logging → Validation → Tx → Identified for
Products), against a throwaway `pgvector/pgvector:pg18` container `dataconc-check-29384616` on
127.0.0.1:50940, removed afterwards. Command: `RACE_PG_PORT=50940 dotnet run --no-build`. It counts
events as `outbox_messages` rows and ends with `ALL CHECKS PASSED`. It was run again against tree
`75fe29c` (first-cart savepoint), extended with the cart races at EF auto-savepoints off, on container
`dataconc-check-343918188` (127.0.0.1:42779, removed afterwards): every check passed again, with
`ALL CHECKS PASSED`; lines from that run are cited with port 42779. AC-6 (e2e) and AC-17
(browser) stay open for the lead. Unit runs: `dotnet test MangoAspire.sln` on the same trees.

## Stock reservation

- [x] AC-1: Given a product with 1 unit in stock, when two checkouts reserve 1 unit of it at the
  same moment, then exactly one reservation succeeds, `available_stock` ends at 0, and the service
  publishes (through its outbox) one `StockReservedEvent` and one `StockReservationFailedEvent`.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_ConcurrentReservationTakesLastUnit_Then_PublishesFailedEventAndDoesNotOversell` (asserts the single stored outbox row is the `StockReservationFailedEvent`).
    Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `[PASS] exactly one of two succeeded, stock 0, one StockReserved + one StockReservationFailed outbox row in 25/25 rounds` (pre-merge: the same in 25/25).
- [x] AC-2: Given a product with 10 units, when 30 checkouts reserve 1 unit each in parallel, then
  the number of successful reservations equals 10 minus the final stock, and stock never goes below 0.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `successes=10 finalStock=0 conflictsRetried=76 exhausted=0 reservedRows=10 failedRows=20` -> `[PASS] no oversell: successes == 10 - final stock, stock >= 0`, `[PASS] one outbox event per reservation, matching its outcome`. (Pre-merge: `conflictsRetried=51`.)
- [x] AC-3: Given another checkout commits a reservation of the same product between a
  reservation's read and its save, when the reservation saves, then it re-reads the committed stock
  and reserves from that value (10 − 3 − 4 = 3, not 10 − 4), publishing `StockReservedEvent` once
  (one outbox row; the conflicting attempt leaves none).
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_ConcurrentReservationLeavesEnoughStock_Then_RetriesAndReservesFromFreshStock` (asserts exactly one stored outbox row).
    Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `conflictsRetried=76` in the 30-way race (pre-merge `conflictsRetried=51`).
- [x] AC-4: Given the product changes on every attempt, when a reservation has conflicted 5 times,
  then it publishes `StockReservationFailedEvent` (one outbox row, no `StockReservedEvent`), returns
  a failed result, leaves the stock unchanged and leaves no pending change in the context (the
  failure event's save must not replay the stale decrement).
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_ConflictPersistsOnEveryAttempt_Then_PublishesFailedEventAfterMaxAttempts`.
    Red check on the merged tree: enqueueing `StockReservedEvent` before the stock save (master's single-save order) fails this test and the AC-1, AC-3 and AC-5 tests with `should have single item but had` (`Failed: 4, Passed: 4` in `ReserveProductStockTests`).
- [x] AC-5: Given a reservation whose save failed with a transient error, when the execution
  strategy re-runs it on the same context, then the stock is decremented once, not twice.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_ReRunOnSameContextAfterTransientSaveFailure_Then_DecrementsStockOnce` (also asserts one outbox row).
    Master's `TxBehavior` also clears the change tracker per attempt: xUnit `HandleAsync_When_ExecutionStrategyRetriesAFailedAttempt_Then_RetryStartsWithACleanChangeTracker`.
- [ ] AC-6: Given a customer whose cart is empty and a product in stock, when they add it to the
  cart and check out, then the checkout completes through payment; and when a checkout asks for more
  than the stock, then it stops at stock reservation.
  - Not yet re-verified after the master merge: the checkout now runs through the outbox relay.
    Pre-merge: `pnpm --dir tests/e2e test` -> "47 passed" (the lead's run against this branch
    before the merge): "a checkout through the cart completes and counts as payment succeeded",
    "a checkout for more than the stock stops at stock reservation". Re-run
    `pnpm --dir tests/e2e test` on the merged branch. Unit, merged tree:
    `HandleAsync_When_StockAvailable_Then_DecreasesStockAndPublishesEvent`,
    `HandleAsync_When_StockInsufficient_Then_ReturnsErrorAndPublishesFailedEvent`.
- [x] AC-22: Given a reservation of two products where the second product changes between the
  reservation's read and its save (the first product's `UPDATE` matches, the second's does not),
  when the reservation retries, then the first product is decremented once, not twice, and one
  `StockReservedEvent` is written; this holds whether or not EF's automatic savepoints are enabled.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `[PASS] no double decrement: A=9, B=8, one StockReservedEvent in 5/5 rounds`, with EF auto-savepoints on and with them off.
    Red on the handler before `28b2044` (no explicit savepoint), auto-savepoints off: `round 1: conflictsRaised=1 result=reserved A=8 (expect 9) B=8 (expect 8: 1 competing + 1 ours) StockReservedEvent rows=1` -> `[FAIL] no double decrement: A=9, B=8, one StockReservedEvent in 0/5 rounds`.

## Stock release

- [x] AC-7: Given a product, when 30 releases of it run in parallel, then every release is applied,
  none fails, and `IdentifiedBehavior` records one processed message per release.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `errors=0 stock=30 processedMessagesRecorded=30` -> `[PASS] every release applied`, `[PASS] IdentifiedBehavior recorded one processed message per release (inside the transaction)`.
- [x] AC-8: Given a release that was already applied, when the same message `Id` is delivered
  again, then the stock is not increased a second time.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Mango.Infrastructure.Tests `Passed: 35`, Products.API.Tests `Passed: 83`. xUnit `HandleAsync_When_CommandAlreadyProcessed_Then_ReturnsTypedDefaultWithoutRunningHandler` (a recorded Id never reaches the handler) and `AddServices_When_Registered_Then_IdentifiedBehaviorRunsInsideTheTransaction` (Products.API.Tests: the behaviour is registered for every Products command).
    Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `stock=2; first delivery Data=True; second delivery: returned Data=False IsError=False` -> `[PASS] a redelivered release (same Id) is applied once`, `[PASS] the duplicate is acknowledged without an exception` (pre-merge it threw `InvalidCastException`, fixed on master by REL-OUTBOX-001).
- [x] AC-9: Given a product with 10 units, when 20 releases and 20 reservations of it run at once,
  then the final stock equals 10 + released − successfully reserved, no release fails, and each
  reservation's event matches its outcome.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build`, five runs -> `releaseErrors=0 reserved=18 stock=12 exhausted=2`, `reserved=14 stock=16 exhausted=6`, `reserved=15 stock=15 exhausted=5`, `reserved=17 stock=13 exhausted=3` twice; each run `[PASS] stock == 10 + releases - successful reservations, no release failed` and `[PASS] reservation outbox events match outcomes (one row each)`.
- [x] AC-10: Given two products, when 20 releases of both run in parallel, half listing them in the
  opposite order, then every release succeeds and no deadlock occurs.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `errors=0 stocks=[20,20] deadlocksLogged=0` -> `[PASS] every release succeeded, no deadlock`.

## Admin product edits

- [x] AC-11: Given a product, when it is read as a `ProductDto` (`GetProducts` and `GetProductById`
  both project it), then its `version` equals the row's `xmin`.
  - Evidence: race harness (pre-merge; `GetProducts`, `GetProductById` and the `xmin` mapping are unchanged by the merge) `RACE_PG_PORT=46448 dotnet run --no-build` -> `form opened: stock=10 version=1985 (products.xmin=1985)` -> `[PASS] ProductDto.Version is the row's xmin`.
- [x] AC-12: Given an admin opened the product form at version V and a checkout has since reserved
  stock, when `PUT /api/products` is sent with `version` V, then the update is refused with a
  `DataVerificationException` "This product changed since you opened it. Reload it and try again."
  (which `GlobalExceptionHandler` returns as HTTP 400), and the stored product, stock included, is
  unchanged.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_FormVersionIsStale_Then_ThrowsDataVerificationExceptionAndKeepsStock`.
    Race harness (pre-merge; `UpdateProduct`'s handler is unchanged by the merge) `RACE_PG_PORT=46448 dotnet run --no-build` -> `save stale form with version: refused: This product changed since you opened it. Reload it and try again.; stock 7`.
- [x] AC-13: Given an admin opened the form at the product's current version, when they save with
  that `version`, then the product is updated.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_FormVersionIsCurrent_Then_UpdatesProduct`.
    Race harness (pre-merge) `RACE_PG_PORT=46448 dotnet run --no-build` -> `save reloaded form (version 1987): ok; stock 15`.
- [x] AC-14: Given a caller that sends no `version` (Mango.Web's admin form), when it updates a
  product, then the product is updated with the sent values, as before this change.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_ProductExists_Then_UpdatesValuesAndReturnsTrue` (command without `Version`).
    Race harness (pre-merge) `RACE_PG_PORT=46448 dotnet run --no-build` -> `save without version (Mango.Web-style caller): ok; stock 9`.
- [x] AC-15: Given an update sent without `version`, when a checkout reserves stock between the
  update's read and its save, then the update is refused with a `DataVerificationException` and the
  reservation and the old values are kept.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsReservation`.
- [x] AC-16: Given a checkout reserves stock between a delete's read and its save, when
  `DELETE /api/products/{id}` saves, then it is refused with a `DataVerificationException` (HTTP 400
  through `GlobalExceptionHandler`, not a 500), and the product and the reservation are kept.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Products.API.Tests `Passed: 83`, Failed: 0. xUnit `HandleAsync_When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsProduct`.
- [ ] AC-17: Given an admin opens a product's edit form on `/admin/products`, when they save, then
  the `PUT /api/products` body carries the `version` of the product as loaded; and when the API
  refuses it as stale, the modal shows the API's message "This product changed since you opened it.
  Reload it and try again." (since the master merge; before it, the generic `common.error`).
  - Not yet verified on a running stack. After the merge, `pnpm --dir src/UI/mango-ui lint` -> exit 0
    and `pnpm --dir src/UI/mango-ui build` -> `built in 356ms`; they show only that the code
    type-checks. Code path: `UpdateProduct` throws `DataVerificationException` with that message ->
    `GlobalExceptionHandler` answers 400 with `ResultModel<string>` (`errorMessage`) ->
    `useApiClient`'s interceptor passes non-401 errors through -> `ProductFormModal`'s `catch`
    (SEC-XSS-001) shows `err.response.data.errorMessage`. SEC-XSS-001 left the same modal path
    (its AC-7) to a manual check, so this one stays manual too: on the running stack, open
    `/admin/products`, edit a product and save with DevTools open; check the `PUT` body's `version`
    equals the `version` in the products `GET` response. Then reserve stock for that product (a
    checkout), save the still-open form again, and check the `PUT` answers 400 and the modal shows
    the API's message.

## Carts

- [x] AC-18: Given a user with no cart, when 2 to 10 add-to-cart commands for that user arrive at
  the same moment, then all succeed, the user has exactly one `cart_headers` row, and every line is
  in that cart.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` (with `UpsertCart` detaching only its cart entries, `aa0093d`) -> `[PASS] all 10 requests succeeded, one cart, 10 lines in 10/10 rounds`, `[PASS] both requests succeeded, one cart, total count 2 in 10/10 rounds`.
    `dotnet test MangoAspire.sln` on the merged tree -> ShoppingCart.API.Tests `Passed: 24`, Failed: 0. xUnit `HandleAsync_When_CartCreatedConcurrently_Then_AddsLineToThatCart`, and `HandleAsync_When_CartCreatedConcurrently_Then_KeepsOtherPendingChanges` (the recovery keeps a pending outbox message; red with `ChangeTracker.Clear()`).
    Merged-code harness `RACE_PG_PORT=42779 dotnet run --no-build` on `75fe29c` (explicit first-cart savepoint, exact two-entity detach) -> the same two `[PASS]` lines with EF auto-savepoints on and off (AC-23).
- [x] AC-19: Given the ShoppingCart migrations are applied, when a second cart header is inserted
  for a user who already has one, then PostgreSQL rejects it on the unique index
  `ix_cart_headers_user_id`.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `CREATE UNIQUE INDEX ix_cart_headers_user_id ON public.cart_headers USING btree (user_id)`. Race harness (pre-merge; the migration is byte-identical after the merge) `RACE_PG_PORT=46448 dotnet run --no-build` -> `CREATE UNIQUE INDEX ix_cart_headers_user_id ON public.cart_headers USING btree (user_id)`, `duplicate insert: SqlState=23505 ConstraintName=ix_cart_headers_user_id`.
    xUnit `CartHeaderUserIdIndex_When_ModelBuiltWithNpgsql_Then_IsUnique`.
- [x] AC-20: Given users with several carts each, when the `AddUniqueCartUserIndex` migration runs,
  then each user keeps one cart (the one with a coupon, then the one with most lines, then the
  lowest id), the other carts' lines move into it with counts per product summed and capped at 100,
  the emptied duplicate headers are deleted, and other users' carts are untouched.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build`, applied alone on a database at master over two duplicate carts -> `duplicate-cart user carts=1 total=5; CREATE UNIQUE INDEX ix_cart_headers_user_id ON public.cart_headers USING btree (user_id)`. Race harness (pre-merge; `20261204172822_AddUniqueCartUserIndex.cs` has the same blob, `16c59f3`, before and after the merge) `RACE_PG_PORT=46448 dotnet run --no-build` over seeded duplicates -> `[PASS] one cart per user: coupon first, then most lines, then lowest id`, `[PASS] duplicates' lines merged into the kept cart (counts summed per product, capped at 100); other carts untouched`.

- [x] AC-23: Given EF's automatic savepoints are disabled on the ShoppingCart context, when 2 to 10
  first add-to-cart commands for a user with no cart arrive at the same moment, then all succeed,
  the user has exactly one cart, and every line is in it (the handler rolls back to its own
  savepoint after the unique violation instead of continuing in an aborted transaction).
  - Evidence: Merged-code harness `RACE_PG_PORT=42779 dotnet run --no-build` -> `[PASS] all 10 requests succeeded, one cart, 10 lines in 10/10 rounds` and `[PASS] both requests succeeded, one cart, total count 2 in 10/10 rounds`, both under "(EF auto-savepoints OFF)".
    Red on `UpsertCart` before `5c408b0` (no explicit savepoint), auto-savepoints off: `errors: 90; first: PostgresException SqlState=25P02: 25P02: current transaction is aborted, commands ignored until end of transaction block` -> `[FAIL] all 10 requests succeeded, one cart, 10 lines in 0/10 rounds`; and `errors: 10; first: PostgresException SqlState=25P02` -> `[FAIL] both requests succeeded, one cart, total count 2 in 0/10 rounds`.

## Orders

- [x] AC-21: Given the Orders migrations are applied, then `order_headers` has a non-unique index
  `ix_order_headers_user_id` on `user_id`.
  - Evidence: `dotnet test MangoAspire.sln` on the merged tree -> Orders.API.Tests `Passed: 11`, Failed: 0. xUnit `OrderHeaderUserIdIndex_When_ModelBuiltWithNpgsql_Then_ExistsAndIsNotUnique`.
    `dotnet ef migrations script --project src/Services/Orders.API/Orders.API.csproj --startup-project src/Services/Orders.API/Orders.API.csproj` on the merged tree -> `CREATE INDEX ix_order_headers_user_id ON order_headers (user_id);`.

## Non-functional
- [x] Performance: 30 parallel reservations of one product with 10 units sell all 10, with no
  reservation running out of attempts.
  - Evidence: Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` -> `successes=10 finalStock=0 conflictsRetried=76 exhausted=0` -> `[PASS] all 10 sold, no reservation ran out of attempts` (pre-merge `conflictsRetried=51`; more retries, same outcome).
- [ ] Performance: by-user cart and order queries use `ix_cart_headers_user_id` and
  `ix_order_headers_user_id` instead of scanning the table.
  - Not yet verified: on a database with enough rows that the planner prefers an index, run
    `EXPLAIN SELECT * FROM cart_headers WHERE user_id = '<id>'` and the same on `order_headers`,
    and check for an Index Scan on each index.
- [x] Data integrity: `products` gains no physical column, so the Debezium CDC payload is unchanged,
  and the row-version migration emits no DDL.
  - Evidence: race harness (pre-merge) `RACE_PG_PORT=46448 dotnet run --no-build` -> `[PASS] products table has no physical xmin/version column (CDC payload unchanged)`.
    `dotnet ef migrations script --project src/Services/Products.API/Products.API.csproj --startup-project src/Services/Products.API/Products.API.csproj` on the merged tree -> for `20261204174616_AddProductRowVersion` only `INSERT INTO "__EFMigrationsHistory" … VALUES ('20261204174616_AddProductRowVersion', '10.0.15');`.
    xUnit `ProductVersion_When_ModelBuiltWithNpgsql_Then_IsXminConcurrencyToken`.
- [x] Data integrity: the Products, ShoppingCart and Orders models match their latest migrations.
  - Evidence: `dotnet ef migrations has-pending-model-changes --project X --startup-project X` for Products.API, ShoppingCart.API and Orders.API on the merged tree -> `No changes have been made to the model since the last migration.` (each).
    xUnit `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse` (one per service).
- [x] Security: no new endpoint, route or gateway change.
  - Evidence: `git diff --name-only origin/master...HEAD -- 'src/Services/*/Routes' src/Gateway src/Mango.AppHost | wc -l` -> `0`.
- Accessibility: not applicable; no new UI. The product form only sends one more field.
- [x] Data integrity: this PR's migrations apply both on an empty database and on one already at
  master. They keep their ids, which sort before master's newer `AddOutbox` /
  `MoveIntegrationEventLogToOutbox`, and touch different tables.
  - Evidence: `dotnet ef migrations list --no-connect` per service -> `20261204174616_AddProductRowVersion` before `20261204181500_AddOutbox`, `20261204172822_AddUniqueCartUserIndex` before `20261204181457_AddOutbox`, `20261204172944_AddOrderHeaderUserIdIndex` before `20261204181508_MoveIntegrationEventLogToOutbox`.
    Merged-code harness `RACE_PG_PORT=50940 dotnet run --no-build` on real PostgreSQL -> `products pending at master: 20261204174616_AddProductRowVersion`, `shoppingcart pending at master: 20261204172822_AddUniqueCartUserIndex`, `orders pending at master: 20261204172944_AddOrderHeaderUserIdIndex`, each applied by `MigrateAsync` with a `[PASS]`.
    Scratch probe calling the real `NpgsqlMigrator.PopulateMigrations` (not committed) -> `[Products] database at master (20261204181500_AddOutbox applied, ours not): to apply = 20261204174616_AddProductRowVersion`, `[ShoppingCart] database at master (20261204181457_AddOutbox applied, ours not): to apply = 20261204172822_AddUniqueCartUserIndex`, `[Orders] database at master (20261204181508_MoveIntegrationEventLogToOutbox applied, ours not): to apply = 20261204172944_AddOrderHeaderUserIdIndex`; for an empty database each service applies every migration in id order.

## Out of scope (reminder)
- Saga-state concurrency (REL-SAGA-001) and an atomic conditional decrement for reservations.
- Concurrent adds of the same product to an existing cart (`AddOrIncrementLineAsync`).
- Sending `version` from Mango.Web. (The SPA now shows the API's stale-form message through
  SEC-XSS-001's `catch`, with no change in this PR.)
- A 409 status. (`IdentifiedBehavior` fixes and publishing `StockReservedEvent` after commit came
  from master through REL-OUTBOX-001; this PR only adapts the reservation to the outbox.)
- Reversing the cart merge on `Down`.
