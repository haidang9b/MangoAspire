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
  `sagaorchestratorsdb`): `GetAsync`, upsert `SaveAsync`, and `TryStartAsync` for the guarded
  insert. This service intentionally uses a repository, unlike the rest of the codebase.
- `Sagas/SagaCommandId.cs` — deterministic ids for published commands (see Idempotency).
- `IntegrationHandlers/*` — thin adapters mapping each subscribed event to one orchestrator method.
  Subscriptions are wired in `Program.cs`.

## Flow

`CartCheckedOutEvent` → `CreateOrderCommand` → `OrderCreatedEvent` → `ReserveProductStockCommand`
→ `StockReservedEvent` → `CreatePaymentCommand` → `PaymentSucceededEvent` → `CompleteOrderCommand`
(status Completed).

Correlation is carried by the saga `Id`, propagated as `CorrelationId` on every command and event.

Note the order: the order is created **before** stock is reserved.

## Compensation

- Stock reservation fails → `CancelOrderCommand` → status `StockReservedFailed`.
- Payment fails → `ReleaseProductStockCommand` + `CancelOrderCommand` → status `PaymentFailed`.
- `Failed` is legacy: rows saved before CHECKOUT-HEALTH-001, when both failures wrote it. Their
  failure step is unrecoverable (both paths ran after `OrderCreated`). The REL-SAGA-001 migration
  also set it on older unfinished duplicates of the same cart, so its unique index could be built.

## Idempotency (REL-SAGA-001)

Every message may be redelivered, late or out of order. Human-facing detail:
`docs/CHECKOUT_SAGA.md` → Idempotency.

- **Start:** `TryStartAsync` refuses a second saga for the same `SourceEventId` (unique index) or
  a second *unfinished* saga for the same `CartId` (partial unique index filtered on non-terminal
  `status_id`). A refused start is logged and acked.
- **Guards:** each `On*Async` acts only from its expected status, saves the new status **before**
  publishing, and otherwise logs at Information and returns. Saving first is what makes the
  winning delivery the only publisher.
- **Concurrency:** `xmin` token. On `DbUpdateConcurrencyException`, `SagaRepository.SaveAsync`
  clears the change tracker (otherwise the tracked stale entity would be returned again by the next
  query) and the orchestrator reloads and re-checks, at most `MaxTransitionAttempts` (3).
- **Command ids:** UUID v5 of `CorrelationId` + step name. `IntegrationEvent.Id` has a public
  setter, so commands are built with `{ Id = SagaCommandId.For(...) }`. Never rename a step.
- **Payments.API** stays stateless: one payment command per saga, `CorrelationId` as the provider
  idempotency key. A processed-message store there is an open follow-up.
- **Gotchas:** `CheckoutSagaState.TerminalStatuses` builds the partial index filter, so changing it
  (e.g. a new terminal status) changes the model and needs a migration. Save-then-publish is not
  atomic until the outbox lands: a publish failure after the save strands the saga in its new
  status.

## Read side

- `Features/CheckoutHealth/GetCheckoutHealth.cs` → `GET /api/checkout-health` (gateway route
  `checkout-health-route`), the service's only HTTP endpoint. Policy `Admin`, shared with Coupons.API
  (`src/Shared/Mango.Infrastructure/Extensions/AuthorizationOptionsExtensions.cs`): `mango` scope +
  `role` = admin, case-insensitive. Its tests are in `Mango.Orchestrators.Tests/Extensions/AdminPolicyTests.cs`.
  Feeds the SPA page `/admin/checkout-health`.
- A new `OrderStatus` value must also be mapped in that handler, or it only counts as checked out.
