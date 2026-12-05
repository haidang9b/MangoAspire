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

## Reliable Publishing

Every hop of the saga goes through a transactional outbox (see
[EVENT_BUS.md](EVENT_BUS.md#transactional-outbox)), so a step's state change and the message it
sends commit together:

- **ShoppingCart.API** writes `CartCheckedOutEvent` in the same `SaveChangesAsync` that removes the cart.
- **Orders.API** and **Products.API** write their events in the handler's transaction, together
  with the processed-message record that makes a redelivered command a quiet no-op.
- **The orchestrator** enqueues each command (`EnqueueAsync`) *before* `ISagaRepository.SaveAsync`;
  the outbox and the repository share the scoped `SagaDbContext`, so one `SaveChangesAsync` writes
  the saga state and the command. A replayed step that re-sends a command with the same `Id` is
  skipped while the first row is still in the outbox — which needs deterministic command Ids and
  status guards (REL-SAGA-001); without them a redelivered event re-runs the step (see the known
  limits in [EVENT_BUS.md](EVENT_BUS.md#known-limits)).
- **Payments.API** has no database and still publishes directly (no outbox yet), and does not
  de-duplicate commands.

If RabbitMQ is down, or a consumer has not bound its queue yet, steps keep committing and their
messages wait in each service's `outbox_messages` table; the relays deliver them when the broker or
the consumer is back. Delivery is at least once, with the event's original `Id`.

## Payment Data

Card details never travel past `ShoppingCart.API`. `POST /api/carts/checkout` still accepts
`CardNumber`, `CVV` and `ExpiryMonthYear` (`CheckoutRequestDto`); a missing `CardNumber` or `CVV`
returns `400 Bad Request`. `CheckoutHandler` then replaces the card with two fields:

| Field | Value |
|-------|-------|
| `PaymentToken` | A random, opaque `tok_…` value. It is never derived from the card number. |
| `CardLast4` | The card's last four digits, ignoring spaces and dashes; `null` if it has fewer than four. |

`CartCheckedOutEvent` and `CreatePaymentCommand` carry only these two fields, so the saga's
`ContextData`, the `outbox_messages` rows that carry them (`content` is the serialised message) and
the Orders table (`order_headers.card_last4`, validated as four digits) hold no card number, CVV or
expiry. Payments.API is simulated: it succeeds or fails according to
`PaymentOptions.PaymentSucceeded`.

In production the browser would send the card to the payment provider's tokenisation endpoint,
and only the token would reach `ShoppingCart.API`.

### Checkouts started before the token

These data migrations purge card data stored before the change:

| Migration | Service | Rows |
|-----------|---------|------|
| `ReplaceCardDataWithLast4` | Orders.API | `order_headers`: backfills `card_last4`, then overwrites and drops the card columns |
| `ScrubCardDataFromContext` | Mango.Orchestrators | `checkout_saga_states.context_data` |
| `ScrubCardDataFromOutbox` | ShoppingCart.API | `outbox_messages.content` (`CartCheckedOutEvent`) |
| `ScrubCardDataFromOutbox` | Mango.Orchestrators | `outbox_messages.content` (`CreatePaymentCommand`, and `CreateOrderCommand`'s nested `Event`) |

The two outbox migrations matter because the relay does not clear such rows on its own: a Failed
row keeps its payload for `Outbox:FailedContentRetention` (7 days), and a Pending row for an
unroutable message is never pruned. A scrubbed Pending row is still published, as a message without
a token.

Sagas and messages from that time have no `PaymentToken`, so they cannot pay, but they never strand
stock:

- Old messages still deserialise; their card fields are ignored and never stored.
- At the payment step the orchestrator finds no token and runs the payment-failure compensation
  (release stock, cancel order, status `PaymentFailed`) with the reason
  `Saga started before SEC-PCI-001: no payment token`.
- Payments.API declines a `CreatePaymentCommand` without a token by publishing
  `PaymentFailedEvent` (`Payment declined: no payment token`) instead of rejecting it, so the saga
  compensates the same way.

### Operator clean-up

Run these once, **after the new services are deployed and the old backlog has drained** (the
queues below are empty of pre-change traffic). A message still queued at deploy can be
dead-lettered after it, card data included, so purging earlier is not enough.

1. Purge the dead-letter queues of the three services that consumed card data: `orders-domain.queue.dlx`
   (Mango.Orchestrators), `orders.queue.dlx` (Orders.API) and `payments.queue.dlx` (Payments.API).
   Use the RabbitMQ management UI (Queues → queue → Purge Messages) or:

   ```bash
   rabbitmqctl purge_queue orders-domain.queue.dlx
   rabbitmqctl purge_queue orders.queue.dlx
   rabbitmqctl purge_queue payments.queue.dlx
   ```

2. Check the outbox. The `ScrubCardDataFromOutbox` migrations strip the card from rows written by
   a build that had the outbox but not the payment token; a row enqueued by an old instance after
   they ran would still hold it. Expect 0 in `shoppingcartdb` and `sagaorchestratorsdb`:

   ```sql
   SELECT count(*) FROM outbox_messages
   WHERE content LIKE '%"CardNumber"%' OR content LIKE '%"CVV"%' OR content LIKE '%"ExpiryMonthYear"%';
   ```

3. Optional: rewrite the tables so old row versions are gone now rather than after autovacuum.
   `VACUUM FULL` locks the table while it runs.

   ```sql
   -- orderdb
   VACUUM FULL order_headers;
   -- sagaorchestratorsdb
   VACUUM FULL checkout_saga_states;
   VACUUM FULL outbox_messages;
   -- shoppingcartdb
   VACUUM FULL outbox_messages;
   ```

WAL archives and database backups taken before the change still contain card data; expire them
under your retention policy.

## Checkout Health Dashboard

`GET /api/checkout-health` (routed through the gateway; admin role and `mango` scope required)
counts saga rows by status and returns how many checkouts reached each step — checked out →
order created → stock reserved → payment succeeded — how many are still in progress, and where
the failed ones stopped (stock reservation, payment, or unknown for legacy `Failed` rows).
The SPA shows it to admins at `/admin/checkout-health`.

## Saga State Persistence

Saga state is persisted to PostgreSQL via `SagaDbContext`:

```csharp
public class SagaState
{
    public Guid Id { get; set; }           // Correlation ID
    public Guid? OrderId { get; set; }
    public Guid? PaymentId { get; set; }
    public OrderStatus StatusId { get; set; }
    public string CartItemsJson { get; set; }
}
```
