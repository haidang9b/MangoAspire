# Checkout Saga (`Mango.Orchestrators`)

Orchestration-based saga (**not** choreography) coordinating a distributed checkout transaction
across `Orders.API`, `Products.API` and `Payments.API` over RabbitMQ.
Human-facing doc: `docs/CHECKOUT_SAGA.md`.

## Components (`src/Services/Mango.Orchestrators/`)

- `Sagas/CheckoutSagaOrchestrator.cs` (+ `ICheckoutSagaOrchestrator`) — the coordinator; publishes
  commands and reacts to events.
- `Entities/CheckoutSagaState.cs` — persisted state (`EntityBase<Guid>`): `Id` (= the
  `CorrelationId`), `CartId`, `SourceEventId?` (the `Id` of the `CartCheckedOutEvent`; null on rows from
  before REL-SAGA-001), `OrderId?`, `UserId`, `ContextData` (JSON of `CartCheckedOutEvent`),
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

- Every saga hop except Payments writes its message to `outbox_messages` through `IOutbox`
  (`Mango.Infrastructure/Outbox/`); `OutboxRelay<TDbContext>` publishes after commit. Human doc:
  `docs/EVENT_BUS.md`, section "Transactional outbox".
- **Orchestrator ordering matters:** `await outbox.EnqueueAsync(cmd)` must come *before*
  `sagaRepository.SaveAsync(saga)`. Enqueueing only adds to the change tracker; the repository's
  `SaveChangesAsync` (same scoped `SagaDbContext`) writes state + command atomically. Enqueue after
  the save and the command is silently never written.
- Outbox PK = the event's own `Id`. `EnqueueAsync` skips an Id that is already tracked or stored,
  so a replayed step that re-sends a deterministic command Id neither fails nor republishes — until
  the row is pruned (1 day), after which a replay publishes it again.
- **That only helps with deterministic command Ids + status guards (REL-SAGA-001).** With random
  `Guid.NewGuid()` command Ids and no guards, a redelivered `OrderCreatedEvent`/`StockReservedEvent`
  re-runs the step (stock reserved or payment charged twice). REL-OUTBOX-001 must merge after or
  with REL-SAGA-001.
- Payments.API has no DB: it still publishes directly (no outbox) and does not de-duplicate — a
  follow-up.
- Delivery is at least once with the original event `Id`; Orders/Products de-duplicate via
  `IdentifiedBehavior` (registered inside the transaction since the REL-OUTBOX-001 review), the
  orchestrator does not.
- Unroutable publishes (no queue bound yet) throw and are retried by the outbox at `RetryMaxDelay`,
  never marked Failed (a warning per attempt), except routing keys listed in
  `EventBus:UnroutableEvents` (Orders: `OrderCancelledEvent`, which has no subscriber).

## Compensation

- Stock reservation fails → `CancelOrderCommand` → status `StockReservedFailed`.
- Payment fails → `ReleaseProductStockCommand` + `CancelOrderCommand` → status `PaymentFailed`.
- `Failed` is legacy: rows saved before CHECKOUT-HEALTH-001, when both failures wrote it. Their
  failure step is unrecoverable (both paths ran after `OrderCreated`).

## Idempotency (REL-SAGA-001)

Every message may be redelivered, late or out of order. The saga publishes **at least once** and
relies on consumers de-duplicating stable command ids. Human-facing detail:
`docs/CHECKOUT_SAGA.md` → Idempotency.

- **Start:** a saga already started by the same event (`FindBySourceEventIdAsync`) and still
  `Started` gets its `CreateOrderCommand` re-published; further on, the event is ignored.
  Otherwise `TryStartAsync` refuses a second saga for the same `SourceEventId` (unique index) or a
  second running-or-completed saga for the same `CartId` (partial unique index: status not in
  `FailedStatuses`, `source_event_id IS NOT NULL` so legacy rows are left out). Only a failed saga
  lets a cart retry; a completed checkout deletes its cart. Completed counts as blocking so a late
  replay of a refused double-submit cannot start a second order.
- **Guards:** expected status → save the new status, then publish. Already in the new status →
  replay: re-publish the same commands, no save (this recovers a publish that failed after the save,
  compensation included). Any other status → log at Information and return.
- **Concurrency:** `xmin` token. On `DbUpdateConcurrencyException`, `SagaRepository.SaveAsync`
  clears the change tracker (otherwise the tracked stale entity would be returned again by the next
  query) and the orchestrator reloads and re-checks, at most `MaxTransitionAttempts` (3); the loser
  then re-publishes like a replay.
- **Command ids:** UUID v5 of `CorrelationId` + step name. `IntegrationEvent.Id` has a public
  setter, so commands are built with `{ Id = SagaCommandId.For(...) }`. Never rename a step.
  Orders.API keys `CompleteOrderCommand` on the `OrderId`, not the command id.
- **Payments.API** has no de-duplication: the `CorrelationId` is only logged as the idempotency key
  a real provider would get, so a re-published `CreatePaymentCommand` charges again. A
  processed-message store there is an open follow-up.
- **Gotchas:** `CheckoutSagaState.FailedStatuses` builds the partial index filter, so changing it
  (e.g. a new failure status) changes the model and needs a migration. Save-then-publish is not
  atomic until the outbox lands; a lost command is only re-sent when its event comes back
  (redelivery or a dead-letter replay), because the consumer does not retry.

## Read side

- `Features/CheckoutHealth/GetCheckoutHealth.cs` → `GET /api/checkout-health` (gateway route
  `checkout-health-route`), the service's only HTTP endpoint. Policy `Admin`, shared with Coupons.API
  (`src/Shared/Mango.Infrastructure/Extensions/AuthorizationOptionsExtensions.cs`): `mango` scope +
  `role` = admin, case-insensitive. Its tests are in `Mango.Orchestrators.Tests/Extensions/AdminPolicyTests.cs`.
  Feeds the SPA page `/admin/checkout-health`.
- A new `OrderStatus` value must also be mapped in that handler, or it only counts as checked out.
