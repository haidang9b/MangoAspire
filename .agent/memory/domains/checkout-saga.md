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
  are appended only: `CompletingOrder` = 9, `TimedOut` = 10), `UpdatedDate` (the time of the last
  save, stamped by the repository: a transition, but also a `CompletingOrder` report or a late reply
  to a `TimedOut` saga; filter stuck paid sagas on the status, not on it), `Version` (`xmin`
  concurrency token). `CartCreated` and `PaymentInitiated` are never set.
- `Repositories/SagaRepository.cs` — persistence to `SagaDbContext` (Postgres
  `sagaorchestratorsdb`): `GetAsync`, upsert `SaveAsync`, `FindBySourceEventIdAsync`, and
  `TryStartAsync` for the guarded insert. This service intentionally uses a repository, unlike the rest of the codebase.
  `SaveAsync` gets the saga with `FindAsync`: the orchestrator passes `GetAsync`'s tracked instance,
  so no SELECT; a re-query would not have refreshed it (or its `xmin`) either (PERF-API-001).
- `Sagas/SagaCommandId.cs` — deterministic ids for published commands (see Idempotency).
- `IntegrationHandlers/*` — thin adapters mapping each subscribed event to one orchestrator method.
  Subscriptions are wired in `builder.AddIntegrationEvents()` (`Extensions/IntegrationEventsExtensions.cs`),
  pinned by `IntegrationEventsExtensionsTests`; the saga services are registered in `AddServices`.

## Flow

`CartCheckedOutEvent` → `CreateOrderCommand` → `OrderCreatedEvent` → `ReserveProductStockCommand`
→ `StockReservedEvent` → `CreatePaymentCommand` → `PaymentSucceededEvent` → `CompleteOrderCommand`
(status `CompletingOrder`) → `OrderCompletedEvent` from Orders' outbox (status Completed,
REL-SAGA-002). Deploy Orders with or before the orchestrator, or sagas wait in `CompletingOrder`.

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
- `OutboxProcessor`'s `PruneAsync` still loads rows (500 per batch, hourly) to delete or redact them:
  `ExecuteDelete`/`ExecuteUpdate` would leave it untested on EF InMemory, so the switch waits for
  TEST-INT-001 (PERF-API-001 D5). A redacting `ExecuteUpdate` must also renew `concurrency_stamp`.
- Each outbox row also stores the enqueuing span's W3C trace context, so the relay publishes in the
  checkout's trace (BUG-TRACE-001): `.agent/memory/domains/observability.md`.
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

## Order lines (BUG-ORDER-001)

- `CartCheckedOutEvent.CartDetailsDto` carries `ProductName` and the unit `Price` (ShoppingCart's
  replica price, the one the subtotal uses); Orders copies both to `order_details`. Until then
  every line was stored with a null name and price 0: the columns existed since Orders' `Init`
  but nothing wrote them, and `GetOrderById` hid it behind "Unknown".
- Both optional, so older messages and saga rows still deserialise. A line without a name has an
  unknown price: the API sends `productName: null`, the SPA and Mango.Web show a placeholder and
  N/A. Old lines were not backfilled (Orders cannot read `productdb`; today's price is not the
  price paid).
- An orchestrator built before a new event field drops it when it re-serialises the event into
  `ContextData` and `CreateOrderCommand`, so deploy Orders and the orchestrator with or before
  ShoppingCart; the SPA and Mango.Web ship with Orders (an older client renders a null name blank).

## Compensation

- Stock reservation fails → `CancelOrderCommand` → status `StockReservedFailed`.
- Payment fails → `ReleaseProductStockCommand` + `CancelOrderCommand` → status `PaymentFailed`.
- Every failure transition (timeouts too) also enqueues `CheckoutFailedEvent` (id step
  `checkout-failed`) → ShoppingCart's `RestoreCart` (identified command; ShoppingCart has
  `IdentifiedBehavior` + `processed_messages` since REL-SAGA-002) rebuilds the cart checkout
  deleted: a new cart, or merged into the customer's current one (its coupon wins; lines capped at
  `CartDetails.MaxCount`; delisted/unknown products skipped). Not restored when the event's
  `CheckedOutAt` is older than `RestoreCart.MaxRestoreAge` (1 h): ShoppingCart cannot see a later
  checkout (the cart row is deleted and has no timestamps), so age is the proxy. A race with the
  first add-to-cart rolls back to a savepoint and merges, like `UpsertCart`.
- `Failed` is legacy: rows saved before CHECKOUT-HEALTH-001, when both failures wrote it. Their
  failure step is unrecoverable (both paths ran after `OrderCreated`).

## Timeouts (REL-SAGA-002)

- `Sagas/SagaTimeoutSweeper` (`BackgroundService`, `SagaTimeout` options: 15 min / 1 min / 50)
  → the repository's `FindStuckAsync` → `ICheckoutSagaOrchestrator.TimeOutAsync` per saga, each in
  its own scope. Watched statuses: `CheckoutSagaState.TimeoutStatuses`.
- **Gate (review C1):** it sweeps only once `IEventBusConsumerStatus.ConsumingSince` is at least a
  timeout old. Without it, the first sweep after an orchestrator restart (or during a broker
  outage, which only Postgres-bound code survives) compensated paid sagas whose replies were still
  queued.
