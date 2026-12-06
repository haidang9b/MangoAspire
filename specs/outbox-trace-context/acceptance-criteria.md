# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given an activity with a W3C id is current, when `OutboxMessage.Create` builds a row,
  then `TraceParent` is that activity's `Id` (`00-<trace id>-<span id>-<flags>`) and `TraceState`
  its `TraceStateString`.
  - Evidence: `dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj` ->
    `Passed!  - Failed:     0, Passed:   140, Skipped:     0, Total:   140`. xUnit
    `Create_When_W3CActivityIsCurrent_Then_CapturesItsTraceparentAndTracestate`,
    `Create_When_CurrentActivityIsNotSampled_Then_CapturesItsTraceparentWithTheFlagOff`. Red check:
    with `Create` capturing nothing, both failed.
- [x] AC-2: Given no activity is current, or the current one has a hierarchical id, when
  `OutboxMessage.Create` builds a row, then `TraceParent` and `TraceState` are null and the rest of
  the row is unchanged.
  - Evidence: xUnit `Create_When_NoActivityIsCurrent_Then_CapturesNoTraceContextAndBuildsTheRowAsBefore`,
    `Create_When_CurrentActivityHasAHierarchicalId_Then_CapturesNoTraceContext` (same run).
- [x] AC-3: Given the current activity's `tracestate` is longer than 512 characters, when
  `OutboxMessage.Create` builds a row, then `TraceParent` is captured and `TraceState` is null.
  - Evidence: xUnit `Create_When_TracestateIsLong_Then_KeepsItOnlyUpTo512CharactersAndAlwaysKeepsTheTraceparent`
    (512 kept, 513 dropped; the `traceparent` kept in both).
- [x] AC-4: Given a handler enqueues an event through `IOutbox` while an activity is current, when
  it saves, then the stored `outbox_messages` row holds that activity's `trace_parent` and
  `trace_state`.
  - Evidence: xUnit `Enqueue_When_AnActivityIsCurrent_Then_StoresItsTraceContextWithTheRow` (saved
    through `DbContextOutbox`, read back with a new context).
