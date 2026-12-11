# Event Bus Documentation

This project implements an Event Bus pattern to enable asynchronous communication between microservices. It runs on **RabbitMQ**, abstracted behind the `IEventBus` interface. (An unused Azure Service Bus implementation was deleted in REFACTOR-VSA-001.)

## How It Works

The Event Bus decouples senders (Publishers) from receivers (Subscribers) using a Publish/Subscribe model.

There are **two consume models**, and they are not interchangeable:

| | Classic queue — `AddSubscription` | Stream log — `AddStreamSubscription` |
| --- | --- | --- |
| Used for | Domain integration events (`orders.events`, `carts.events`, …) | Change data capture ([CDC.md](CDC.md)) |
| Destination | A queue bound to an exchange | A retained, append-only log |
| Reading | Destructive — an ack removes the message | Non-destructive — an ack advances *this* consumer's position |
| Missed messages | Lost: a direct exchange discards anything matching no binding | Retained: read them whenever the consumer comes up |
| Replay | Not possible | Delete the stored offset and restart |
| Position tracked by | The broker | The service, in `cdc_stream_offsets` |
| On handler failure | In-process retry of a transient database error or timeout, then dead-letter + ack; any other error dead-lettered at once | In-process retry, then dead-letter and advance |

Domain events want dead-lettering and redelivery; they are commands about something that happened once. Read-model replication wants replay. Pick accordingly.

### Architecture

```mermaid
graph LR
    Publisher[Publisher Service] -->|PublishAsync| Exchange{Exchange}
    Exchange -->|Routing Key| Queue[Queue]
    Queue -->|Consume| Consumer[Consumer Service]
    Consumer -->|Handler| Logic[Business Logic]
```

