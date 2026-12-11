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
    
    PaymentService --> CompletingOrder : PaymentSucceededEvent (OnPaymentSucceededAsync)
    PaymentService --> PaymentFailed : PaymentFailedEvent (OnPaymentFailedAsync)
    
    CompletingOrder --> CompleteOrderCommand
    CompleteOrderCommand --> OrderService
    OrderService --> Completed : OrderCompletedEvent (OnOrderCompletedAsync)
    
    PaymentFailed --> ReleaseProductStockCommand
    PaymentFailed --> CancelOrderCommand
    PaymentFailed --> CheckoutFailedEvent
    
    StockReserveFailed --> CancelOrderCommand
    StockReserveFailed --> CheckoutFailedEvent

    Started --> TimedOut : timeout (SagaTimeoutSweeper)
    OrderCreated --> TimedOut : timeout
    StockReserved --> TimedOut : timeout
    TimedOut --> CheckoutFailedEvent
    
    Completed --> [*]
    PaymentFailed --> [*] : Status = PaymentFailed
    StockReserveFailed --> [*] : Status = StockReservedFailed
    TimedOut --> [*] : Status = TimedOut
```

## Flow Description

1. **Start**: The Saga starts when a `CartCheckedOutEvent` is received. It publishes a `CreateOrderCommand`.
2. **Order Creation**: The Order Service creates the order and publishes `OrderCreatedEvent`.
3. **Stock Reservation**: The Saga requests stock reservation via `ReserveProductStockCommand`.
   - **Success**: `StockReservedEvent` triggers payment creation.
   - **Failure**: `StockReservationFailedEvent` triggers `CancelOrderCommand` and `CheckoutFailedEvent`, and ends the saga as `StockReservedFailed`.
4. **Payment**: The Saga requests payment via `CreatePaymentCommand`.
   - **Success**: `PaymentSucceededEvent` triggers `CompleteOrderCommand` and moves the saga to `CompletingOrder`.
   - **Failure**: `PaymentFailedEvent` triggers `ReleaseProductStockCommand`, `CancelOrderCommand` and `CheckoutFailedEvent`, ending the saga as `PaymentFailed`.
5. **Completion**: Orders.API completes the order and publishes `OrderCompletedEvent` (through its outbox); only then is the saga `Completed`.
6. **Cart restore**: `CheckoutFailedEvent` makes ShoppingCart.API give the customer back the cart that checkout deleted (see [Cart restore](#cart-restore)).
7. **Timeout**: a saga that waits too long for a reply is compensated by `SagaTimeoutSweeper` and ends as `TimedOut` (see [Timeouts](#timeouts)).

## Events & Commands

### Commands (Published by Orchestrator)

| Command | Target Service | Exchange | Description |
|---------|---------------|----------|-------------|
| `CreateOrderCommand` | Orders.API | `orders-domain.events` | Create a new order |
| `ReserveProductStockCommand` | Products.API | `orders-domain.events` | Reserve stock for items |
| `CreatePaymentCommand` | Payments.API | `orders-domain.events` | Process payment |
| `CompleteOrderCommand` | Orders.API | `orders-domain.events` | Mark order as completed |
| `CancelOrderCommand` | Orders.API | `orders-domain.events` | Cancel the order |
| `ReleaseProductStockCommand` | Products.API | `orders-domain.events` | Release reserved stock |
| `CheckoutFailedEvent` | ShoppingCart.API | `orders-domain.events` | Restore the cart after a failure or timeout |

### Events (Received by Orchestrator)

| Event | Source Service | Exchange | Handled By |
|-------|---------------|----------|------------|
| `CartCheckedOutEvent` | ShoppingCart.API | `carts.events` | `CartCheckedOutEventHandler` |
| `OrderCreatedEvent` | Orders.API | `orders.events` | `OrderCreatedEventHandler` |
| `OrderCompletedEvent` | Orders.API | `orders.events` | `OrderCompletedEventHandler` |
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
| `OrderCompletedEventHandler` | `OrderCompletedEvent` |
| `StockReservedEventHandler` | `StockReservedEvent` |
| `StockReservationFailedEventHandler` | `StockReservationFailedEvent` |
| `PaymentSucceededEventHandler` | `PaymentSucceededEvent` |
| `PaymentFailedEventHandler` | `PaymentFailedEvent` |

## Configuration

### RabbitMQ Subscriptions (`Extensions/IntegrationEventsExtensions.cs`)

`Program.cs` calls `builder.AddIntegrationEvents()`, which registers:

```csharp
builder.AddRabbitMQEventBus(ResourceNames.EventBus)
    .AddSubscription<CartCheckedOutEvent, CartCheckedOutEventHandler>("carts.events")
    .AddSubscription<OrderCreatedEvent, OrderCreatedEventHandler>("orders.events")
    .AddSubscription<OrderCompletedEvent, OrderCompletedEventHandler>("orders.events")
    .AddSubscription<StockReservedEvent, StockReservedEventHandler>("catalog.events")
    .AddSubscription<StockReservationFailedEvent, StockReservationFailedEventHandler>("catalog.events")
    .AddSubscription<PaymentSucceededEvent, PaymentSucceededEventHandler>("payments.events")
    .AddSubscription<PaymentFailedEvent, PaymentFailedEventHandler>("payments.events");