- **Unsent command:** `TimeOutAsync` first calls the repository's `DiscardUnsentCommandAsync` on
  the awaited step (`create-order` / `reserve-stock` / `create-payment`): Pending or Failed →
  deleted in the same save (the relay publishes oldest first, so it would beat the compensation);
  InProgress → skip the saga this sweep. The outbox row's `ConcurrencyStamp` makes a relay claim in
  between a lost race. Gotcha: a Pending row with `Attempts > 0` (a lost confirm puts it back) or a
  Failed row may already have been delivered — `DiscardedAfterAttempts`, treated like "sent" (Error
  "payment outcome unknown" in StockReserved), its attempts and last error logged.
- Per state: `Started` → `TimedOut` + restore; `OrderCreated` → `TimedOut` + cancel + restore,
  **never release** (the reservation may not have happened; `ReleaseProductStock` is an
  unconditional increment, so it would invent stock); `StockReserved` → release + cancel + restore;
  `CompletingOrder` (paid) → never compensated, Error log, the save only refreshes `UpdatedDate` so
  it is re-reported one timeout later.
- Late replies to a `TimedOut` saga go through `TransitionAsync`'s `afterTimeout` delegate:
  `OrderCreatedEvent` with no order yet → cancel that order; `StockReservedEvent` → release unless
  the `release-stock` row is already stored (`FindCommandStateAsync`), so a replay saves nothing;
  `PaymentSucceededEvent` → Error log, refund by hand (no refund operation). A `StockReserved`
  timeout whose payment command went out is logged at Error too ("payment outcome unknown").
- Concurrency: `TimeOutAsync` re-reads per attempt and acts only while the status is watched and
  `UpdatedDate < cut-off`. Statuses never repeat, so "same status, older than cut-off" means still
  stuck. Lost races retry like any transition.
- Gotcha: `SagaRepository` stamps `UpdatedDate` with `DateTime.UtcNow`, not `TimeProvider`; tests
  that use the real repository need cut-offs relative to the real clock.
- Gotcha: EF InMemory has no transactions, so a save that fails on the outbox row's concurrency
  token still applies the saga's half there; on Postgres the one `SaveChanges` rolls back whole.
- Gotcha: `TimedOut` is in `FailedStatuses`, which builds the partial `cart_id` index filter —
  migration `AddSagaTimeout` (`NOT IN (4, 6, 8, 10)`).
- Lookup indexes (PERF-API-001, `AddSagaLookupIndexes`): plain `ix_checkout_saga_states_cart_id_lookup`
  for `TryStartAsync`'s pre-check (it counts legacy rows, so the partial index cannot serve it) and
  `(status_id, updated_date)` for `FindStuckAsync` and the health counts. Gotcha: a second index on
  an already-indexed column must be a named EF index, and EFCore.NamingConventions still renames it
  to the default (`…_cart_id1`) unless `HasDatabaseName` is explicit. Tests that pick the cart index
  by property must also filter `IsUnique`.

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
  `CompletingOrder` counts as in progress (reached stock reserved) and as payment succeeded only
  once Completed, so the tiles still add up; `TimedOut` → `failedByTimeout` (checked out only).

## Consumer health

- `RabbitMQEventBus.StartAsync` keeps the consumer start-up task (it never faults) and records
  Starting / Consuming / Failed; `rabbitmq-consumer` health check (no `live` tag: `/health` only)
  reports Degraded / Healthy / Unhealthy (also when the consumer channel is closed). Start-up is
  not awaited: it retries for ever while the failure is transient (only 320/541, library-initiated
  closes, socket/IO, unreachable broker, continuation timeouts); every other refusal
  (403/404/405/406, 503/530/540) stays Failed. `IConnection` is resolved **inside** that retry loop
  (BUGHUNT-001): Aspire's singleton factory throws `BrokerUnreachableException` once its own connect
  retries are spent, the container does not cache the failure, and resolving it once outside the
  loop made a broker that was down at start-up stop the consumer for good. "Consuming" = channel
  open and the consumer's `IsRunning` (broker consume-ok); the queue is consumed only after its
  bindings. It also exposes `IEventBusConsumerStatus.ConsumingSince`
  (timestamps from the injected `TimeProvider`; reset by the channel's shutdown and the consumer's
  unregistration/shutdown). Acks go to the delivering channel.
- `RabbitMqStreamConsumer` has the same shape since BUGHUNT-001: background start-up retrying
  transient broker errors and transient DB errors of the offset read, and its own
  `rabbitmq-stream-consumer` check (no `live` tag; Healthy in a service that reads no stream).
- Queue handler retry (BUGHUNT-001): `IsTransientHandlerFailure` (a `DbException` with `IsTransient`
  or a `TimeoutException` anywhere in the inner chain) reruns the handler in a new DI scope, up to
  `EventBus:HandlerRetryCount` (default 6, waits 1–30 s, about a minute), then dead-letters. Before,
  a DB blip dead-lettered at once and the sweeper later cancelled paid orders. A retrying message
  blocks the rest of the queue for that window.
- The queue consumer sets `basic.qos` (`EventBus:PrefetchCount`, default 20, at least 1) right
  before `basic.consume`, so each set-up retry sets it on its new channel (PERF-API-001); handlers
  still run one at a time.
