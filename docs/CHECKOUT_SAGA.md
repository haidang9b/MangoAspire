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
treats every message as possibly duplicated, late or out of order, and publishes at least once:
a replayed event re-publishes the same commands with the same ids, and the consumers de-duplicate.

### Starting a saga

`StartAsync` first looks for a saga started by the same `CartCheckedOutEvent` id:

- **Found, still `Started`:** a replay, perhaps after the first publish failed. It re-publishes
  that saga's `CreateOrderCommand` with the same id and saves nothing.
- **Found, further on:** logged at Information and acknowledged; nothing is published.
- **Not found:** `ISagaRepository.TryStartAsync` inserts the saga unless one of the rules below
  already holds. A refused start is logged at Information and acknowledged; nothing is published.

| Rule | Covers | Enforced by |
|------|--------|-------------|
| One saga per `CartCheckedOutEvent` id (`source_event_id`) | Redelivery, even after the first saga finished | Unique index `ix_checkout_saga_states_source_event_id` |
| One running or completed saga per `cart_id` | Double-submitted checkout, including a late replay of the refused second event | Partial unique index `ix_checkout_saga_states_cart_id`, `WHERE status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL` |

Only a failed saga (`StockReservedFailed` (4), `Failed` (6) or `PaymentFailed` (8), listed once in
`CheckoutSagaState.FailedStatuses`) lets the same cart check out again. A completed checkout
deletes its cart, so a later checkout always has a new `CartId`. Both rules are checked before the
insert; the indexes settle a race between two orchestrator instances. The cart index leaves out rows
created before REL-SAGA-001 (no `source_event_id`), so old duplicates never stop it from building.

### State guards

Each handler compares the saga's status with its step:

| Event | Expected status | New status | Publishes |
|-------|-----------------|------------|-----------|
| `OrderCreatedEvent` | `Started` | `OrderCreated` | `ReserveProductStockCommand` |
| `StockReservedEvent` | `OrderCreated` | `StockReserved` | `CreatePaymentCommand` |
| `StockReservationFailedEvent` | `OrderCreated` | `StockReservedFailed` | `CancelOrderCommand` |
| `PaymentSucceededEvent` | `StockReserved` | `Completed` | `CompleteOrderCommand` |
| `PaymentFailedEvent` | `StockReserved` | `PaymentFailed` | `ReleaseProductStockCommand`, `CancelOrderCommand` |

- **Expected status:** saves the new status, then publishes.
- **Already in the new status:** a replay. It publishes the same commands again with the same ids
  and saves nothing, so a command lost to a failed publish, compensation included, is sent when the
  event is redelivered or replayed from the dead-letter queue.
- **Any other status:** the event is stale or out of order. It logs at Information, acknowledges
  the message and does nothing.

The saga row carries an optimistic concurrency token (PostgreSQL `xmin`). When two deliveries race,
the losing save throws `DbUpdateConcurrencyException`; the orchestrator reloads the saga and checks
again, up to 3 attempts. The loser then finds the new status and re-publishes like a replay.

### Command ids

Every command the saga publishes has a deterministic `Id`: a name-based (RFC 4122 version 5) GUID
of the saga's `CorrelationId` and a fixed step name (`SagaCommandId`).

```csharp
await eventBus.PublishAsync(new ReleaseProductStockCommand
{
    Id = SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock),
    CorrelationId = saga.Id,
    Items = stockItems
});
```

A re-published command keeps its id. Orders.API and Products.API run each command through the
processed-message check (`IdentifiedBehavior`), keyed as follows. Step names must never change.

| Command | Consumer | De-duplicated on |
|---------|----------|------------------|
| `CreateOrderCommand`, `CancelOrderCommand` | Orders.API | The command id |
| `CompleteOrderCommand` | Orders.API | The `OrderId` (one completion per order) |
| `ReserveProductStockCommand`, `ReleaseProductStockCommand` | Products.API | The command id |
| `CreatePaymentCommand` | Payments.API | Nothing (see Payments) |

Duplicate commands are safe only while each consumer handles one message at a time: one replica
per service and the RabbitMQ client's default consumer dispatch concurrency of 1.
`IdentifiedBehavior` runs outside the handler's transaction. It checks for the processed row
before the handler and writes that row in a separate `SaveChangesAsync` after the handler commits.
Two copies of a command handled in parallel can both pass the check. A crash between the commit
and the write lets a redelivery run the handler again.

### Payments

Payments.API has no database and does not de-duplicate `CreatePaymentCommand`. The simulated
charge only logs the `CorrelationId` as the idempotency key a real provider call would pass. A
re-published payment command (a replayed `StockReservedEvent`, or the loser of a concurrent
delivery) is therefore charged again in the simulation. A processed-message store in Payments.API
is a follow-up.

### Known limits

- Saving the new status and publishing are not atomic. A command lost to a failed publish is sent
  only when the event comes back. The consumer dead-letters a failed message instead of retrying
  it, so that means a broker redelivery or a replay from the dead-letter queue. A transactional
  outbox closes this gap.
- Replay recovery only covers a publish that throws. Without publisher confirms, a message the
  broker loses after `PublishAsync` returns is never detected, so its event is never replayed.
  That needs publisher confirms plus the outbox. Both arrive with REL-OUTBOX-001, which also stops
  `RabbitMQEventBus` from passing an async publish to Polly's synchronous `Execute` overload. Until
  then, a publish that fails after its first `await` is not retried.
- Re-publishing is only as safe as the consumer's de-duplication, which Payments.API lacks.

### Before deploying

Drain or inspect the orchestrator's dead-letter queue, `orders-domain.queue.dlx` (bound to the
fanout exchange `orders-domain.events.dlx`), before this version goes live. Do not replay old
messages from it blindly:

- **`PaymentFailedEvent`:** the previous code published `ReleaseProductStockCommand` and
  `CancelOrderCommand` with random ids, then saved `PaymentFailed`. A dead-lettered event may
  already have released stock once. Replaying it now releases stock again under a new,
  deterministic id that Products.API has never seen, so stock is released twice. Check the saga
  and the product stock first.
- **`StockReservationFailedEvent` on a legacy `Failed` saga:** code from before the
  `StockReservedFailed` status saved `Failed` before publishing `CancelOrderCommand`. `Failed`
  matches neither the step's expected status nor its result, so a replay is dropped. If the cancel
  was lost, the order stays `Processing`; cancel it by hand. Sagas saved as `StockReservedFailed`
  are fine: a replay re-publishes the cancel.
- **`CartCheckedOutEvent`:** sagas saved by the previous code have no `source_event_id`, so a
  replay cannot find its own saga. If that saga is running or completed, the cart rule refuses the
  replay; if it failed, or none was saved, the replay starts a new saga.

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