```

## Error Handling & Compensation

The saga implements compensating transactions for failures:

| Failure Point | Compensation Actions | Final saga status |
|--------------|---------------------|-------------------|
| Stock Reservation Failed | Cancel Order + Restore Cart | `StockReservedFailed` |
| Payment Failed (or no payment token) | Release Stock + Cancel Order + Restore Cart | `PaymentFailed` |
| Timed out (see [Timeouts](#timeouts)) | By the state it waited in | `TimedOut` |

"Restore Cart" is `CheckoutFailedEvent`, enqueued in the same save as the status and the other
commands. Sagas that failed before `StockReservedFailed` and `PaymentFailed` were introduced keep
the generic `Failed` status, so where they stopped is unknown.

### Cart restore

`CheckoutHandler` deletes the cart when the checkout starts. Every failure transition, timeouts
included, publishes `CheckoutFailedEvent` (correlation id, cart id, user id, coupon code, the cart
lines, reason, and `CheckedOutAt`: when the customer checked out) through the orchestrator's
outbox, with the deterministic id `SagaCommandId.For(sagaId, "checkout-failed")`. It carries no card
data or payment token.

ShoppingCart.API subscribes to it on `orders-domain.events` and sends the `RestoreCart` command
(`Features/Carts/RestoreCart.cs`):

| Situation | Result |
|-----------|--------|
| The checkout is more than 1 hour old (`RestoreCart.MaxRestoreAge`) | Nothing restored; logged at Warning. A long-stuck saga, or an old one swept on first deploy, must not bring back items the customer has moved on from |
| The customer has no cart | A new cart (new id) with the event's lines and coupon |
| The customer already started a new cart | Lines merged into it: a matching line's count is added, other products are added; the cart keeps its own coupon, or takes the restored one when it has none |
| A line's product is unknown or delisted in the cart's product replica | Skipped (as `UpsertCart` refuses it) |
| A count over 100, or under 1 | Capped at 100 (`CartDetails.MaxCount`, the cart's line limit), or dropped |
| Nothing left to restore | No cart is created |

`RestoreCart` is an identified command: ShoppingCart.API runs `IdentifiedBehavior` inside
`TxBehavior`'s transaction and records the event id in `processed_messages`, so a redelivered
`CheckoutFailedEvent` restores nothing twice. A restore that races the customer's very first
add-to-cart hits the one-cart-per-user index; like `UpsertCart`, it rolls back to a savepoint and
merges into the cart that won.

### Timeouts

`SagaTimeoutSweeper` (`Sagas/SagaTimeoutSweeper.cs`, a `BackgroundService` in the orchestrator)
looks every `SweepInterval` for sagas that have waited in `Started`, `OrderCreated`,
`StockReserved` or `CompletingOrder` for longer than `Timeout` (by `updated_date`, oldest first, at
most `BatchSize` per sweep) and hands each to `ICheckoutSagaOrchestrator.TimeOutAsync` in its own
DI scope. Typical causes are a command that was dead-lettered (a message its handler cannot
process, or a database outage longer than the consumer's transient retries) or an outbox row that
ended `Failed`. A zero-total payment no longer dead-letters: since #68 Payments answers it with
`PaymentFailedEvent`.

**It sweeps only after the orchestrator's consumer has been consuming without a break for a whole
`Timeout`** (`IEventBusConsumerStatus.ConsumingSince`, reset whenever the consumer channel closes).
After an orchestrator restart or a broker outage, the replies a saga waits for may still sit in the
orchestrator's queue or in another service's outbox; they get a full timeout to arrive before any
saga is compensated. The sweeper logs once when it pauses and once when it resumes. So the first
sweep after any start comes at least `Timeout` later.

Before compensating, `TimeOutAsync` looks up the command the saga is waiting on (`create-order` in
`Started`, `reserve-stock` in `OrderCreated`, `create-payment` in `StockReserved`) in the outbox:

| Its outbox row | Action |
|----------------|--------|
| `Pending`, never attempted | Deleted in the same save as the compensation, so it is never sent: the relay publishes oldest first and would otherwise charge, say, a saga already compensated. A relay claim in between changes the row's concurrency stamp, so the save fails and the saga is checked again |
| `Pending` after failed attempts, or `Failed` | Deleted the same way, so it is not sent again; its attempts and last error are logged at Warning, because an attempt may already have reached the consumer (e.g. the broker took it and the confirm was lost). Treated like a published command below |
| `InProgress` (a relay is publishing it) | The saga is left for the next sweep |
| `Published`, or not stored | Compensated as below; its reply may still come (see late replies) |

| Waiting in | Status after | Enqueues | Why |
|------------|--------------|----------|-----|
| `Started` | `TimedOut` | `CheckoutFailedEvent` | No order is known yet and nothing was reserved |
| `OrderCreated` | `TimedOut` | `CancelOrderCommand`, `CheckoutFailedEvent` | Stock is **not** released: the reservation may never have happened, and a release would invent stock |
| `StockReserved` | `TimedOut` | `ReleaseProductStockCommand`, `CancelOrderCommand`, `CheckoutFailedEvent` | Stock was reserved; payment never answered. If `CreatePaymentCommand` was published or attempted, logged at **Error**: "payment outcome unknown; check Payments for correlation id …" (Payments may have charged and lost its reply) |
| `CompletingOrder` | unchanged | nothing | The payment was taken. Logged at **Error** ("finish the order by hand"); the save refreshes `updated_date`, so it is reported again one timeout later |

A reply that arrives after the saga timed out undoes what it brought; the status stays `TimedOut`:

| Late event | Action |
|------------|--------|
| `OrderCreatedEvent`, saga without an order (timed out in `Started`) | Records the order id and enqueues `CancelOrderCommand` for it |
| `StockReservedEvent` | Enqueues `ReleaseProductStockCommand` (the saga's `release-stock` id, so a repeat is dropped by Products.API) |
| `PaymentSucceededEvent` | Logged at **Error**: the customer was charged for a cancelled order. Payments.API has no refund operation, so refund by hand |
| Any other | Ignored, as a stale event |

`TimeOutAsync` re-reads the saga on every attempt and acts only while it is still in one of those
statuses and its `updated_date` is older than the sweep's cut-off; the save is guarded by `xmin`
and the outbox primary key like every other step. Two orchestrator instances sweeping together, or
a reply racing the sweep, therefore compensate a saga at most once. `TimedOut` is one of
`CheckoutSagaState.FailedStatuses`, so the cart can check out again.

Configuration (`appsettings.json` of Mango.Orchestrators, optional — defaults shown; validated at
start-up, every value must be positive):

```json
"SagaTimeout": {
  "Timeout": "00:15:00",
  "SweepInterval": "00:01:00",
  "BatchSize": 50
}
```

Paid sagas that still wait for Orders (each report refreshes `updated_date`, which is the time of
the last save, so filter on the status only):

```sql
-- sagaorchestratorsdb: CompletingOrder (9); normally there for seconds
SELECT id, order_id, updated_date FROM checkout_saga_states
WHERE status_id = 9;
```

Finish such an order in Orders.API (or retry the Failed outbox row, see
[EVENT_BUS.md](EVENT_BUS.md#operating-it)); the saga completes when `OrderCompletedEvent` arrives.

Known limits:

- A payment that succeeds after its saga timed out (Payments was down for longer than the timeout,
  or its reply was lost) charges a cancelled order. Both ends log at Error; refund by hand. The
  sweep gate covers only the orchestrator's restarts and broker outages, not a downstream service
  that is down.
- A timeout in `OrderCreated` releases no stock. If Products reserved but its `StockReservedEvent`
  outbox row ended `Failed`, the stock stays reserved: retry that row in Products.API's
  `outbox_messages` (see [EVENT_BUS.md](EVENT_BUS.md#operating-it)) and the late event releases it.

## Reliable Publishing

Every hop of the saga goes through a transactional outbox (see
[EVENT_BUS.md](EVENT_BUS.md#transactional-outbox)), so a step's state change and the message it
sends commit together:

- **ShoppingCart.API** writes `CartCheckedOutEvent` in the same `SaveChangesAsync` that removes the cart.
- **Orders.API** and **Products.API** write their events in the handler's transaction, together
  with the processed-message record that makes a redelivered command a quiet no-op.
- **The orchestrator** enqueues each command (`EnqueueAsync`) *before* `ISagaRepository.SaveAsync`
  (`TryStartAsync` for a new saga); the outbox and the repository share the scoped
  `SagaDbContext`, so one `SaveChangesAsync` writes the saga state and the command. Commands carry
  deterministic Ids and every step is guarded by the saga's status (see Idempotency), so a
  redelivered event writes no second command.
- **Payments.API** records each payment and writes its result event (`PaymentSucceededEvent` or
  `PaymentFailedEvent`) in the same transaction, in its own `paymentdb` (see Idempotency → Payments).

If RabbitMQ is down, or a consumer has not bound its queue yet, steps keep committing and their
messages wait in each service's `outbox_messages` table; the relays deliver them when the broker or
the consumer is back. Delivery is at least once, with the event's original `Id`.

## Idempotency

RabbitMQ can deliver a message more than once, and a user can submit checkout twice. The saga
treats every message as possibly duplicated, late or out of order. A step's new status and its
commands commit together, so each step runs at most once per saga, and the outbox relay delivers
its commands at least once. A replayed event finds its step done and changes nothing.

### Starting a saga

`StartAsync` first looks for a saga started by the same `CartCheckedOutEvent` id:

- **Found:** a replay. That saga's `CreateOrderCommand` was committed with it, so the event is
  logged at Information and acknowledged; nothing is enqueued or saved.
- **Not found:** it enqueues the `CreateOrderCommand`, then `ISagaRepository.TryStartAsync`
  inserts the saga unless one of the rules below already holds. A refused start clears the change
  tracker, so the enqueued command is never written; it is logged at Information and acknowledged.

| Rule | Covers | Enforced by |
|------|--------|-------------|
| One saga per `CartCheckedOutEvent` id (`source_event_id`) | Redelivery, even after the first saga finished | Unique index `ix_checkout_saga_states_source_event_id` |
| One running or completed saga per `cart_id` | Double-submitted checkout, including a late replay of the refused second event | Partial unique index `ix_checkout_saga_states_cart_id`, `WHERE status_id NOT IN (4, 6, 8, 10) AND source_event_id IS NOT NULL` |

Only a failed saga (`StockReservedFailed` (4), `Failed` (6), `PaymentFailed` (8) or `TimedOut`
(10), listed once in `CheckoutSagaState.FailedStatuses`) lets the same cart check out again. A
completed checkout deletes its cart, so a later checkout always has a new `CartId`; a restored cart
is a new cart too (see [Cart restore](#cart-restore)). Both rules are checked before the
insert; the indexes settle a race between two orchestrator instances. The cart index leaves out rows
created before REL-SAGA-001 (no `source_event_id`), so old duplicates never stop it from building.

The pre-insert check counts those legacy rows too, so it cannot use the partial index. Two plain
indexes serve the saga's lookups (PERF-API-001, migration `AddSagaLookupIndexes`):
`ix_checkout_saga_states_cart_id_lookup` on `cart_id` for that check, and
`ix_checkout_saga_states_status_id_updated_date` on `(status_id, updated_date)` for the timeout
sweep and the checkout-health counts.

### State guards

Each handler compares the saga's status with its step:

| Event | Expected status | New status | Enqueues |
|-------|-----------------|------------|----------|
| `OrderCreatedEvent` | `Started` | `OrderCreated` | `ReserveProductStockCommand` |
| `StockReservedEvent` | `OrderCreated` | `StockReserved` | `CreatePaymentCommand` |
| `StockReservedEvent`, saga without a payment token (see Payment Data) | `OrderCreated` | `PaymentFailed` | `ReleaseProductStockCommand`, `CancelOrderCommand`, `CheckoutFailedEvent` |
| `StockReservationFailedEvent` | `OrderCreated` | `StockReservedFailed` | `CancelOrderCommand`, `CheckoutFailedEvent` |
| `PaymentSucceededEvent` | `StockReserved` | `CompletingOrder` | `CompleteOrderCommand` |
| `OrderCompletedEvent` | `CompletingOrder` | `Completed` | nothing |
| `PaymentFailedEvent` | `StockReserved` | `PaymentFailed` | `ReleaseProductStockCommand`, `CancelOrderCommand`, `CheckoutFailedEvent` |
| Timeout (`TimeOutAsync`) | `Started`, `OrderCreated`, `StockReserved` | `TimedOut` | By state, see [Timeouts](#timeouts) |

A saga already `TimedOut` handles a late `OrderCreatedEvent`, `StockReservedEvent` or
`PaymentSucceededEvent` as described under [Timeouts](#timeouts) instead of ignoring it.

- **Expected status:** enqueues the step's commands, then saves the new status; both commit in one
  `SaveChangesAsync`. If that fails, neither is written. The consumer retries a transient failure
  (a transient database error or a timeout, for about a minute; see
  [EVENT_BUS.md](EVENT_BUS.md#2-subscribing-flow)) and dead-letters the message after that, or at
  once on any other exception. So the step runs again when it is retried, when it is replayed from
  the dead-letter queue, or when the broker redelivers it after a crash before the ack.
- **Already in the new status:** a replay. The step's commands were committed with that status and
  the outbox relay retries them until the broker confirms, so nothing is enqueued or saved.
- **Any other status:** the event is stale or out of order. It logs at Information, acknowledges
  the message and does nothing.

The saga row carries an optimistic concurrency token (PostgreSQL `xmin`). When two deliveries race,
the losing save fails and rolls back, its outbox rows included. `SagaRepository.SaveAsync` clears
the change tracker, and the orchestrator reloads the saga and checks again, up to 3 attempts; a
retried transition enqueues its commands again. The loser usually finds the new status and stops
like a replay. Two errors mean a lost race: a stale `xmin` (`DbUpdateConcurrencyException`), and,
for two deliveries of the same step, the winner's outbox row with the same command id (a unique
violation on `pk_outbox_messages`). `SaveAsync` rethrows the second as a
`DbUpdateConcurrencyException`, so both take the retry path instead of dead-lettering the loser.
It matches that constraint by name (read from the EF model); any other unique violation propagates
unchanged.

### Command ids

Every command the saga enqueues has a deterministic `Id`: a name-based (RFC 4122 version 5) GUID
of the saga's `CorrelationId` and a fixed step name (`SagaCommandId`).

```csharp
await outbox.EnqueueAsync(new ReleaseProductStockCommand
{
    Id = SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock),
    CorrelationId = saga.Id,
    Items = stockItems
});
```

The outbox row is keyed by that id, so a relay retry republishes it unchanged. Orders.API and
Products.API run each command through the processed-message check (`IdentifiedBehavior`), keyed as
follows. Step names must never change.

| Command | Consumer | De-duplicated on |
|---------|----------|------------------|
| `CreateOrderCommand`, `CancelOrderCommand` | Orders.API | The command id |
| `CompleteOrderCommand` | Orders.API | The `OrderId` (one completion per order) |
| `ReserveProductStockCommand`, `ReleaseProductStockCommand` | Products.API | The command id |
| `CreatePaymentCommand` | Payments.API | The `CorrelationId`, through its `payments` row (see Payments) |
| `CheckoutFailedEvent` | ShoppingCart.API | The event id (`checkout-failed` step) |

`IdentifiedBehavior` records the processed message inside the command's transaction
(`INSERT … ON CONFLICT (id) DO NOTHING`), so two copies of a command handled in parallel, or a
redelivery after a crash, run the handler once.

### Payments

The saga enqueues one `CreatePaymentCommand` per saga, but delivery is at least once: a relay retry
after a lost publisher confirm, or a replay from `payments.queue.dlx`, delivers it again.
Payments.API (REL-PAY-001) charges each checkout once. It keeps one row per checkout in
`paymentdb.payments`, unique on `correlation_id` (`ix_payments_correlation_id`) and on `order_id`
(`ix_payments_order_id`). The message `Id` plays no part, so a re-publish under a new `Id` is
recognised too.

`ProcessPayment` runs inside `TxBehavior`'s transaction:

1. **Look up** a payment for the command's `CorrelationId` or `OrderId`. If one exists, the command
   is a repeat (see below).
2. **Claim** the checkout: insert its payment as `Pending`, after a savepoint. A concurrent copy of
   the same command blocks on the unique index until the first copy commits, then fails with a
   unique violation on one of the two indexes. It rolls back to the savepoint, reads the winner's
   payment and handles it as a repeat, so it never charges. Any other database error propagates.
3. **Charge** (simulated; a 100 ms delay and the log line
   `Charging order … with idempotency key …`), or decline a command without a payment token.
4. **Record** the outcome (`Succeeded`, or `Failed` with the reason) and enqueue its result event,
   whose `Id` is the payment's `Id`. Both commit with the claim; the outbox relay publishes the
   event. A `Pending` row is never committed.

| Repeat | Result | Side effects |
|--------|--------|--------------|
| Same `CorrelationId`, `OrderId` and amount | The recorded result (success, or the recorded decline reason) | None: nothing charged or enqueued. The first result is already in the outbox. |
| Same `CorrelationId` with another amount or order, or the same `OrderId` under another `CorrelationId` | `DataVerificationException`; the message goes to `payments.queue.dlx` | Nothing charged or written: the recorded payment and its result stand. Investigate it; replaying it fails again. For the same `OrderId` under another `CorrelationId`, that second saga gets no payment result and stays `StockReserved`, holding its stock until the REL-SAGA-002 timeout sweeper or an operator clears it. Unlikely in practice: Orders.API creates a new `OrderId` for every saga. |

The charge runs while the claim is held. A real provider call in its place would keep the
transaction open for its duration. An attempt that rolls back runs the charge again, in two ways:
in-process, because `AddPostgresDbContext` enables `EnableRetryOnFailure` and `TxBehavior`'s
execution strategy re-runs the whole handler after a transient failure of the outcome save or the
commit; and on redelivery, after any other failure. The simulation only logs the charge twice. With
a real provider, "charged once" holds only if every provider call passes the `CorrelationId` as its
idempotency key, so the provider recognises each of those re-runs.

**Before deploying:** drain `payments.queue` (let the running Payments.API finish it). A
`CreatePaymentCommand` charged by the previous version has no `payments` row, so a redelivery after
the deploy charges once more. Payments.API applies its `Init` migration (the `payments` and
`outbox_messages` tables) on start.

### Known limits

- A replay re-sends nothing. An outbox row that ends `Failed` (`OutboxOptions.MaxAttempts`, about
  an hour of failed publishes) stays unsent until an operator acts on it
  ([EVENT_BUS.md](EVENT_BUS.md#operating-it)); replaying the event does not help. The row can be
  retried only while it keeps its payload (`OutboxOptions.FailedContentRetention`, 7 days); after
  that, finish the step by hand.
- Sagas saved by code from before the outbox (which saved, then published) may have lost a
  command. A replayed event finds the step's status and does nothing, so such a step is finished by
  hand (see Before deploying).
- Payments.API charges while it holds its claim, so a slow provider call there would hold a
  database transaction open (see Payments).
- A saga left waiting by any of the above is no longer stuck for ever: after `SagaTimeout:Timeout`
  the sweeper compensates it (see [Timeouts](#timeouts)), except a paid saga in `CompletingOrder`,
  which is reported for an operator.

### Before deploying REL-SAGA-002 (compensation, timeouts)

- **Deploy Orders.API before, or with, the orchestrator.** The orchestrator now waits in
  `CompletingOrder` for `OrderCompletedEvent`; an older Orders.API never sends it, so those sagas
  stay in progress and the sweeper reports them at Error.
- **Deploy ShoppingCart.API before, or with, the orchestrator.** Until ShoppingCart binds
  `carts.queue` to `CheckoutFailedEvent`, the orchestrator's outbox keeps those rows `Pending` and
  retries them (an unroutable publish is never marked Failed).
- **Migrations:** `AddSagaTimeout` (orchestrator) rebuilds the partial index on `cart_id` with
  `TimedOut` in its filter; `AddProcessedMessages` (ShoppingCart) adds the `processed_messages`
  table. Neither adds a column. Both run on start (`MigrateAsync`).
- **The first sweep compensates every saga already stuck** longer than the timeout, including old
  ones: their stock is released (from `StockReserved` only) and their orders cancelled; carts are
  restored only for checkouts less than an hour old. It runs once the consumer has been consuming
  for a whole timeout. Check what it will touch first:

  ```sql
  -- sagaorchestratorsdb: Started (0), OrderCreated (2), StockReserved (3), CompletingOrder (9)
  SELECT status_id, count(*), min(updated_date) FROM checkout_saga_states
  WHERE status_id IN (0, 2, 3, 9) AND updated_date < now() - interval '15 minutes'
  GROUP BY status_id;
  ```

### Before deploying

Master already runs the outbox (REL-OUTBOX-001). This version adds the deterministic command ids and
the status guards, and closes the window in which a redelivered `OrderCreatedEvent` or
`StockReservedEvent` reserved stock or charged a second time.

Its migration `20261204172753_AddSagaIdempotency` sorts before `20261204181504_AddOutbox`, which
master already applied. Apply it with the orchestrator's own `MigrateAsync` (it runs on start) or
an idempotent script (`dotnet ef migrations script --idempotent`), never a delta script from
`AddOutbox`: that one is empty and skips this migration.

Drain or inspect the orchestrator's dead-letter queue, `orders-domain.queue.dlx` (bound to the
fanout exchange `orders-domain.events.dlx`), before this version goes live. Do not replay old
messages from it blindly:

- **`PaymentFailedEvent` on a saga still `StockReserved`:** code from before the outbox published
  `ReleaseProductStockCommand` and `CancelOrderCommand` with random ids, then saved `PaymentFailed`.
  If its message was dead-lettered part way, stock may already be released once. Replaying it now
  releases stock again under a new, deterministic id that Products.API has never seen. Check the
  product stock first. (With the outbox, a failed step commits nothing, so replaying it is safe.)
- **An event whose saga already shows the step's result status** (for example a
  `StockReservationFailedEvent` on a `StockReservedFailed` saga): a replay does nothing. If code from
  before the outbox saved that status and then lost the publish, finish the step by hand, e.g.
  cancel an order left `Processing`.
- **`StockReservationFailedEvent` on a legacy `Failed` saga:** code from before the
  `StockReservedFailed` status saved `Failed` before publishing `CancelOrderCommand`. `Failed`
  matches neither the step's expected status nor its result, so a replay is dropped. If the cancel
  was lost, the order stays `Processing`; cancel it by hand.
- **`CartCheckedOutEvent`:** sagas saved by the previous code have no `source_event_id`, so a
  replay cannot find its own saga. If that saga is running or completed, the cart rule refuses the
  replay; if it failed, or none was saved, the replay starts a new saga.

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

The three JSON scrubs parse only rows whose text holds a card key, and they read a NUL character (written
`\u0000`, which PostgreSQL's `jsonb` rejects) as U+FFFD, so one such row cannot stop a service from
starting. Rows without card keys are never rewritten.

Sagas and messages from that time have no `PaymentToken`, so they cannot pay, but they never strand
stock:

- Old messages still deserialise; their card fields are ignored and never stored.
- At the payment step the orchestrator finds no token and runs the payment-failure compensation
  (release stock, cancel order, status `PaymentFailed`) with the reason
  `Saga started before SEC-PCI-001: no payment token`. It is one guarded transition from
  `OrderCreated`, like the other steps (see State guards): one save, deterministic command ids, and
  a replayed `StockReservedEvent` changes nothing.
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

   If it is not 0, an old instance wrote those rows after the migration ran. Run the `UPDATE` from
   that service's `ScrubCardDataFromOutbox` migration again (it touches only rows that still hold a
   card key, so a repeat is safe), then check again. `dotnet ef migrations script
   <previous migration> <ScrubCardDataFromOutbox migration>` prints it.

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

## Business-Invalid Commands

A saga step that throws is dead-lettered (at once, or after the consumer's transient retries), and
the orchestrator never hears back, so the saga waits for ever with whatever it already holds. A step that cannot act on a command therefore answers with
its failure event instead (BUG-COUPON-001). Only a command without a `CorrelationId` still fails
validation: there is no saga to tell.

| Service | Refused input | Answer |
|---------|---------------|--------|
| ShoppingCart.API (checkout) | Subtotal or total of zero or less; a coupon whose discount covers the subtotal; a control character (a NUL, say, which the Orders insert would reject) or an overlong name (over 100), email (256) or phone (32) (BUGHUNT-001) | `400` before anything is published |
| Payments.API | No payment token, an order total of zero or less, an empty order id | `PaymentFailedEvent` with the reason; the saga releases the stock and cancels the order |
| Products.API (reserve) | No items, or a quantity of zero or less | `StockReservationFailedEvent`; the saga cancels the order |

`ReserveProductStockCommand` and `ReleaseProductStockCommand` sum a product listed twice (two cart
lines for one product) rather than failing on the duplicate.

## Coupon Uses

Coupon limits (expiry, minimum order, total and per-customer uses) are checked and a use is counted
**at checkout**, before the saga starts: `CheckoutHandler` calls Coupons.API's internal
`POST /api/coupon-redemptions` with the cart id and subtotal, and a refusal stops the checkout with
`400` (see [endpoints.md](api/endpoints.md#couponsapi)). The use is counted once per cart.

A checkout whose saga fails gives the use back:

1. Every compensation path ends in Orders.API's `CancelOrder`, which publishes `OrderCancelledEvent`
   with the order's `CartId` and `CouponCode` (the cart id comes from the `CartCheckedOutEvent` and
   is stored on the order).
2. Coupons.API consumes it from `orders.events` and marks that cart's redemption released, so it no
   longer counts. `IdentifiedBehavior` records the event id in the same transaction, so a
   redelivered event gives nothing back twice.

Known limits:

- **Orphaned uses.** A counted use is never given back when no order follows it:
  - Coupons.API counts the use, but ShoppingCart then fails (a lost response, a timeout, a failed
    cart save). Checking out the same cart again reuses the use; but if the shopper removes the
    coupon, or empties the cart so the next one gets a new id, the use stays counted for good.
  - A saga that fails before Orders creates the order cancels no order.

  With a once-per-customer coupon (such as the seeded codes) the shopper loses their only use.
  Planned fix: a sweeper that releases redemptions older than a few minutes whose `cart_id` has no
  order (`order_headers.cart_id`).
- If giving the use back keeps failing (for example `coupondb` is down for longer than the
  consumer's transient retries, about a minute), the `OrderCancelledEvent` is dead-lettered to
  `coupons.queue.dlx`; replay it from there once the cause is fixed.
- The give-back is asynchronous: for a few seconds after a failed saga, a once-per-customer shopper
  who checks out a new cart can still be told the coupon is "already used", until Coupons.API
  consumes the cancellation.
- Orders created before this change carry no cart id; their cancellation gives nothing back, which
  is correct because nothing was counted for them.

## Order Lines

Each line of `CartCheckedOutEvent` carries the product's `ProductName` and its unit `Price` at
checkout, taken from ShoppingCart's replicated catalogue (the same price the subtotal is computed
from). The saga forwards the event unchanged inside `CreateOrderCommand`, and Orders.API's
`CreateOrder` copies both onto `order_details`, so an order keeps what was bought even if the
product is renamed, repriced or delisted later (BUG-ORDER-001).

Both fields are optional. A message sent before them still creates its order, with a null name and
a price of 0 on each line; `GET /api/orders/{id}` then returns `productName: null`, and the SPA and
Mango.Web show "Product details unavailable" and N/A instead of a line total. Orders stored before
the fix were not backfilled: Orders.API cannot read `productdb`, and today's price is not the price
that was paid.

**Deploy order:** deploy Orders.API and Mango.Orchestrators with or before ShoppingCart.API. An
orchestrator built before the fields re-serialises the event without them, and an older ShoppingCart
sends none; either way that checkout's order lines are stored without details. Ship the SPA and
Mango.Web with Orders.API: a client built before the change shows an older line's null name as a
blank and its price as $0.00 instead of "Unknown"; nothing fails.

## Checkout Health Dashboard

`GET /api/checkout-health` (routed through the gateway; admin role and `mango` scope required)
counts saga rows by status and returns how many checkouts reached each step — checked out →
order created → stock reserved → payment succeeded — how many are still in progress, and where
the failed ones stopped (stock reservation, payment, unknown for legacy `Failed` rows, or timed out:
`failedByTimeout`). A saga in `CompletingOrder` counts as in progress and as having reached stock
reserved; it counts as payment succeeded (the "Completed" tile) only once Orders has confirmed the
order. A timed-out checkout counts as checked out only, because where it stopped is not stored, so
"order created" and "stock reserved" go down by one when a running saga times out.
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
