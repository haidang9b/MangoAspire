# Checkout Saga (`Mango.Orchestrators`)

Orchestration-based saga (**not** choreography) coordinating a distributed checkout transaction
across `Orders.API`, `Products.API` and `Payments.API` over RabbitMQ.
Human-facing doc: `docs/CHECKOUT_SAGA.md`.

## Components (`src/Services/Mango.Orchestrators/`)

- `Sagas/CheckoutSagaOrchestrator.cs` (+ `ICheckoutSagaOrchestrator`) — the coordinator; publishes
  commands and reacts to events.
- `Entities/CheckoutSagaState.cs` — persisted state (`EntityBase<Guid>`): `Id` (= the
  `CorrelationId`), `CartId`, `SourceEventId?` (the `Id` of the `CartCheckedOutEvent`; null on rows from
  before REL-SAGA-001), `OrderId?`, `UserId`, `ContextData` (JSON of `CartCheckedOutEvent`,
  PascalCase keys),
  `StatusId` (`OrderStatus` enum, declared in `Enums/CheckoutStatus.cs`; stored as int, so new values
  are appended only), `UpdatedDate`, `Version` (`xmin` concurrency token). `CartCreated` and
  `PaymentInitiated` are never set.
- `Repositories/SagaRepository.cs` — persistence to `SagaDbContext` (Postgres
  `sagaorchestratorsdb`): `GetAsync`, upsert `SaveAsync`, `FindBySourceEventIdAsync`, and
  `TryStartAsync` for the guarded insert. This service intentionally uses a repository, unlike the rest of the codebase.
- `Sagas/SagaCommandId.cs` — deterministic ids for published commands (see Idempotency).
- `IntegrationHandlers/*` — thin adapters mapping each subscribed event to one orchestrator method.
  Subscriptions are wired in `Program.cs`.

## Flow

`CartCheckedOutEvent` → `CreateOrderCommand` → `OrderCreatedEvent` → `ReserveProductStockCommand`
→ `StockReservedEvent` → `CreatePaymentCommand` → `PaymentSucceededEvent` → `CompleteOrderCommand`
(status Completed).

Correlation is carried by the saga `Id`, propagated as `CorrelationId` on every command and event.

Note the order: the order is created **before** stock is reserved.

## Publishing (transactional outbox, REL-OUTBOX-001)

- Every saga hop (Payments too, since REL-PAY-001) writes its message to `outbox_messages` through `IOutbox`
  (`Mango.Infrastructure/Outbox/`); `OutboxRelay<TDbContext>` publishes after commit. Human doc:
  `docs/EVENT_BUS.md`, section "Transactional outbox".
- **Orchestrator ordering matters:** `await outbox.EnqueueAsync(cmd)` must come *before*
  `sagaRepository.SaveAsync(saga)` / `TryStartAsync(saga)`. Enqueueing only adds to the change
  tracker; the repository's `SaveChangesAsync` (same scoped `SagaDbContext`) writes state + command
  atomically. Enqueue after the save and the command is silently never written.
- Outbox PK = the event's own `Id`. `EnqueueAsync` skips an Id that is already tracked or stored,
  until the row is pruned (1 day). The orchestrator no longer relies on that: a replayed step
  enqueues nothing (see Idempotency).
- REL-OUTBOX-001 reached master before REL-SAGA-001; a build between the two has random command Ids
  and no guards, so a redelivered `OrderCreatedEvent`/`StockReservedEvent` re-runs the step (stock
  reserved or payment charged twice). REL-SAGA-001 closes that window.
- Payments.API (`paymentdb`, REL-PAY-001) enqueues its result event with `Id = payment.Id`; see
  Idempotency → Payments.
- Delivery is at least once with the original event `Id`; Orders/Products de-duplicate via
  `IdentifiedBehavior` (registered inside the transaction since the REL-OUTBOX-001 review); the
  orchestrator de-duplicates by saga status (REL-SAGA-001).
- Unroutable publishes (no queue bound yet) throw and are retried by the outbox at `RetryMaxDelay`,
  never marked Failed (a warning per attempt), except routing keys listed in
  `EventBus:UnroutableEvents` (none today; Orders listed `OrderCancelledEvent` until Coupons.API
  subscribed to it in BUG-COUPON-001).