### 1. Publishing Flow
Services with a database never call `PublishAsync` from a handler. They write the event to a
**transactional outbox** in the same transaction as the business change, and a relay publishes it
after commit — see [Transactional outbox](#transactional-outbox). The relay then publishes like
this:

1.  **Serialization**: When `PublishAsync<T>(event)` is called, the event object is serialized to JSON.
2.  **Routing**: The event's class name (e.g., `OrderCreatedEvent`) is used as the **Routing Key**.
3.  **Delivery**: The message is sent to a RabbitMQ **Exchange** (named in `appsettings.json`, e.g., `orders-events`).
4.  **Publisher confirms**: the publish channel has confirms and confirm tracking enabled, so `PublishAsync` completes only when the broker has accepted the message, and throws on a nack.
5.  **Unroutable messages**: a message the broker confirms but cannot route to any queue (`basic.return` — usually the consumer has not bound its queue on this broker yet) throws `UnroutableEventException`, which the bus does not retry. The outbox keeps such a row `Pending` however long it takes — it is never marked `Failed` — retries it every `RetryMaxDelay` and logs a warning with the event type each time. Routing keys listed in `EventBus:UnroutableEvents` (events with no subscriber) count as published instead. No service lists one today: `OrderCancelledEvent`, once listed by Orders.API, is consumed by Coupons.API since BUG-COUPON-001, so an unroutable copy is retried until Coupons.API binds its queue.
6.  **Resilience**: each attempt may take at most `EventBus:PublishAttemptTimeout` (default 30 s), counted from when it has the publish channel — waiting for another publish does not count; a failed or timed-out attempt is retried by a `ResiliencePipeline` (`EventBus:RetryCount`, default 10, exponential backoff capped at 30 s), re-creating the channel each time (disposed asynchronously); then the exception surfaces to the caller. `PublishAsync(event, cancellationToken)` stops waiting and retrying when the token is cancelled.

### 2. Subscribing Flow
1.  **Registration**: In the service's `AddIntegrationEvents()` (`Extensions/IntegrationEventsExtensions.cs`, called from `Program.cs`), `AddSubscription<TEvent, THandler>` registers the handler in the DI container and maps the event type to the routing key.
2.  **Binding (Startup)**: When the service starts (`IHostedService.StartAsync`):
    -   It creates a **Queue** (specific to the service, e.g., `orders-queue`).
    -   It **binds** the Queue to the Exchange using the Routing Keys of all registered subscriptions.
3.  **Consuming**: A background listener waits for messages on the Queue. The start-up (waiting
    for the broker, declaring and binding the queue, `basic.qos`, `basic.consume`) runs in the background so it
    never holds host start-up, but its outcome is recorded: see [Consumer health](#consumer-health).
    The consumer holds at most `EventBus:PrefetchCount` unacknowledged messages (default 20); the rest
    of a backlog stays in the queue. Messages are still handled one at a time.
4.  **Processing**:
    -   When a message arrives, it is deserialized back to the C# Event object.
    -   A DI scope is created.
    -   The handler registered for that event type is resolved and executed. Handlers are keyed by event type, so there is **exactly one handler per event type** per service.
    -   **Ack**: on success the message is acknowledged and removed from the queue. On failure it is republished to the service's `.dlx` dead-letter exchange and then acked, so the broker never redelivers it.
    -   **Retry**: a transient failure runs the handler again first, each time in a new DI scope, so a failed `DbContext` is never reused (BUGHUNT-001). Transient means a `DbException` whose `IsTransient` is true (a failover, a dropped connection) or a `TimeoutException`, anywhere in the inner-exception chain, because EF Core wraps the provider's error. There are up to `EventBus:HandlerRetryCount` retries (default 6), with waits of 1, 2, 4, 8, 16 and 30 s, about a minute in all; `0` turns retrying off. A retry is made only if it would start, its wait included, within `EventBus:HandlerRetryBudget` (default 2 minutes) of the first attempt: every attempt already includes EF Core's own retries (`EnableRetryOnFailure`, about 20 s or more), so in a long outage the budget, not the count, ends the retries. The message is dead-lettered when the retries run out. Any other exception, such as a poison message that does not deserialize or a validation or business error, is dead-lettered at once.
    -   **Head-of-line wait**: handlers run one at a time, so while one message waits to be retried, the rest of the queue waits too. One delivery holds the consumer for about the budget plus one attempt. The prefetched messages behind it stay unacknowledged meanwhile, and in a long outage each of them may spend that long in turn, so the last of `EventBus:PrefetchCount` (default 20) can wait about `PrefetchCount` times that and pass the broker's `consumer_timeout` (30 minutes by default). The budget does not prevent that. The safety net is the re-subscribe: the broker closes the channel, its unacknowledged messages go back to the queue, and the bus subscribes again (see [Consumer health](#consumer-health)).
    -   **Cancellation**: the handler receives the consumer's stopping token (`HandleAsync(event, cancellationToken)`) and passes it on to the mediator, the saga orchestrator or EF Core. If the service stops while a handler runs or waits to be retried, the resulting `OperationCanceledException` is neither acked nor dead-lettered: the message stays unacknowledged and the broker redelivers it when the channel closes. Handlers are idempotent (`IdentifiedBehavior`, the outbox's stored id, the saga's state guards), so running one again is safe. Any other cancellation (a handler's own HTTP timeout, say) is an ordinary failure: retried only if a `TimeoutException` is in its chain, otherwise dead-lettered (REFACTOR-CONFIG-001).

### Consumer health

`AddRabbitMQEventBus` registers a `rabbitmq-consumer` health check
(`EventBus.RabbitMQ/RabbitMQConsumerHealthCheck.cs`). ServiceDefaults serves it on `/health`; it
has no `live` tag, so `/alive` ignores it and a broken consumer fails readiness without restarting
the service (its HTTP API keeps working).

| Consumer state | Health |
| --- | --- |
| Waiting for the broker (also while it is unreachable when the connection is first created), or still declaring and binding | `Degraded` |
| Subscribing again after the broker or a dropped connection closed the consumer channel | `Degraded` |
| Consuming | `Healthy` |
| Start-up failed for a reason that is not transient (e.g. `ACCESS_REFUSED`, a queue declared with other arguments) | `Unhealthy`, with the exception; also logged at Error |
| Consumer channel closed, before the bus has handled its shutdown | `Unhealthy` |

"Consuming" means the consumer channel is open **and** the broker has the consumer registered
(`basic.consume-ok`); a consumer the broker cancelled (e.g. its queue was deleted) is Unhealthy
even on an open channel. The queue is declared and bound first and consumed last.

A broker that is unreachable when the connection is first created, or a connection that drops
while the consumer is being set up, sends the start-up back to try again, with a backoff of 1 s
doubling to at most 30 s (BUGHUNT-001). Aspire creates the connection lazily and its factory throws
once its own connect retries are spent, so each attempt resolves `IConnection` again. The retried
failures are: a close with 320 (connection forced) or 541 (internal error), a close the client
library initiated (missed heartbeats, a broken socket), a socket or I/O error, an unreachable
broker, or an RPC continuation timeout. The half set-up channel is disposed first. Anything else is
not retried, because it is a configuration error or unexpected: 403 access refused, 404 not found,
405 resource locked, 406 precondition failed, 503/530/540. Fix the cause and restart the service.
`RabbitMqStreamConsumer` (CDC) has its own check, `rabbitmq-stream-consumer`; see
[Stream subscribing flow](#3-stream-subscribing-flow-cdc).

Once consuming, a consumer channel that closes without the bus closing it (the broker closing it,
e.g. 406 when a delivery stayed unacknowledged past `consumer_timeout`, or a dropped connection)
sends the bus back through the same start-up, which drops the old channel first and subscribes again
on a new one (BUGHUNT-001). RabbitMQ.Client recovers channels only with their connection, never one
the broker closed, so without this the service would consume nothing until restarted. Only one
restart runs at a time, and none once the service is stopping; the broker redelivers the old
channel's unacknowledged messages. Health is `Degraded` until it consumes again, and
`ConsumingSince` starts a new period then.

Messages are acked (or dead-lettered) on the channel that delivered them, so a handler still running
when a set-up retry replaced the consumer channel cannot ack with a delivery tag from another
channel.

The bus also implements `IEventBusConsumerStatus` (`EventBus/Abstractions`): `ConsumingSince` is
when the consumer last started receiving without a break (from the injected `TimeProvider`), `null`
while it is starting, failed, its channel is closed or the broker cancelled it (the channel's
shutdown and the consumer's unregistration reset it; the next read once it consumes again starts a
new period). The orchestrator's saga timeout sweeper waits for a whole timeout of consuming before it
compensates anything ([CHECKOUT_SAGA.md](CHECKOUT_SAGA.md#timeouts)).

```bash
curl -k https://localhost:<service-port>/health   # Development only, like every ServiceDefaults endpoint
```

### 3. Stream subscribing flow (CDC)

1.  **Registration**: `AddStreamSubscription<TEvent, THandler>("mango.cdc.stream")` names a stream *queue* to read, not an exchange to bind. The stream and its bindings are declared from the broker's `definitions.json` at boot, so the log exists before any publisher or consumer does.
2.  **Positioning (startup)**: `RabbitMqStreamConsumer` loads the last processed offset from `ICdcOffsetStore` and attaches at `offset + 1` — or at `first` if there is none, replaying the whole retained log. The start-up runs in the background. It retries, with the queue consumer's backoff, while the broker is unreachable, the connection drops, the offset read hits a transient database error, or the stream does not exist yet (`basic.consume` answered with 404, logged at Warning with the stream name); any other failure stops it. The stream is missing until the `cdc-topology` job has imported the broker definitions, which on a cold start can be after ShoppingCart.API or ChatAgent.App starts reading (BUGHUNT-001). Those services deliberately do not wait for that job: if the import fails, they keep serving and report the missing stream as `Degraded`, instead of not starting at all (only Debezium waits for it).
3.  **Consuming**: records are processed strictly in order (a non-zero prefetch is mandatory on streams), and the position is checkpointed periodically.
4.  **Failure**: retried in process with backoff, because a stream has no redelivery; then dead-lettered so the reader can advance.
5.  **Shutdown**: the handler receives the consumer's stopping token. A record the shutdown interrupts is neither dead-lettered nor counted as processed, so the checkpoint stays before it and the next start reads it again (the handlers fence on the source LSN).

**Health.** `AddRabbitMQEventBus` also registers a `rabbitmq-stream-consumer` health check
(`EventBus.RabbitMQ/RabbitMqStreamConsumerHealthCheck.cs`). Like `rabbitmq-consumer`, it has no
`live` tag, so it fails readiness on `/health` without restarting the service.

| Stream consumer state | Health |
| --- | --- |
| The service reads no stream | `Healthy` |
| Starting, or retrying a transient failure (including a stream that does not exist yet) | `Degraded` |
| Every stream is read | `Healthy` |
| Start-up failed for a reason that is not transient (e.g. access refused, no `ICdcOffsetStore`, the offsets table missing) | `Unhealthy`, with the exception; also logged at Error |
| A stream's channel is closed, or the broker cancelled its consumer | `Unhealthy` |

See [CDC.md](CDC.md) for the ordering fence that makes replay safe.

---

## Configuration

### 1. AppHost (`Mango.AppHost`)

Define the RabbitMQ resource with explicit credentials to ensure connectivity across containers.

```csharp
// AppHost.cs
var rabbitUser = builder.AddParameter("rabbit-user", "user");
var rabbitPassword = builder.AddParameter("rabbit-password", "password");

var rabbitMq = builder.AddRabbitMQ(ResourceNames.EventBus, userName: rabbitUser, password: rabbitPassword)
    .WithManagementPlugin()
    .WithLifetime(ContainerLifetime.Persistent);

builder.AddProject<Projects.Orders_API>(ResourceNames.Services.OrdersApi)
    .WithReference(rabbitMq); 
```

Resource names come from `Mango.Core.Hosting.ResourceNames`, which the AppHost (a plain-library
reference, `IsAspireProjectResource="false"`) and the services share, so the connection name
`"eventbus"` and the database names are written once. Never change a value: a renamed database is
created empty beside the existing one.

### 2. Service (`Extensions/IntegrationEventsExtensions.cs`)

Register the Event Bus and subscriptions in the service's `AddIntegrationEvents()`, which
`Program.cs` calls as `builder.AddIntegrationEvents()`. Each service's
`IntegrationEventsExtensionsTests` pins the list, so add a new subscription there too.

**RabbitMQ:**
```csharp
public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
{
    builder.AddRabbitMQEventBus(ResourceNames.EventBus)
        .AddSubscription<OrderCreatedEvent, OrderCreatedHandler>("orders.events"); // Exchange Name

    return builder;
}
```

**RabbitMQ streams (CDC only):**
```csharp
builder.AddRabbitMQEventBus(ResourceNames.EventBus)
    .AddStreamSubscription<ProductCdcEvent, ProductCdcEventHandler>("mango.cdc.stream"); // Stream Name
```
Also register `services.AddScoped<ICdcOffsetStore, CdcOffsetStore>();` so the consumer can persist its position.

### 3. Settings (`appsettings.json`)

Configure the connection settings.

**RabbitMQ:**
```json
"EventBus": {
  "DomainName": "orders-events",
  "SubscriptionClientName": "orders-queue", // Queue Name
  "RetryCount": 5,
  "PublishAttemptTimeout": "00:00:30",      // Optional; per publish attempt
  "PrefetchCount": 20,                      // Optional; unacknowledged messages the queue consumer holds at a time
  "HandlerRetryCount": 6,                   // Optional; retries of a transient handler failure before dead-lettering (0 = off)
  "HandlerRetryBudget": "00:02:00",         // Optional; no handler retry starts (or waits) past this long after the first attempt
  "UnroutableEvents": [ "SomeUnsubscribedEvent" ], // Optional; published events nobody subscribes to

  // Optional; stream consumers only. Defaults shown.
  "Stream": {
    "PrefetchCount": 100,            // must be non-zero — streams reject basic.consume without it
    "CheckpointEveryMessages": 50,
    "CheckpointInterval": "00:00:10",
    "HandlerRetryCount": 5
  }
}
```

Both sections are validated when the host starts (`ValidateOnStart` with data annotations):
`DomainName` and `SubscriptionClientName` are required, `RetryCount` and both `HandlerRetryCount`s must be
0 or more (`0` turns that retry off: one attempt only), both `PrefetchCount`s and `CheckpointEveryMessages` at least 1, and the three durations positive.
A missing or invalid value stops the service with an `OptionsValidationException` that names the key,
for example `EventBus:SubscriptionClientName is required: the queue this service consumes from.`

---

## Transactional outbox

Publishing from inside a handler is not atomic with the database: a save that fails after the
publish leaves other services acting on something that never happened, and a publish that fails
after the save loses the event. The outbox (`src/Shared/Mango.Infrastructure/Outbox/`) closes both
gaps. ShoppingCart.API, Products.API, Orders.API, Payments.API and Mango.Orchestrators use it.

```mermaid
graph LR
    Handler -->|Enqueue + SaveChangesAsync| DB[(outbox_messages)]
    DB -->|commit wakes| Relay[OutboxRelay]
    Relay -->|PublishAsync, confirmed| Exchange{Exchange}
```

1. **Enqueue** — `IOutbox` adds an `OutboxMessage` to the handler's own `DbContext`. The handler's
   `SaveChangesAsync` writes it in the same transaction as the business change. A rollback or a
   failed save leaves no row, so nothing is published. Both methods are idempotent on the event Id:
   `Enqueue` skips an Id already tracked; `EnqueueAsync` also skips an Id already stored in any
   state (and never changes that row) — use it in any handler a redelivered message can replay.
2. **Wake** — `OutboxInterceptor` signals the relay once rows are committed: on `TransactionCommitted`
   inside `TxBehavior`, or straight after `SaveChanges` when no
   transaction is open (the saga's repository, and ShoppingCart's checkout, which is deliberately not
   a transaction request so that no transaction stays open during its Coupons.API call).
3. **Relay** — `OutboxRelay<TDbContext>`, a `BackgroundService` per service, claims due rows
   (`Pending`, or `InProgress` with an expired claim), publishes each with the relay's stopping
   token and a `PublishTimeout`, and marks it `Published`. A failed or timed-out publish goes back to
   `Pending` with exponential backoff; after `MaxAttempts` it becomes `Failed` and is kept for
   inspection. Without a signal the relay polls every `PollInterval`.
4. **Claim** — compare-and-set on the row's `concurrency_stamp`, so two instances never publish the
   same row; a crashed relay's claim expires after `ClaimDuration`. Each claim counts as an attempt,
   so a row that crashes the relay every time still ends up `Failed`.
5. **Clean up** — every `PruneInterval`, `Published` rows older than `PublishedRetention` are
   deleted, and `Failed` rows older than `FailedContentRetention` lose their `content` (the
   metadata stays).

**Delivery is at least once.** The row's `id` is the event's own `IntegrationEvent.Id`, so a retry
republishes the same Id and consumers de-duplicate on it (`IdentifiedBehavior` + processed messages,
in Orders.API, Products.API and, for `RestoreCart`, ShoppingCart.API). Once a row has been pruned, a replayed handler that re-sends the
same Id inserts and publishes it again. Payments.API de-duplicates on the checkout instead of the
message Id: one `payments` row per `CorrelationId`
([CHECKOUT_SAGA.md](CHECKOUT_SAGA.md#payments)).

**Consumers** register `IdentifiedBehavior` inside the transaction (Logging → Validation → Tx →
Identified → handler). It records the processed message first, with
`INSERT … ON CONFLICT (id) DO NOTHING` — keyed, like the existence check, by the message Id alone —
so the record commits with the command's changes and outbox rows, and a concurrent copy of the same
command waits, finds the record and is acknowledged quietly instead of running twice.

**Retried transactions start clean.** `TxBehavior` (which Orders.API also uses since REFACTOR-VSA-001) clears the
`DbContext` change tracker at the start of every execution-strategy attempt, so an attempt retried
after a transient failure (e.g. a failed `COMMIT`) never re-saves the failed attempt's tracked
entities or its `Added` outbox rows.

**One trace across the outbox (BUG-TRACE-001).** The relay publishes from a background service,
where no span is current, so on its own each publish would start a new trace. `OutboxMessage.Create`
therefore stores the current W3C trace context (`Activity.Current`) in `trace_parent` and
`trace_state`, and the relay publishes each row inside a `{EventName} outbox relay` span (source
`Mango.Infrastructure.Outbox`, kind `Internal`, registered by `AddOutbox`) whose parent is that
context. The bus's `{EventName} publish` span (`Producer`) is its child and puts the original trace
in the message's `traceparent` header; the consumer's `{EventName} receive` span (`Consumer`)
continues it. A checkout is one trace from the HTTP request to the last saga step, and a failed
attempt marks its relay span Error in that trace. Rows without a context publish under a new
trace: those written before migration `AddOutboxTraceContext`, and those a background job enqueues
(the saga timeout sweeper). Baggage is not carried.

### Known limits

- **Merge order.** REL-OUTBOX-001 reached master before REL-SAGA-001. A build between the two
  creates each orchestrator command with a random `Guid.NewGuid()` Id and has no status guards, so
  a redelivered `OrderCreatedEvent` or `StockReservedEvent` (for example republished by a relay
  whose claim expired) re-runs the step and reserves stock or charges a second time. REL-SAGA-001
  closes that: deterministic command Ids, status guards, and a replayed saga step that enqueues
  nothing ([CHECKOUT_SAGA.md](CHECKOUT_SAGA.md#idempotency)).
- Once a Published row has been pruned (`PublishedRetention`), a replay that re-sends the same Id
  inserts and publishes it again. Orders.API and Products.API de-duplicate that on the message Id,
  Payments.API on the checkout's `CorrelationId`. The orchestrator re-sends nothing on a replay.
- If the first copy of a command holds its transaction for a long time, a concurrent duplicate
  waits on the processed-message insert and can time out. A timeout is transient, so the consumer
  retries the duplicate, which then finds the record and is acked; only a wait that outlasts the
  retries is dead-lettered. That is noise, not loss: the first copy commits the work.

### Table `outbox_messages`

| Column | Notes |
| --- | --- |
| `id` | The event's `Id` (primary key) |
| `event_type` | `Namespace.Type, Assembly`, used to deserialize |
| `content` | The JSON payload; `NULL` once cleared on an old Failed row. Holds personal data such as e-mail addresses; never log it. Messages carry no card data, and the `ScrubCardDataFromOutbox` migrations strip it from rows written before that (see [CHECKOUT_SAGA.md](CHECKOUT_SAGA.md#payment-data)) |
| `state` | `0` Pending, `1` InProgress, `2` Published, `3` Failed |
| `attempts`, `next_attempt_at`, `last_error` | Retry bookkeeping; `attempts` counts claims; `next_attempt_at` is the claim expiry while InProgress |
| `created_at`, `published_at` | Indexed with `state` as `(state, created_at)` |
| `transaction_id` | The DB transaction that wrote it, for correlating with logs by hand (not indexed) |
| `trace_parent`, `trace_state` | W3C trace context of the span that enqueued the row; the relay publishes in that trace. `NULL` when there was none. A value too long for its column (55 / 512) is dropped, never truncated |

### Adopting it in a service (DI requirements)

```csharp
// Extensions/IServiceCollectionExtensions.cs
services.AddPostgresDbContext<MyDbContext>(connectionString,
    doMoreDbContextOptionsConfigure: (sp, options) => options.AddInterceptors(
        sp.GetRequiredService<PerformanceInterceptor>(),
        sp.GetRequiredService<OutboxInterceptor>()));
services.AddOutbox<MyDbContext>(); // IOutbox, the relay, OutboxOptions

// MyDbContext.OnModelCreating
modelBuilder.ApplyOutboxConfiguration();
```

Then add a migration and register `AddRabbitMQEventBus` as usual — the relay publishes through `IEventBus`.

### Configuration (`appsettings.json`, optional — defaults shown)

```json
"Outbox": {
  "BatchSize": 20,
  "PollInterval": "00:00:05",
  "PublishTimeout": "00:02:00",
  "ClaimDuration": "00:05:00",
  "MaxAttempts": 20,
  "RetryBaseDelay": "00:00:01",
  "RetryMaxDelay": "00:05:00",
  "PublishedRetention": "1.00:00:00",
  "FailedContentRetention": "7.00:00:00",
  "PruneInterval": "01:00:00"
}
```

The settings are validated at startup (`ValidateOnStart`): counts and durations must be positive,
`RetryMaxDelay >= RetryBaseDelay`, and **`ClaimDuration` must exceed `PublishTimeout`**.
`PublishTimeout` caps one publish, the bus's own retries and per-attempt timeouts included, so a
claim always outlives the publish it covers and a second relay cannot take the row over mid-publish.

### Operating it

```sql
-- What is stuck or failed?
SELECT id, event_type, state, attempts, next_attempt_at, last_error
FROM outbox_messages WHERE state IN (0, 1, 3) ORDER BY created_at;

-- Retry a Failed row once the cause is fixed (only while it still has its content).
UPDATE outbox_messages SET state = 0, attempts = 0, next_attempt_at = now()
WHERE id = '<id>' AND content IS NOT NULL;
```

### How to test

- Unit tests: `dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj`
  (relay, claim, backoff, timeouts, cleanup, idempotent enqueue, settings validation, interceptor,
  `IdentifiedBehavior`, trace context) and `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj`
  (confirms, retries, timeouts, unroutable messages, `traceparent` header and span kinds).
- Trace, with the AppHost running: check out, then query Loki for the request's `trace_id` (see
  [OBSERVABILITY.md](OBSERVABILITY.md#querying)); the log lines of ShoppingCart.API,
  Mango.Orchestrators, Orders.API, Products.API and Payments.API share it.
- Manually, with the AppHost running: stop the RabbitMQ container, check out a cart — the request
  succeeds and the row waits as `Pending` in `outbox_messages` with a growing `attempts`. Start
  RabbitMQ again and the saga continues within the retry delay.

---

## Usage Guide

### Defining Events
Events must be `record` types inheriting from `IntegrationEvent`.

```csharp
public record OrderCreatedEvent(Guid OrderId, string UserId) : IntegrationEvent;
```

### Publishing
In a service with a database, inject `IOutbox` and enqueue the event **before** the handler's
`SaveChangesAsync`, so the event and the business change commit together:

```csharp
internal class Handler(OrdersDbContext dbContext, IOutbox outbox)
    : IRequestHandler<Command, ResultModel<Guid>>
{
    public async Task<ResultModel<Guid>> HandleAsync(Command request, CancellationToken cancellationToken)
    {
        dbContext.OrderHeaders.Add(orderHeader);
        outbox.Enqueue(new OrderCreatedEvent(request.CorrelationId, orderHeader.Id));
        await dbContext.SaveChangesAsync(cancellationToken);

        return ResultModel<Guid>.Create(orderHeader.Id);
    }
}
```

Only a service without a database (today, Payments.API) injects `IEventBus` and calls
`PublishAsync` directly, and it must not do so inside a database transaction. Pass a bounded
cancellation token (Payments.API links the handler's token with a 60 s timeout), or the bus's own
retries can hold the consumer for minutes.

### Handling
Implement `IIntegrationEventHandler<T>`.

```csharp
public class OrderCreatedHandler(ISender mediator) : IIntegrationEventHandler<OrderCreatedEvent>
{
    public async Task HandleAsync(OrderCreatedEvent @event, CancellationToken cancellationToken)
    {
        // Pass the token on: it is the consumer's stopping token, so a shutdown stops this work
        // and the message is redelivered (see Subscribing Flow).
        await mediator.SendAsync(new ProcessOrder.Command { OrderId = @event.OrderId }, cancellationToken);
    }
}
```
