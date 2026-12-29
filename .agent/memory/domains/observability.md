# Observability — traces across services

Human docs: `docs/OBSERVABILITY.md` (Grafana/Loki/Prometheus stack, queries) and `docs/EVENT_BUS.md`
→ Transactional outbox (trace context). Traces go to the Aspire dashboard only; Loki has logs, each
with `trace_id` as structured metadata (`{service_name=~".+"} | trace_id="<32 hex>"`).

## How a checkout stays one trace (BUG-TRACE-001)

- Hops: HTTP (ASP.NET Core / HttpClient, W3C headers), RabbitMQ (`RabbitMQEventBus` injects and
  extracts with OpenTelemetry's default propagator), and the outbox
  (`outbox_messages.trace_parent` / `trace_state`).
- The relay runs in a `BackgroundService` with no current span. `OutboxMessage.Create` captures
  `Activity.Current` (W3C only; over-long values dropped); `OutboxProcessor` publishes inside
  `{Event} outbox relay` (source `Mango.Infrastructure.Outbox`, registered by `AddOutbox` with
  `ConfigureOpenTelemetryTracerProvider`) parented on the stored context. Without a listener on that
  source the span is null and each publish is a new root: the REL-OUTBOX-001 regression's shape.
- The stored parent is parsed with `isRemote: true` on purpose: for a remote unsampled parent the
  SDK's parent-based sampler still creates an unrecorded span (PropagationData), for a local one it
  creates none. So unsampled traces keep their id across the relay.
- Span kinds: bus publish `Producer`, bus receive `Consumer`, relay `Internal`.
- Not carried: baggage (nothing uses it). New traces by design: messages the saga timeout sweeper
  enqueues, and rows written before migration `AddOutboxTraceContext`.

## Gotchas

- SQL is not logged by default: every EF service's `appsettings.json` sets
  `Microsoft.EntityFrameworkCore.Database.Command` to `Warning` (failed commands still log at Error),
  and `TxBehavior`/`ValidationBehavior`/`IdentifiedBehavior` log per command at Debug (PERF-API-001);
  only a skipped duplicate ("already processed") stays at Information, and a request that fails
  validation is a Warning. Lower those categories locally to see the rest.
- A failed validation is no longer an Error log or a failed span (REFACTOR-VALIDATION-001): search for
  "failed validation". The line names the request type, fields and rules (`Code: NotEmptyValidator`),
  never the error message, because FluentValidation's own texts can repeat the submitted value
  ("You entered 7777").
- Logs are Microsoft.Extensions.Logging + OpenTelemetry, not Serilog: `{@X}` is only a placeholder
  name, and a non-primitive value renders with `ToString()` in the formatted message
  (`IncludeFormattedMessage = true`) and in the exported attribute. A class prints its type name; a
  `record` (`ResultModel<T>`, most DTOs) prints every property, nested records too. That is how
  order customers' name/email/phone reached the logs (SEC-LOG-002). SEC-LOG-001's card data leaked
  another way: the raw JSON body was put on a span tag and in a `{Message}` warning. The pipeline
  behaviours now log type names, ids and `IsError`, never a request or response object.
- `RabbitMQTelemetry` reads `Propagators.DefaultTextMapPropagator` once, when constructed. It is a
  no-op until the OpenTelemetry SDK's static constructor runs; in the services the logger provider
  triggers that while the host builds, before hosted services (checked in a scratch host). Unit
  tests build no SDK: call `Sdk.SetDefaultTextMapPropagator(...)` (trace context + baggage) before
  creating the bus, or no header is injected.
- .NET 11 sets W3C level 2's random-trace-id flag (`0x02`): an activity's W3C id and the
  OpenTelemetry-injected `traceparent` end in `-03` / `-02`, not `-01` / `-00`. Compare parsed fields and the
  Recorded bit, never the flags text.
- An `ActivitySource` takes the highest sampling result of all process-wide listeners. A test that
  asserts what the SDK's sampler decides needs a `DisableParallelization` collection
  (`OutboxTracingTests`); other span tests filter what they collect by their own trace id.