- [x] AC-5: Given a due row with a stored trace context, when the relay publishes it, then
  `IEventBus.PublishAsync` runs inside an `Internal` span of the `Mango.Infrastructure.Outbox`
  source whose trace id is the stored trace id, whose parent span id is the stored span id, and
  which is tagged with the event Id; the row is marked Published as before.
  - Evidence: xUnit `PublishPendingAsync_When_RowCarriesTraceContext_Then_PublishesInAChildOfTheEnqueuingSpan`
    (source, `Internal`, trace id, parent span id, remote parent, `messaging.message.id`, row
    Published). Red check: with the relay span disabled it failed, and with `isRemote: false` too.
    The span ends with its publish: xUnit
    `PublishPendingAsync_When_BatchMixesRowsWithAndWithoutContext_Then_OnlyTheFirstPublishRunsInItsTrace`
    (the next row's publish and all four saves run with no current span).
- [x] AC-6: Given a due row with no stored trace context (written before the migration) or one that
  does not parse, when the relay publishes it, then it is published and marked Published as before,
  with no relay span around the publish.
  - Evidence: xUnit `PublishPendingAsync_When_RowHasNoTraceContext_Then_PublishesOutsideAnyRelaySpanAsBefore`,
    `PublishPendingAsync_When_StoredTraceparentDoesNotParse_Then_PublishesOutsideAnyRelaySpan` (2 cases).
- [x] AC-7: Given a due row with a stored trace context whose publish fails, when the relay records
  the failure, then the relay span ends with status Error and the row goes back to Pending with
  backoff as before.
  - Evidence: xUnit `PublishPendingAsync_When_PublishFailsUnderStoredTraceContext_Then_RelaySpanEndsWithErrorAndRowIsRetried`
    (2 cases: a broker failure retried with backoff, an unroutable event at `RetryMaxDelay`). A
    shutdown is not a failure: `PublishPendingAsync_When_TheRelayStopsMidPublish_Then_RelaySpanIsNotMarkedError`.
    Red check: without the unroutable branch's tags, or without the shutdown condition, each failed.
- [x] AC-8: Given a host that calls `AddOutbox` and builds an OpenTelemetry tracer provider (as
  `Mango.ServiceDefaults` does), when the relay starts a span, then the tracer provider records it.
  - Evidence: xUnit `AddOutbox_When_HostBuildsATracerProvider_Then_ItRecordsTheRelaySpans` (tracer
    provider built from DI with a recording processor; 2 cases: `AddOutbox` before and after
    `AddOpenTelemetry`). Red check: without the registration in
    `AddOutbox` it failed.
- [x] AC-9: Given an activity is current, when `RabbitMQEventBus.PublishAsync` publishes an event,
  then its publish span is a `Producer` child of that activity, and the message's `traceparent`
  header carries the current trace id and the publish span's id.
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` ->
    `Passed!  - Failed:     0, Passed:    49, Skipped:     0, Total:    49`. xUnit
    `PublishAsync_When_AnActivityIsCurrent_Then_PublishesAProducerChildAndInjectsItsTraceIntoTheHeaders`.
    Red check: with the kind back to `Client` it failed.
- [x] AC-10: Given a delivered message whose `traceparent` header names a trace, when
  `OnMessageReceived` handles it, then its receive span is a `Consumer` span in that trace whose
  parent span id is the header's span id.
  - Evidence: xUnit `OnMessageReceived_When_TraceparentHeaderPresent_Then_ReceiveSpanIsAConsumerInThatTrace`
    (header flags `03`, as .NET 11 injects them). Red check: with the kind back to `Client` it failed.
- [x] AC-11: Given each outbox `DbContext` (ShoppingCart.API, Mango.Orchestrators, Orders.API,
  Products.API, Payments.API), when its model is compared with its migrations, then there are no
  pending model changes, and its latest migration `AddOutboxTraceContext` adds only the nullable
  columns `trace_parent` `character varying(55)` and `trace_state` `character varying(512)` to
  `outbox_messages`.
  - Evidence: xUnit `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse`
    in ShoppingCart.API.Tests, Orders.API.Tests, Products.API.Tests, Payments.API.Tests and the new
    `SagaDbContextTests` (`dotnet test MangoAspire.sln`, all passed).
    `dotnet ef migrations script <previous> AddOutboxTraceContext` for each of the five prints only
    `ALTER TABLE outbox_messages ADD trace_parent character varying(55);`,
    `ALTER TABLE outbox_messages ADD trace_state character varying(512);` and the history insert.
- [x] AC-12: (lead e2e) Given the stack running with the Grafana stack on, when a customer checks
  out through the gateway with a known `traceparent` and the saga completes, then Loki holds log
  lines with that `trace_id` from `shoppingcart-api`, `mango-saga-orchestrators`, `orders-api`,
  `products-api` and `payments-api` (on `master`, from `shoppingcart-api` only, plus the gateway if
  it logs).
  - Evidence: lead e2e 2026-12-06 at `6904c24`, Duende and OpenIddict `pnpm --dir tests/e2e test` ->
    79/79 each. The test plan's Lead verification script, `traceparent` trace id
    `0c7cc099c71194907ee74fd560a012dc`: Loki `query_range` with `| trace_id="0c7cc099c71194907ee74fd560a012dc"`
    -> `shoppingcart-api` 9, `mango-saga-orchestrators` 33, `orders-api` 29, `products-api` 17,
    `payments-api` 14 lines. Before the fix (the BUG-ORDER-001 branch, outbox code equal to
    `master`), trace id `a5769ef1b171bae9c4cfae0896b4f2a4` -> `shoppingcart-api` 9 lines only.
- [x] AC-13: Given a due row whose stored context was not sampled (no Recorded flag) and
  OpenTelemetry's default parent-based sampler, when the relay publishes it, then
  `IEventBus.PublishAsync` runs inside an unrecorded relay span with the stored trace id and parent
  span id, so the bus injects that trace instead of starting a new one (added at the lead's review,
  2026-12-06).
  - Evidence: xUnit `PublishPendingAsync_When_StoredParentWasNotSampled_Then_PublishesInAnUnrecordedSpanOfTheSameTrace`
    (`OutboxTracingTests`: a real `TracerProvider`, in its own non-parallel collection) proves the
    relay half; `PublishAsync_When_TheCurrentSpanIsNotSampled_Then_InjectsItsContextUnrecorded`
    (`RabbitMQEventBusTracingTests`, real `TracerProvider` on the bus's source) proves the bus half:
    the `traceparent` header carries the unrecorded span's trace and span id, Recorded off. Red
    check: with `isRemote: false` the first failed; without the bus's fallback to the current span
    the second failed.
- [x] AC-14: Given an in-process telemetry listener that throws in `Sample` or `ActivityStarted`,
  when the relay publishes a row with a stored context, then the row is published and its outcome
  recorded as before, with no span left current (added at the code review, 2026-12-06).
  - Evidence: xUnit `PublishPendingAsync_When_AListenerThrows_Then_PublishesAndRecordsTheOutcomeAsBefore`
    (2 cases). Red check: without the catch in `StartRelayActivity` both failed.

## Non-functional
- [x] Security: no new endpoint or configuration; spans and the new columns hold trace ids and
  vendor flags only, never the event payload.
  - Evidence: xUnit `PublishPendingAsync_When_RowCarriesTraceContext_Then_PublishesInAChildOfTheEnqueuingSpan`
    asserts the relay span's tags omit the payload; `dotnet ef migrations script` prints only the two
    trace columns.
- [ ] Performance: capturing is two string reads per enqueued event; publishing adds one span per
  attempt. No new query or index.
- [x] Compatibility: the migrations only add nullable columns; rows written before them publish
  as before (AC-6), and an older build keeps working against a migrated database.
  - Evidence: `dotnet ef migrations script` -> `ALTER TABLE outbox_messages ADD trace_parent character varying(55);`
    (nullable, no default, no backfill); xUnit
    `PublishPendingAsync_When_RowHasNoTraceContext_Then_PublishesOutsideAnyRelaySpanAsBefore`.

## Out of scope (reminder)
- Baggage; traces for messages the saga timeout sweeper starts; backfilling rows already in an
  outbox; a trace store in the Grafana stack; renaming spans.
