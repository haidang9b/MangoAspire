# Checkout Saga (`Mango.Orchestrators`)

Orchestration-based saga (**not** choreography) coordinating a distributed checkout transaction
across `Orders.API`, `Products.API` and `Payments.API` over RabbitMQ.
Human-facing doc: `docs/CHECKOUT_SAGA.md`.

## Components (`src/Services/Mango.Orchestrators/`)

- `Sagas/CheckoutSagaOrchestrator.cs` (+ `ICheckoutSagaOrchestrator`) — the coordinator; publishes
  commands and reacts to events.
- `Entities/CheckoutSagaState.cs` — persisted state (`EntityBase<Guid>`): `Id` (= the
  `CorrelationId`), `CartId`, `OrderId?`, `UserId`, `ContextData` (JSON of `CartCheckedOutEvent`),
  `StatusId` (`OrderStatus` enum, declared in `Enums/CheckoutStatus.cs`; stored as int, so new values
  are appended only), `UpdatedDate`. `CartCreated` and `PaymentInitiated` are never set.
- `Repositories/SagaRepository.cs` — upsert persistence to `SagaDbContext` (Postgres
  `sagaorchestratorsdb`). This service intentionally uses a repository, unlike the rest of the
  codebase.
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

## Read side

- `Features/CheckoutHealth/GetCheckoutHealth.cs` → `GET /api/checkout-health` (gateway route
  `checkout-health-route`), the service's only HTTP endpoint. Policy `Admin`, shared with Coupons.API
  (`src/Shared/Mango.Infrastructure/Extensions/AuthorizationOptionsExtensions.cs`): `mango` scope +
  `role` = admin, case-insensitive. Its tests are in `Mango.Orchestrators.Tests/Extensions/AdminPolicyTests.cs`.
  Feeds the SPA page `/admin/checkout-health`.
- A new `OrderStatus` value must also be mapped in that handler, or it only counts as checked out.

## Known doc drift

The "Saga State Persistence" section of `docs/CHECKOUT_SAGA.md` shows a `SagaState` class with
`PaymentId` / `CartItemsJson` that do **not** match the real `CheckoutSagaState` (which has
`ContextData` and no `PaymentId`). Trust the code, not that section.