## Payment data (SEC-PCI-001)

- The card stops at ShoppingCart's `CheckoutHandler`, which publishes a random `PaymentToken`
  (`tok_…`, never derived from the card) and `CardLast4` instead. The HTTP checkout contract still
  takes the card, so no client changed.
- Events, `ContextData`, outbox rows, Orders (`CardLast4` only) and Payments (token only) hold no
  card data. The saga persists the whole event, and every outbox row stores its message serialised
  by runtime type (`CreateOrderCommand` nests the event), so any field added to it is stored too.
- `PaymentToken` is deliberately optional (not `required`) so pre-change rows and messages still
  deserialise. Scrubbed rows are not like new ones: they have no token and can never pay. At the
  payment step `OnStockReservedAsync` sends them down the payment-failure compensation
  (`PaymentFailed`, reason "Saga started before SEC-PCI-001: no payment token"), and Payments
  declines a token-less `CreatePaymentCommand` with `PaymentFailedEvent` rather than a validation
  error, because a validation error dead-letters the message and strands the reserved stock.
  It is one guarded transition `OrderCreated` → `PaymentFailed` (no intermediate `StockReserved`
  row): `TransitionAsync`'s `chooseStep` overload picks the target status and commands from the
  loaded saga on each attempt, so the release/cancel use the usual step ids, retry on `xmin`, and a
  replay is a no-op.
- Pre-change dead-letter queues need a manual purge after deploy; steps in `docs/CHECKOUT_SAGA.md`.
  Outbox rows written before the token (master between REL-OUTBOX-001 and SEC-PCI-001) are
  scrubbed by `ScrubCardDataFromOutbox` (ShoppingCart, saga; the saga one also strips
  `CreateOrderCommand`'s nested `Event`). The relay alone would not: Failed rows keep `content` 7
  days and unroutable Pending rows are never pruned. Keys are PascalCase (outbox uses default
  `System.Text.Json` options); a scrubbed Pending row is published as a token-less message.
- **`jsonb` rejects `\u0000`** (System.Text.Json's escape for a NUL, which a checkout field can
  carry). Any SQL that casts these JSON text columns must not hit such a row: the three scrubs parse
  only rows whose text holds a card key (LIKE) and turn `\u0000` into U+FFFD first, setting
  escaped backslashes aside as chr(1) so a typed `\\u0000` survives.
- Migration order: `ReplaceCardDataWithLast4` / `ScrubCardDataFromContext` (`20261204172…`) sort
  before REL-SAGA-001's `…172753` and REL-OUTBOX-001's `…181…` and were kept that way. They touch
  other tables, and EF applies every unapplied migration in Id order, so a database already at
  master runs them after (checked on scratch Postgres). `ScrubCardDataFromOutbox` sorts last.

## Compensation

- Stock reservation fails → `CancelOrderCommand` → status `StockReservedFailed`.
- Payment fails → `ReleaseProductStockCommand` + `CancelOrderCommand` → status `PaymentFailed`.
- `Failed` is legacy: rows saved before CHECKOUT-HEALTH-001, when both failures wrote it. Their
  failure step is unrecoverable (both paths ran after `OrderCreated`).

## Idempotency (REL-SAGA-001)

Every message may be redelivered, late or out of order. Each step's status and commands commit
together (outbox), so a step runs at most once per saga and its commands go out at least once via
the relay. Human-facing detail: `docs/CHECKOUT_SAGA.md` → Idempotency.

- **Start:** a saga already started by the same event (`FindBySourceEventIdAsync`) → replay,
  ignored (its `CreateOrderCommand` was committed with it). Otherwise enqueue `CreateOrderCommand`,
  then `TryStartAsync`, which refuses a second saga for the same `SourceEventId` (unique index) or a
  second running-or-completed saga for the same `CartId` (partial unique index: status not in
  `FailedStatuses`, `source_event_id IS NOT NULL` so legacy rows are left out) and then clears the
  change tracker, dropping the enqueued command. Only a failed saga lets a cart retry; a completed
  checkout deletes its cart. Completed counts as blocking so a late replay of a refused
  double-submit cannot start a second order.
- **Guards:** expected status → enqueue the step's commands, then save the new status (one
  commit). Already in the new status → replay: nothing enqueued or saved (decided at the
  REL-OUTBOX-001 merge: re-enqueueing is a no-op while the outbox row exists and would re-send an
  already-confirmed command once it is pruned). Any other status → log at Information and return.
