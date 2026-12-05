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

## Compensation

- Stock reservation fails → `CancelOrderCommand` → status `StockReservedFailed`.
- Payment fails → `ReleaseProductStockCommand` + `CancelOrderCommand` → status `PaymentFailed`.
- `Failed` is legacy: rows saved before CHECKOUT-HEALTH-001, when both failures wrote it. Their
  failure step is unrecoverable (both paths ran after `OrderCreated`).

## Stock concurrency (`Products.API`)

- `Product.Version` (`uint`, `IsRowVersion()`) is mapped by Npgsql to the `xmin` system column: no
  physical column and no DDL, so the Debezium `products` payload is unchanged.
- `ReserveProductStock` retries a `DbUpdateConcurrencyException` (re-read, re-check, re-apply) up to 5
  times with jittered backoff, detaching tracked `Product`s at the start of every attempt. Out of
  attempts → `StockReservationFailedEvent` (normal compensation; under heavy contention this can
  under-sell, never over-sell).
- `ReleaseProductStock` is an atomic `ExecuteUpdateAsync` increment per product (id order), not a
  read-modify-write: it never conflicts. EF InMemory cannot run `ExecuteUpdate`, so it has no unit
  test; it was proven against Postgres.
- Admin edits: the `Version` on `ProductDto` → the optional `Version` on `UpdateProduct.Command` is
  set as the token's original value, so a stale admin form → `DataVerificationException` (400). Without it
  (Mango.Web), only the read→save window is checked. `DeleteProduct` conflict → 400 too.
- Gotcha: `IdentifiedBehavior` sits outside `TxBehavior` and calls `SaveChangesAsync` on the same
  scoped `DbContext` after the handler returns. Entities a handler leaves tracked and modified (for
  example on a failure result) are saved then, outside the transaction.
- Gotcha: `EnableRetryOnFailure` re-runs `TxBehavior`'s block, and so the handler, on the same
  `DbContext`; a tracking query returns the instance the failed run already modified.
- Un-jittered retries re-collide in lockstep: against Postgres, 30 parallel reservations of a
  stock-10 product sold only 6 with 3 plain attempts; 5 jittered attempts sold all 10.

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
