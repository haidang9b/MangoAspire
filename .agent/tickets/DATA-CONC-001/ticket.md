---
id: DATA-CONC-001
kind: bug
status: awaiting_approval
priority: high
createdUtc: 2026-12-04T17:25:00Z
updatedUtc: 2026-12-04T17:50:00Z
completedUtc: null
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
1. **Products.API:** `Product.Version` (`uint`, `IsRowVersion()`) is mapped by Npgsql to the `xmin`
   system column, so every `UPDATE`/`DELETE` of a product carries `WHERE xmin = @original`.
   - `ReserveProductStock` / `ReleaseProductStock`: on `DbUpdateConcurrencyException`, detach the
     stale products, wait a short jittered delay, then re-read, re-check and re-apply, up to 5
     attempts. Reserve still conflicting → publish the existing `StockReservationFailedEvent` (the
     saga compensates). Release still conflicting → rethrow (dead-lettered, not marked processed;
     release has no failure event).
   - `UpdateProduct`: a conflict becomes `DataVerificationException` (400) instead of a 500.
   - Migration `20261204174616_AddProductRowVersion`: model-only, emits no SQL.
2. **ShoppingCart.API:** unique index `ix_cart_headers_user_id`. Migration
   `20261204172822_AddUniqueCartUserIndex` first deletes duplicate carts, keeping the most recently
   written one per user. `UpsertCart` recovers from the unique violation of a concurrent first add by
   reloading the winning cart and applying the line to it.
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
  - `ReleaseProductStockTests`: `..._When_ConcurrentReservation_Then_RetriesAndReleasesOntoFreshStock`,
    `..._When_ConflictPersistsOnEveryAttempt_Then_ThrowsDbUpdateConcurrencyException`.
  - `UpdateProductTests.HandleAsync_When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsReservation`.
  - `UpsertCartTests.HandleAsync_When_CartCreatedConcurrently_Then_AddsLineToThatCart`.
- Fails before / passes after: with the `origin/master` handlers restored (plus a `MaxAttempts`
  stub so the tests compile), `dotnet test tests/Services/Products.API.Tests` →
  `Failed!  - Failed:     6, Passed:    15, Skipped:     0, Total:    21` (all six new handler
  tests); with the fix → `Passed!  - Failed:     0, Passed:    21`.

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
- **Cart clean-up deletes data.** Users with duplicate carts lose the lines of the carts not kept.
  That only affects carts created by the race. `Down` drops the index but cannot restore rows.
- **Migration lock.** `AddUniqueCartUserIndex` takes `SHARE ROW EXCLUSIVE` on `cart_headers` for the
  migration's transaction: cart writes wait during the deploy; reads continue.
- **Bounded retries.** Under a burst on one product, a reservation can still exhaust its 5 attempts
  with stock left, and its order is cancelled (under-sell, never over-sell). Measured: 30 parallel
  reservations on stock 10 sold all 10 with 0 exhausted, in two runs.
- **Release dead-letter.** A release that exhausts its attempts is dead-lettered for manual replay.
  Measured: 10 parallel releases all applied.
- **`DeleteProduct`** now also checks `xmin`: a reservation landing between its read and its delete
  returns a 500 (`DbUpdateConcurrencyException`). The window is milliseconds; left unhandled.
- **Merge overlap with SEC-XSS-001** in `UpdateProduct.cs`: this branch only touches the handler's
  `SaveChangesAsync` and the usings, not the validator.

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
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — `dotnet test MangoAspire.sln`: 355
        passed, 0 failed (no SPA change, so no pnpm run)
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
  docs(memory) ticket + memory · `7fa10a3` fix(products) regenerate migration after rebase · the
  ticket update that follows them
- PRs:
- Files:
  - Products.API: `Entities/Product.cs`, `Data/EntityTypeConfigurations/ProductConfiguration.cs`,
    `Features/Products/{ReserveProductStock,ReleaseProductStock,UpdateProduct}.cs`,
    `Data/Migrations/20261204174616_AddProductRowVersion*.cs`, `ProductDbContextModelSnapshot.cs`
  - ShoppingCart.API: `Data/ShoppingCartDbContext.cs`, `Features/Carts/UpsertCart.cs`,
    `Data/Migrations/20261204172822_AddUniqueCartUserIndex*.cs`, `ShoppingCartDbContextModelSnapshot.cs`
  - Orders.API: `Data/EntityTypeConfigurations/OrderHeaderConfiguration.cs`,
    `Data/Migrations/20261204172944_AddOrderHeaderUserIdIndex*.cs`, `OrdersDbContextModelSnapshot.cs`
  - Tests: `tests/Services/Products.API.Tests/Data/{ProductDbContextTests,ConflictingWriteInterceptor}.cs`,
    `.../Features/Products/{Reserve,Release}ProductStockTests.cs`, `UpdateProductTests.cs`;
    `tests/Services/ShoppingCart.API.Tests/Data/ShoppingCartDbContextTests.cs`,
    `.../Features/Carts/UpsertCartTests.cs`; `tests/Services/Orders.API.Tests/Data/OrdersDbContextTests.cs`
- Docs: none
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
  cancelled. Release has no failure event, so it rethrows and the message is dead-lettered for
  replay.
- **`UpdateProduct` conflict → `DataVerificationException` (400)**, the existing business-error
  mapping, rather than a new 409 path in `GlobalExceptionHandler` (shared infrastructure, out of
  scope).
- **Duplicate-cart clean-up keeps the cart with the smallest `age(xmin)` over its header and lines.**
  `cart_headers` has no timestamp, so that age (the newest transaction to touch the cart) stands in
  for "most recently updated", with the id as a tie-break. Rejected: merging duplicate carts (more
  SQL; the brief asked to keep one), and keeping the cart with most lines (not "most recent").
- **The clean-up uses a temp table (`ON COMMIT DROP`) and three statements, not one statement with
  data-modifying CTEs**, so the loser set is computed once and the `ON DELETE CASCADE` foreign key on
  `cart_details` never meets rows already deleted in the same statement.
- **`LOCK TABLE cart_headers IN SHARE ROW EXCLUSIVE MODE`** at the start of that migration stops a
  running instance from inserting a duplicate between the clean-up and `CREATE UNIQUE INDEX`.
- **Indexes are configured where each service already configures entities:** inline in
  `ShoppingCartDbContext.OnModelCreating`, and a new `OrderHeaderConfiguration` in Orders
  (`EntityTypeConfigurations/`, as Products and Orders do). `OrderHeader.cs` is untouched because
  SEC-PCI-001 edits it.
- **Model tests use each service's design-time factory** (`UseNpgsql(...).UseSnakeCaseNamingConvention()`),
  the configuration the migrations are generated from, and read `IDesignTimeModel`.

## Gotchas
- `IdentifiedBehavior` runs outside `TxBehavior` and calls `SaveChangesAsync` on the same scoped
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
- Should the admin product form round-trip `Version`, so an edit based on stale stock is refused
  rather than overwriting reservations made while the form was open? That needs the DTO, the SPA and
  Mango.Web forms (SEC-XSS-001 territory). Not done here.
- Saga-state concurrency (the backlog's "and to the saga state") is REL-SAGA-001's, per the brief.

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
