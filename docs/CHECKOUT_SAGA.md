# Checkout Saga Workflow

This document describes the workflow of the Checkout Saga, orchestrated by `CheckoutSagaOrchestrator`.

## Architecture Overview

The Checkout Saga uses the **Orchestrator Pattern** to coordinate a distributed transaction across multiple microservices. The orchestrator maintains saga state and publishes commands to services, which respond with events.

```mermaid
flowchart TB
    subgraph Orchestrator["Mango.Orchestrators"]
        SO[CheckoutSagaOrchestrator]
        SR[(SagaRepository)]
    end
    
    subgraph Services
        OS[Orders.API]
        PS[Products.API]
        PY[Payments.API]
    end
    
    subgraph MessageBus["RabbitMQ"]
        EX[Exchanges]
    end
    
    SO --> EX
    EX --> OS
    EX --> PS
    EX --> PY
    OS --> EX
    PS --> EX
    PY --> EX
    EX --> SO
    SO --> SR
```

## Saga State Machine

```mermaid
stateDiagram-v2
    [*] --> Started : StartAsync (CartCheckedOutEvent)
    Started --> CreateOrderCommand
    
    state "Order Service" as OrderService
    CreateOrderCommand --> OrderService
    OrderService --> OrderCreated : OrderCreatedEvent (OnOrderCreatedAsync)
    
    OrderCreated --> ReserveProductStockCommand
    
    state "Stock Service" as StockService
    ReserveProductStockCommand --> StockService
    
    StockService --> StockReserved : StockReservedEvent (OnStockReservedAsync)
    StockService --> StockReserveFailed : StockReservationFailedEvent (OnStockFailedAsync)
    
    StockReserved --> CreatePaymentCommand
    
    state "Payment Service" as PaymentService
    CreatePaymentCommand --> PaymentService
    
    PaymentService --> PaymentSucceeded : PaymentSucceededEvent (OnPaymentSucceededAsync)
    PaymentService --> PaymentFailed : PaymentFailedEvent (OnPaymentFailedAsync)
    
    PaymentSucceeded --> CompleteOrderCommand
    CompleteOrderCommand --> OrderService
    OrderService --> Completed : Order Status = Completed
    
    PaymentFailed --> ReleaseProductStockCommand
    PaymentFailed --> CancelOrderCommand
    
    StockReserveFailed --> CancelOrderCommand
    
    Completed --> [*]
    PaymentFailed --> [*] : Status = PaymentFailed
    StockReserveFailed --> [*] : Status = StockReservedFailed
```

## Flow Description

1. **Start**: The Saga starts when a `CartCheckedOutEvent` is received. It publishes a `CreateOrderCommand`.
2. **Order Creation**: The Order Service creates the order and publishes `OrderCreatedEvent`.
3. **Stock Reservation**: The Saga requests stock reservation via `ReserveProductStockCommand`.
   - **Success**: `StockReservedEvent` triggers payment creation.
   - **Failure**: `StockReservationFailedEvent` triggers `CancelOrderCommand` and ends the saga as `StockReservedFailed`.
4. **Payment**: The Saga requests payment via `CreatePaymentCommand`.
   - **Success**: `PaymentSucceededEvent` triggers `CompleteOrderCommand` to finalize the order, then marks the saga as `Completed`.
   - **Failure**: `PaymentFailedEvent` triggers `ReleaseProductStockCommand` and `CancelOrderCommand`, ending the saga as `PaymentFailed`.

## Events & Commands

### Commands (Published by Orchestrator)

| Command | Target Service | Exchange | Description |
|---------|---------------|----------|-------------|
| `CreateOrderCommand` | Orders.API | `orders-domain.events` | Create a new order |
| `ReserveProductStockCommand` | Products.API | `catalog.events` | Reserve stock for items |
| `CreatePaymentCommand` | Payments.API | `payments.events` | Process payment |
| `CompleteOrderCommand` | Orders.API | `orders-domain.events` | Mark order as completed |
| `CancelOrderCommand` | Orders.API | `orders-domain.events` | Cancel the order |
| `ReleaseProductStockCommand` | Products.API | `catalog.events` | Release reserved stock |

### Events (Received by Orchestrator)

| Event | Source Service | Exchange | Handled By |
|-------|---------------|----------|------------|
| `CartCheckedOutEvent` | ShoppingCart.API | `carts.events` | `CartCheckedOutEventHandler` |
| `OrderCreatedEvent` | Orders.API | `orders-domain.events` | `OrderCreatedEventHandler` |
| `StockReservedEvent` | Products.API | `catalog.events` | `StockReservedEventHandler` |
| `StockReservationFailedEvent` | Products.API | `catalog.events` | `StockReservationFailedEventHandler` |
| `PaymentSucceededEvent` | Payments.API | `payments.events` | `PaymentSucceededEventHandler` |
| `PaymentFailedEvent` | Payments.API | `payments.events` | `PaymentFailedEventHandler` |

## Key Components

### Orchestrator

- **`ICheckoutSagaOrchestrator`** - Interface defining saga operations
- **`CheckoutSagaOrchestrator`** - Implementation that coordinates the workflow
- **`ISagaRepository`** - Persists saga state to database

### Integration Handlers

Located in `Mango.Orchestrators/IntegrationHandlers/`:

| Handler | Handles Event |
|---------|---------------|
| `CartCheckedOutEventHandler` | `CartCheckedOutEvent` |
| `OrderCreatedEventHandler` | `OrderCreatedEvent` |
| `StockReservedEventHandler` | `StockReservedEvent` |
| `StockReservationFailedEventHandler` | `StockReservationFailedEvent` |
| `PaymentSucceededEventHandler` | `PaymentSucceededEvent` |
| `PaymentFailedEventHandler` | `PaymentFailedEvent` |

