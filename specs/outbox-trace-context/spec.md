# Outbox trace context

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-06

## Problem
Bug BUG-TRACE-001. A checkout no longer produces one end-to-end trace in OpenTelemetry. The
messages still reach every service and the saga completes; only the trace is broken.

Repro, on `origin/master` at `f66ba14` with the AppHost running:

1. A customer checks out: `POST /api/carts/checkout` through the gateway.
2. Open the Aspire dashboard's traces, or query Loki for the request's `trace_id`.
3. **Observed:** the request's trace holds the gateway and ShoppingCart.API only. The
   `CartCheckedOutEvent publish` span is the root of a second trace, and every later hop through an
   outbox (orchestrator command → Orders/Products/Payments → their result event → orchestrator)
   starts yet another one. Loki shows log lines under the request's `trace_id` from
   `shoppingcart-api` (and the gateway) only.
4. **Expected:** one trace from the checkout request to the order's completion, with the spans and
   log lines of ShoppingCart.API, Mango.Orchestrators, Orders.API, Products.API and Payments.API,
   as when the publish still ran inside the request.

**Root cause.** REL-OUTBOX-001 (#52, commit `3f28b2b`) replaced the in-request
`eventBus.PublishAsync` in `CheckoutHandler` (and every other publishing handler) with
`IOutbox.Enqueue`. The row it writes (`OutboxMessage`) stores the payload, type, state and
`TransactionId`, but no trace context. `OutboxRelay`, a `BackgroundService`, publishes it later
through `OutboxProcessor` with no `Activity.Current`, so `RabbitMQEventBus.PublishAsync` starts its
`{routingKey} publish` span as a new root and injects that new trace into the message headers.
Consumers (`OnMessageReceived`, `RabbitMqStreamConsumer`) continue whatever trace they receive, so
each outbox hop starts a new trace. The OpenTelemetry set-up is not at fault:
`Mango.ServiceDefaults` exports traces, `EventBusRabbitMQ` is a registered source, and the default
propagator is W3C trace context + baggage by the time `RabbitMQTelemetry` reads it (checked in a
scratch host built like the services: `CompositeTextMapPropagator`).

Affected hops, all five outbox services: ShoppingCart.API (`CartCheckedOutEvent`),
Mango.Orchestrators (`SagaDbContext`: every saga command and `CheckoutFailedEvent`), Orders.API
(`OrderCreatedEvent`, `OrderCompletedEvent`, `OrderCancelledEvent`), Products.API
(`StockReservedEvent`, `StockReservationFailedEvent`) and Payments.API (`PaymentSucceededEvent`,
`PaymentFailedEvent`).

## User & outcome
- **Developer / operator:** a checkout has one trace id, from the gateway request to the last saga
  step, in the Aspire dashboard and on the Loki log lines (`trace_id`) of all five services. A
  relay attempt that fails is recorded in that same trace.
- **Shopper:** no visible change.

## Scope
### In
- `OutboxMessage.Create` captures the current W3C trace context into two new nullable columns,
  `trace_parent` and `trace_state`, on `outbox_messages`.
- `OutboxProcessor` publishes each row inside a short span, from a new `ActivitySource`
  (`Mango.Infrastructure.Outbox`), whose parent is the stored context. The bus's publish span
  becomes its child and carries the original trace to the consumer.
- `AddOutbox` registers that source with OpenTelemetry tracing.
- One EF Core migration per outbox `DbContext`, `AddOutboxTraceContext`: ShoppingCart.API,
  Mango.Orchestrators (`SagaDbContext`), Orders.API, Products.API, Payments.API.
- `RabbitMQEventBus` span kinds: the publish span becomes `Producer` and the receive span
  `Consumer` (both `Client` today).
- Unit tests; `docs/EVENT_BUS.md`, `docs/OBSERVABILITY.md`; project memory.

### Out
- **Baggage.** Not stored or restored. Nothing in the solution sets or reads baggage (only
  `RabbitMQEventBus` and `RabbitMqStreamConsumer` copy it between messages), no client sends a
  `baggage` header, and storing it would persist arbitrary, caller-supplied key/value pairs of
  unbounded size next to the payload. Add a column if baggage is ever used.
- **Messages that no request or message started**: the saga timeout sweeper's compensation commands
  and `CheckoutFailedEvent`. They have no ambient trace, so they start their own, as today. Joining
  them to the checkout's trace would need a trace context on the saga state.
- **Rows already in an outbox** when the migration runs: they have no stored context and publish as
  today (a new trace). No backfill.
- A trace store in the Grafana stack (Tempo): traces still go to the Aspire dashboard only.
- Span names, `messaging.*` tags and `RabbitMqStreamConsumer` (CDC, already `Consumer`, not fed by
  the outbox).
- An automated end-to-end test of the trace: the lead verifies it on the running stack (AC-12).

## Constraints & assumptions
- **Capture** (in `OutboxMessage.Create`, the one factory every row goes through):
  - `trace_parent` = `Activity.Current.Id` when its `IdFormat` is W3C:
    `00-<32 hex trace id>-<16 hex span id>-<2 hex flags>`, 55 characters. `trace_state` =
    `Activity.Current.TraceStateString`.
  - No current activity, or a hierarchical id: both stay `NULL`.
  - A `tracestate` longer than 512 characters (the length W3C asks vendors to propagate) is dropped,
    not truncated (a cut could split a list member); the `traceparent` is kept.
  - Capturing never throws, so it can never fail the business save.
  - A sampled-out span is captured too (flags `00`), so the hops after it keep the same trace and
    sampling decision.
  - Every production row comes through `Create`: `DbContextOutbox` is its only caller, the
    orchestrator enqueues through `IOutbox`, and `SagaRepository` reads or deletes rows but never
    creates one. The only other writer is Orders' one-off data migration
    `MoveIntegrationEventLogToOutbox`; its rows have no context.
- **Restore** (in `OutboxProcessor`, per publish attempt):
  - `ActivityContext.TryParse(trace_parent, trace_state, isRemote: true, …)` gives the parent of a
    span named `{EventName} outbox relay`, kind `Internal`, tagged `messaging.message.id` (the
    event Id) and `mango.outbox.attempt`. Never the payload: events carry personal data.
  - The span covers deserialising, publishing (the bus's publish span is its child) and the
    outcome's log line, but not the database save. A failed or unroutable attempt sets the span's
    status to Error with the exception tags, so it shows in the checkout's trace.
  - The stored context becomes the parent, not a span link: the user asked for one trace, and the
    Aspire dashboard follows parents. A retry hours later still lands in the original trace, which
    is accurate.
  - No stored context, or one that does not parse: no relay span, publish as today.
  - An unsampled parent (no Recorded flag) is not a gap (lead review, AC-13): parsed with
    `isRemote: true`, it makes OpenTelemetry's parent-based sampler create an unrecorded span
    rather than none, so the bus injects that span's context and the later hops keep the trace id,
    unrecorded, as an unsampled request did before REL-OUTBOX-001. A local parent would get no span,
    and the publish would fall back to a new root.
- **Registration:** `AddOutbox` calls `ConfigureOpenTelemetryTracerProvider(… AddSource(…))`. It adds
  the source to whatever tracer provider the host builds (`Mango.ServiceDefaults`) without starting
  the SDK itself. Without the registration no listener samples the relay span, and the publish falls
  back to a new root.
- **Persistence:** `trace_parent` `character varying(55)` and `trace_state`
  `character varying(512)`, both nullable, no default, no index, on `outbox_messages` in
  `shoppingcartdb`, `sagaorchestratorsdb`, `orderdb`, `productdb` and `paymentdb`. Each migration
  sorts after that project's latest and is applied on start by `MigrateDatabaseAsync`. An older
  build still runs against a migrated database: it neither writes nor reads the new columns.
- **Tooling:** EF Core is held at 10.0.15 (`.agent/memory/stack.md`), so the installed `dotnet-ef`
  10.0.5 generates the migrations, with `--project` and `--startup-project` set to the service.
- **Span kinds:** per the OpenTelemetry messaging conventions, the span whose context travels in
  the message is a `Producer`, and the span that processes a pushed message is a `Consumer`, as
  `RabbitMqStreamConsumer` already does.
- **Packages:** `Mango.Infrastructure` references `OpenTelemetry.Api.ProviderBuilderExtensions`
  1.17.0 (central, same version as the rest of OpenTelemetry), which defines
  `ConfigureOpenTelemetryTracerProvider`. It used to arrive only through
  `Aspire.Npgsql.EntityFrameworkCore.PostgreSQL` (changed at the code review, 2026-12-06).
- **Privacy:** `traceparent` is ids and flags only. `tracestate` is copied from whatever the inbound
  request or message carried, so it is client-supplied and could hold anything: it is bounded (512
  characters, longer is dropped), stored next to the payload, never displayed or logged by the
  outbox, and only sent on in the next message's header, as the bus already did before
  REL-OUTBOX-001. Stripping an inbound `tracestate` at the gateway is a possible follow-up, not
  done here (code review, 2026-12-06).
- No new endpoint, configuration key, event contract or frontend change.

## Open questions
None. The lead's brief (2026-12-06) delegated every technical choice; each is recorded under
`## Decisions` in the ticket.

## Related
- Ticket: `.agent/tickets/BUG-TRACE-001/ticket.md`
- Cause: `.agent/tickets/REL-OUTBOX-001/ticket.md`
- Docs: [docs/EVENT_BUS.md](../../docs/EVENT_BUS.md) → Transactional outbox;
  [docs/OBSERVABILITY.md](../../docs/OBSERVABILITY.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
