# Checkout Saga (`Mango.Orchestrators`)

Orchestration-based saga (**not** choreography) coordinating a distributed checkout transaction
across `Orders.API`, `Products.API` and `Payments.API` over RabbitMQ.
Human-facing doc: `docs/CHECKOUT_SAGA.md`.

## Components (`src/Services/Mango.Orchestrators/`)

- `Sagas/CheckoutSagaOrchestrator.cs` (+ `ICheckoutSagaOrchestrator`) — the coordinator; publishes
  commands and reacts to events.
- `Entities/CheckoutSagaState.cs` — persisted state (`EntityBase<Guid>`): `Id` (= the
  `CorrelationId`), `CartId`, `OrderId?`, `UserId`, `ContextData` (JSON of `CartCheckedOutEvent`,
  PascalCase keys),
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

## Payment data (SEC-PCI-001)

- The card stops at ShoppingCart's `CheckoutHandler`, which publishes a random `PaymentToken`
  (`tok_…`, never derived from the card) and `CardLast4` instead. The HTTP checkout contract still
  takes the card, so no client changed.
- Events, `ContextData`, Orders (`CardLast4` only) and Payments (token only) hold no card data.
  The saga persists the whole event, so any field added to it is stored too.
- `PaymentToken` is deliberately optional (not `required`) so pre-change rows and messages still
  deserialise. Scrubbed rows are not like new ones: they have no token and can never pay. At the
  payment step `OnStockReservedAsync` sends them down the payment-failure compensation
  (`PaymentFailed`, reason "Saga started before SEC-PCI-001: no payment token"), and Payments
  declines a token-less `CreatePaymentCommand` with `PaymentFailedEvent` rather than a validation
  error, because a validation error dead-letters the message and strands the reserved stock.
- Pre-change dead-letter queues need a manual purge after deploy; steps in `docs/CHECKOUT_SAGA.md`.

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