## Configuration

### RabbitMQ Subscriptions (Program.cs)

```csharp
builder.AddRabbitMQEventBus("eventbus")
    .AddSubscription<CartCheckedOutEvent, CartCheckedOutEventHandler>("carts.events")
    .AddSubscription<OrderCreatedEvent, OrderCreatedEventHandler>("orders-domain.events")
    .AddSubscription<StockReservedEvent, StockReservedEventHandler>("catalog.events")
    .AddSubscription<StockReservationFailedEvent, StockReservationFailedEventHandler>("catalog.events")
    .AddSubscription<PaymentSucceededEvent, PaymentSucceededEventHandler>("payments.events")
    .AddSubscription<PaymentFailedEvent, PaymentFailedEventHandler>("payments.events");
```

## Error Handling & Compensation

The saga implements compensating transactions for failures:

| Failure Point | Compensation Actions | Final saga status |
|--------------|---------------------|-------------------|
| Stock Reservation Failed | Cancel Order | `StockReservedFailed` |
| Payment Failed | Release Stock + Cancel Order | `PaymentFailed` |

Sagas that failed before these two statuses were introduced keep the generic `Failed` status,
so where they stopped is unknown.

## Idempotency

RabbitMQ can deliver a message more than once, and a user can submit checkout twice. The saga
treats every message as possibly duplicated, late or out of order.

### Starting a saga

`StartAsync` calls `ISagaRepository.TryStartAsync`, which refuses the start when either rule below
already holds. A refused start is logged at Information and acknowledged; nothing is published.

| Rule | Covers | Enforced by |
|------|--------|-------------|
| One saga per `CartCheckedOutEvent` id (`source_event_id`) | Redelivery, even after the first saga finished | Unique index `ix_checkout_saga_states_source_event_id` |
| One unfinished saga per `cart_id` | Double-submitted checkout | Partial unique index `ix_checkout_saga_states_cart_id`, `WHERE status_id NOT IN (4, 6, 7, 8)` |

The terminal statuses are `StockReservedFailed` (4), `Failed` (6), `Completed` (7) and
`PaymentFailed` (8), listed once in `CheckoutSagaState.TerminalStatuses`. A cart whose saga
finished can check out again. Both rules are checked before the insert; the indexes settle a race
between two orchestrator instances.

### State guards

Each handler moves the saga only from the status its step expects, saves the new status, then
publishes. In any other status it logs at Information, acknowledges the message and does nothing.

| Event | Expected status | New status | Publishes |
|-------|-----------------|------------|-----------|
| `OrderCreatedEvent` | `Started` | `OrderCreated` | `ReserveProductStockCommand` |
| `StockReservedEvent` | `OrderCreated` | `StockReserved` | `CreatePaymentCommand` |
| `StockReservationFailedEvent` | `OrderCreated` | `StockReservedFailed` | `CancelOrderCommand` |
| `PaymentSucceededEvent` | `StockReserved` | `Completed` | `CompleteOrderCommand` |
| `PaymentFailedEvent` | `StockReserved` | `PaymentFailed` | `ReleaseProductStockCommand`, `CancelOrderCommand` |

The saga row carries an optimistic concurrency token (PostgreSQL `xmin`). When two deliveries race,
the losing save throws `DbUpdateConcurrencyException`; the orchestrator reloads the saga and checks
the guard again, up to 3 attempts, so only one delivery publishes.

### Command ids

Every command the saga publishes has a deterministic `Id`: a name-based (RFC 4122 version 5) GUID
of the saga's `CorrelationId` and a fixed step name (`SagaCommandId`).

```csharp
await eventBus.PublishAsync(new CompleteOrderCommand(saga.Id, orderId)
{
    Id = SagaCommandId.For(saga.Id, SagaCommandId.CompleteOrder)
});
```

A republished command keeps its id, so the processed-message check in Orders.API and Products.API
(`IdentifiedBehavior`) drops it. Step names must never change.

### Payments

Payments.API has no database. It charges once per saga because the saga publishes one
`CreatePaymentCommand` per checkout, and the simulated charge passes the `CorrelationId` as the
provider's idempotency key; a real provider de-duplicates on it.

### Known limits

- Saving the new status and publishing the command are not atomic. If the publish fails after the
  save, the saga stays in the new status and a redelivery is ignored. A transactional outbox
  closes this gap.
- Payments.API does not de-duplicate a redelivered `CreatePaymentCommand` itself; it relies on the
  provider's idempotency key.

## Checkout Health Dashboard

`GET /api/checkout-health` (routed through the gateway; admin role and `mango` scope required)
counts saga rows by status and returns how many checkouts reached each step — checked out →
order created → stock reserved → payment succeeded — how many are still in progress, and where
the failed ones stopped (stock reservation, payment, or unknown for legacy `Failed` rows).
The SPA shows it to admins at `/admin/checkout-health`.

## Saga State Persistence

Saga state is persisted to PostgreSQL (`checkout_saga_states`) via `SagaDbContext`:

```csharp
public class CheckoutSagaState : EntityBase<Guid>   // Id = CorrelationId
{
    public Guid CartId { get; set; }
    public Guid? SourceEventId { get; set; }        // CartCheckedOutEvent.Id; null on older rows
    public Guid? OrderId { get; set; }
    public string UserId { get; set; }
    public DateTime UpdatedDate { get; set; }
    public string ContextData { get; set; }         // the CartCheckedOutEvent as JSON
    public OrderStatus StatusId { get; set; }       // stored as int
    public uint Version { get; set; }               // xmin concurrency token
}
```
