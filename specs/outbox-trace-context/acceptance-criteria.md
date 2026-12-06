# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given an activity with a W3C id is current, when `OutboxMessage.Create` builds a row,
  then `TraceParent` is that activity's `Id` (`00-<trace id>-<span id>-<flags>`) and `TraceState`
  its `TraceStateString`.
- [ ] AC-2: Given no activity is current, or the current one has a hierarchical id, when
  `OutboxMessage.Create` builds a row, then `TraceParent` and `TraceState` are null and the rest of
  the row is unchanged.
- [ ] AC-3: Given the current activity's `tracestate` is longer than 512 characters, when
  `OutboxMessage.Create` builds a row, then `TraceParent` is captured and `TraceState` is null.
- [ ] AC-4: Given a handler enqueues an event through `IOutbox` while an activity is current, when
  it saves, then the stored `outbox_messages` row holds that activity's `trace_parent` and
  `trace_state`.
- [ ] AC-5: Given a due row with a stored trace context, when the relay publishes it, then
  `IEventBus.PublishAsync` runs inside an `Internal` span of the `Mango.Infrastructure.Outbox`
  source whose trace id is the stored trace id, whose parent span id is the stored span id, and
  which is tagged with the event Id; the row is marked Published as before.
- [ ] AC-6: Given a due row with no stored trace context (written before the migration) or one that
  does not parse, when the relay publishes it, then it is published and marked Published as before,
  with no relay span around the publish.
- [ ] AC-7: Given a due row with a stored trace context whose publish fails, when the relay records
  the failure, then the relay span ends with status Error and the row goes back to Pending with
  backoff as before.
- [ ] AC-8: Given a host that calls `AddOutbox` and builds an OpenTelemetry tracer provider (as
  `Mango.ServiceDefaults` does), when the relay starts a span, then the tracer provider records it.
- [ ] AC-9: Given an activity is current, when `RabbitMQEventBus.PublishAsync` publishes an event,
  then its publish span is a `Producer` child of that activity, and the message's `traceparent`
  header carries the current trace id and the publish span's id.
- [ ] AC-10: Given a delivered message whose `traceparent` header names a trace, when
  `OnMessageReceived` handles it, then its receive span is a `Consumer` span in that trace whose
  parent span id is the header's span id.
- [ ] AC-11: Given each outbox `DbContext` (ShoppingCart.API, Mango.Orchestrators, Orders.API,
  Products.API, Payments.API), when its model is compared with its migrations, then there are no
  pending model changes, and its latest migration `AddOutboxTraceContext` adds only the nullable
  columns `trace_parent` `character varying(55)` and `trace_state` `character varying(512)` to
  `outbox_messages`.
- [ ] AC-12: (lead e2e) Given the stack running with the Grafana stack on, when a customer checks
  out through the gateway with a known `traceparent` and the saga completes, then Loki holds log
  lines with that `trace_id` from `shoppingcart-api`, `mango-saga-orchestrators`, `orders-api`,
  `products-api` and `payments-api` (on `master`, from `shoppingcart-api` only, plus the gateway if
  it logs).

## Non-functional
- [ ] Security: no new endpoint or configuration; spans and the new columns hold trace ids and
  vendor flags only, never the event payload.
- [ ] Performance: capturing is two string reads per enqueued event; publishing adds one span per
  attempt. No new query or index.
- [ ] Compatibility: the migrations only add nullable columns; rows written before them publish
  as before (AC-6), and an older build keeps working against a migrated database.

## Out of scope (reminder)
- Baggage; traces for messages the saga timeout sweeper starts; backfilling rows already in an
  outbox; a trace store in the Grafana stack; renaming spans.