- **Concurrency:** `xmin` token. On a lost race `SagaRepository.SaveAsync` clears the change
  tracker (the stale entity and that attempt's outbox rows) and throws
  `DbUpdateConcurrencyException`; the orchestrator reloads, re-checks and re-enqueues, at most
  `MaxTransitionAttempts` (3). A race on the *same* step surfaces in Postgres as 23505 on
  `pk_outbox_messages` (same deterministic command Id), not as a concurrency exception; `SaveAsync`
  translates only that constraint (name read from the EF model) and `TryStartAsync` only the saga's
  two unique indexes; any other unique violation propagates (verified on a scratch Postgres 16).
- **Command ids:** UUID v5 of `CorrelationId` + step name. `IntegrationEvent.Id` has a public
  setter, so commands are built with `{ Id = SagaCommandId.For(...) }`. Never rename a step.
  Orders.API keys `CompleteOrderCommand` on the `OrderId`, not the command id.
- **Payments.API** (REL-PAY-001, spec `specs/payment-idempotency/`): the `paymentdb.payments` row is
  the idempotency record, keyed by checkout (`ix_payments_correlation_id`, `ix_payments_order_id`),
  not by message Id, so no `IdentifiedBehavior` there (Logging → Validation → Tx). `ProcessPayment`
  looks up → claims (insert `Pending` after savepoint `process_payment_claim`) → charges → records
  outcome + outbox row in one transaction. Only 23505 on those two index names is a lost race (read
  the winner, treat as repeat); anything else propagates. Exact repeat → recorded result, nothing
  enqueued; differing amount/order/correlation → `DataVerificationException` (dead-lettered).
  Gotcha: any new decline path in `ProcessPayment` (e.g. BUG-COUPON-001's) must run after the claim
  and go through `DeclineAsync`, or its repeats are declined again and nothing is recorded. The
  claim-race tests fake 23505 with an interceptor (EF InMemory has no unique indexes); the real
  race is a TEST-INT-001 follow-up.
- **Gotchas:** `CheckoutSagaState.FailedStatuses` builds the partial index filter, so changing it
  (e.g. a new failure status) changes the model and needs a migration. A replay never re-sends, so
  a command lost by pre-outbox code, or an outbox row that ended `Failed`, is finished by hand.
  Migration `20261204172753_AddSagaIdempotency` sorts before `20261204181504_AddOutbox` though it
  merged after; EF applies it out of order on a database already at master (verified).

## Stock concurrency (`Products.API`)

- `Product.Version` (`uint`, `IsRowVersion()`) is mapped by Npgsql to the `xmin` system column: no
  physical column and no DDL, so the Debezium `products` payload is unchanged.
- `ReserveProductStock` retries a `DbUpdateConcurrencyException` (re-read, re-check, re-apply) up to 5
  times with jittered backoff, detaching tracked `Product`s at the start of every attempt. Out of
  attempts → `StockReservationFailedEvent` (normal compensation; under heavy contention this can
  under-sell, never over-sell).
- Its events go through the outbox in two saves inside `TxBehavior`'s transaction: the stock change
  is saved first, and only then is `StockReservedEvent` built, enqueued and saved. So a conflicting
  attempt has no outbox row to undo and the event is written once. Failure paths save the event
  themselves (no stock changed).
- Each stock save runs after an explicit savepoint (`reserve_product_stock`), rolled back on a
  conflict. With several products one `UPDATE` can match while another misses; without the rollback
  the retry re-reads its own uncommitted decrement and takes the stock twice (seen on Postgres with
  EF's `AutoSavepointsEnabled` off). The same applies to any multi-row optimistic retry inside
  `TxBehavior`'s transaction, and to any handler that continues after a database error there: a
  Postgres error aborts the transaction (25P02 on the next command) until a savepoint rollback.
  `UpsertCart` takes its own savepoint (`upsert_cart_first_cart`) before a user's first-cart insert
  for that reason. Don't rely on EF's automatic savepoint for either.
- `ReleaseProductStock` is an atomic `ExecuteUpdateAsync` increment per product (id order), not a
  read-modify-write: it never conflicts. EF InMemory cannot run `ExecuteUpdate`, so it has no unit
  test; it was proven against Postgres.
- Admin edits: the `Version` on `ProductDto` → the optional `Version` on `UpdateProduct.Command` is
  set as the token's original value, so a stale admin form → `DataVerificationException` (400). Without it
  (Mango.Web), only the read→save window is checked. `DeleteProduct` conflict → 400 too.
- Gotcha: after a conflict the stale, decremented `Product`s must be detached before the give-up
  path saves `StockReservationFailedEvent` through the same `DbContext`, or that save replays the
  stale write (and conflicts again).
- Gotcha: `EnableRetryOnFailure` re-runs `TxBehavior`'s block, and so the handler, on the same
  `DbContext`. The handlers rely on `TxBehavior` rolling the attempt back and clearing the change
  tracker; `ReserveProductStock`'s `Product` detach is extra defence.
- Gotcha: `ChangeTracker.Clear()` also drops enqueued outbox messages. Use it only where that is
  the point (`TxBehavior` per attempt, `SagaRepository` on a lost race); a handler recovering from
  one failed save detaches only the entities in question (`UpsertCart` detaches exactly its
  rejected header and line after the unique-index violation).
- Un-jittered retries re-collide in lockstep: against Postgres, 30 parallel reservations of a
  stock-10 product sold only 6 with 3 plain attempts; 5 jittered attempts sold all 10.

## Business-invalid input and coupon uses (BUG-COUPON-001)

- A saga-step consumer must answer bad input with its failure event, never a validation error: a
  throw dead-letters the command and the saga waits for ever holding the stock. Payments declines
  no token, total <= 0 and an empty order id with `PaymentFailedEvent`; Products declines no items
  or a quantity <= 0 with `StockReservationFailedEvent`. Only a missing `CorrelationId` stays a
  validator rule. Reserve and release both sum a repeated product id (duplicate cart lines).
- Checkout refuses a total <= 0 up front, and counts the coupon use synchronously through
  Coupons.API's internal `POST /api/coupon-redemptions` (row lock on the coupon, unique per
  coupon + cart, re-counts a released cart). The give-back is Coupons.API consuming
  `OrderCancelledEvent` (which now carries `CartId` and `CouponCode`; `order_headers.cart_id`),
  de-duplicated by `IdentifiedBehavior`. There is deliberately no HTTP release endpoint: a shopper
  could un-count a completed order's use.
- Gaps: orphaned uses (ShoppingCart fails after Coupons counted the use and the shopper changes
  coupon or cart; or the saga dies before the order exists) stay counted; the planned fix is a
  sweeper releasing redemptions whose `cart_id` has no order. The redemption endpoint is reachable by
  any shopper token wherever Coupons' port is (accepted risk; needs a service-only policy, which
  SEC-AUTH-002's audience check does not give). The give-back key is safe only because REL-SAGA-002
  restores a cart under a new id; a restore that reused the id could lose one count.

## Read side

- `Features/CheckoutHealth/GetCheckoutHealth.cs` → `GET /api/checkout-health` (gateway route
  `checkout-health-route`), the service's only HTTP endpoint. Policy `Admin`, shared with Coupons.API
  (`src/Shared/Mango.Infrastructure/Extensions/AuthorizationOptionsExtensions.cs`): `mango` scope +
  `role` = admin, case-insensitive. Its tests are in `Mango.Orchestrators.Tests/Extensions/AdminPolicyTests.cs`.
  Feeds the SPA page `/admin/checkout-health`.
- A new `OrderStatus` value must also be mapped in that handler, or it only counts as checked out.
