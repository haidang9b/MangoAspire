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

## Payment Data

Card details never travel past `ShoppingCart.API`. `POST /api/carts/checkout` still accepts
`CardNumber`, `CVV` and `ExpiryMonthYear` (`CheckoutRequestDto`); a missing `CardNumber` or `CVV`
returns `400 Bad Request`. `CheckoutHandler` then replaces the card with two fields:

| Field | Value |
|-------|-------|
| `PaymentToken` | A random, opaque `tok_…` value. It is never derived from the card number. |
| `CardLast4` | The card's last four digits, ignoring spaces and dashes; `null` if it has fewer than four. |

`CartCheckedOutEvent` and `CreatePaymentCommand` carry only these two fields, so the saga's
`ContextData` and the Orders table (`order_headers.card_last4`) hold no card number, CVV or expiry.
Payments.API is simulated: it requires a non-empty `PaymentToken` and succeeds or fails according
to `PaymentOptions.PaymentSucceeded`.

In production the browser would send the card to the payment provider's tokenisation endpoint,
and only the token would reach `ShoppingCart.API`.

The migrations `ReplaceCardDataWithLast4` (Orders.API) and `ScrubCardDataFromContext`
(Mango.Orchestrators) purge card data stored before this change. Messages already in a
dead-letter queue are not purged automatically.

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
