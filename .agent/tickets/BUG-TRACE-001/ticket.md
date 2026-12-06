---
id: BUG-TRACE-001
kind: bug
status: awaiting_approval
priority: normal
createdUtc: 2026-12-06T15:06:00Z
updatedUtc: 2026-12-06T16:18:00Z
completedUtc: null
tags: [observability, tracing, outbox, eventbus, rabbitmq, checkout-saga]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# BUG-TRACE-001 — Checkout trace breaks at every transactional-outbox hop

## Plan
*Approved by the user before Step 2 starts.*

### PR summary
Fix: the transactional outbox now stores each event's W3C trace context and the relay publishes in that trace, so a checkout is one trace across ShoppingCart, Orchestrators, Orders, Products and Payments (BUG-TRACE-001); publish/receive spans become Producer/Consumer. Deploy: migration `AddOutboxTraceContext` (five services) only adds two nullable columns to `outbox_messages`, applied on start; rows already in an outbox publish under a new trace, once.

### Requirement
Spec: `specs/outbox-trace-context/` — the failure, the acceptance criteria for the fix and the test plan live there.

From the user (2026-12-06): after creating an order there is no end-to-end trace in OpenTelemetry
(the Aspire dashboard). The messages reach the other services and the saga completes; each hop
shows up as a separate trace. The lead's analysis and outline fix were approved by the user ("please
commit and create a new branch to fix"); this ticket refines and verifies them.

### Repro
1. AppHost running; a customer checks out through the gateway (`POST /api/carts/checkout`).
2. Aspire dashboard → Traces, or Loki filtered on the request's `trace_id`.
- Observed: the request's trace holds the gateway and ShoppingCart.API only; `CartCheckedOutEvent
  publish` is the root of a new trace, and each later outbox hop starts another one.
- Expected: one trace across ShoppingCart.API, Mango.Orchestrators, Orders.API, Products.API and
  Payments.API. Exact `curl` + Loki steps: `specs/outbox-trace-context/test-plan.md` → Lead verification.

### Root cause
Confirmed as the lead described. REL-OUTBOX-001 (#52, `3f28b2b`) replaced the in-request
`eventBus.PublishAsync` (`CheckoutHandler`, diff line `- await eventBus.PublishAsync(checkedOutEvent);`)
with `outbox.Enqueue`. `OutboxMessage` stores no trace context; `OutboxRelay` (a `BackgroundService`)
→ `OutboxProcessor.PublishAsync` → `eventBus.PublishAsync` runs with no `Activity.Current`, so
`RabbitMQEventBus.PublishAsync` (`RabbitMQEventBus.cs:111`) starts a root `… publish` span and
injects that new trace. Consumers continue what they receive (`RabbitMQEventBus.cs:530-537`,
`RabbitMqStreamConsumer.cs:290-293`).

One precision: OpenTelemetry's default propagator is a no-op until the SDK's static constructor
runs, and `RabbitMQTelemetry` reads it once, at construction. A scratch host configured like
`Mango.ServiceDefaults` (OTel logging + tracing, then a singleton hosted service reading
`Propagators.DefaultTextMapPropagator` in its constructor) printed
`OpenTelemetry.Context.Propagation.CompositeTextMapPropagator`, so cross-service propagation itself
works and the outbox is the only break.

All five outbox users are affected: ShoppingCart.API, Mango.Orchestrators (`SagaDbContext`; the
orchestrator enqueues through `IOutbox`, `SagaRepository` creates no rows), Orders.API, Products.API,
Payments.API. `DbContextOutbox.Add` is the only production caller of `OutboxMessage.Create`.

### Fix
- `Mango.Infrastructure/Outbox`: `OutboxMessage` gets `TraceParent`/`TraceState`, captured in
  `Create` from `Activity.Current`; `OutboxMessageConfiguration` maps them (55 / 512, nullable); a
  new `OutboxTelemetry` (static `ActivitySource` `Mango.Infrastructure.Outbox`) starts the relay span
  from the stored context; `OutboxProcessor` publishes inside it; `AddOutbox` registers the source
  with OpenTelemetry tracing.
- Migrations `AddOutboxTraceContext` in ShoppingCart.API, Mango.Orchestrators, Orders.API,
  Products.API, Payments.API.
- `EventBus.RabbitMQ/RabbitMQEventBus.cs`: publish span `Producer`, receive span `Consumer`.

### Regression test
- `tests/Mango.Infrastructure.Tests/Outbox/`: `OutboxMessageTests` (new), `DbContextOutboxTests`,
  `OutboxProcessorTests`, `OutboxTracingTests` (new).
- `tests/EventBus.RabbitMQ.Tests/`: `RabbitMQEventBusPublishTests` (traceparent header, Producer),
  `RabbitMQEventBusTests` (receive span parent, Consumer).
- `tests/Services/Mango.Orchestrators.Tests/Data/SagaDbContextTests.cs` (new, pending model
  changes); the four existing `HasPendingModelChanges` tests cover the other migrations.
- Lead e2e (AC-12): Loki by `trace_id` after a checkout with a known `traceparent`.

### Risks and open questions
- No open questions (see Decisions). Risks: rows already in an outbox at deploy publish under a new
  trace once; the five migrations run on the shared dev databases (nullable columns only, so `master`
  and sibling branches keep working).
- Merge with BUG-ORDER-001: if it adds an Orders.API migration, both branches edit
  `OrdersDbContextModelSnapshot.cs` (different entities); the second to merge re-checks
  `HasPendingModelChanges` after the merge.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior — from code and git history (the stack
    is the user's and the lead runs e2e); the Loki repro is written into the test plan for the lead
  - [x] Identify root cause
  - [x] Write `specs/outbox-trace-context/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — approved by the lead; fix approach approved by the user on 2026-12-06 ("please commit and create a new branch to fix")
  - [x] ~~set activeTicketId~~ — skipped: parallel run, the brief forbids editing `.agent/state/current.json`
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s) — `462ed45` (outbox, five migrations), `432614c` (span kinds)
  - [x] Add or update a regression test that fails before the fix and passes after — red checks:
    capture and relay span disabled, kinds back to `Client` → 10 failed; registration removed and
    `isRemote: false` → 3 failed; all pass with the fix
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — `dotnet test MangoAspire.sln`: 1058
    passed, 0 failed (24 new, after the code review), also with `DOTNET_ENVIRONMENT`/`ASPNETCORE_ENVIRONMENT=Testing`;
    no SPA change
  - [x] Zero compiler warnings (fix-warnings) — no new ones: 106 before and after (`--no-incremental`),
    the sorted warning lists identical; `dotnet format --verify-no-changes --include <28 changed .cs>` clean
  - [x] AC-12 (`lead e2e`): Loki by `trace_id` after a checkout; plus the lead's full e2e run (Duende and OpenIddict)
    — lead e2e 2026-12-06 at `6904c24`: 79/79 under Duende and under OpenIddict; trace
    `0c7cc099c71194907ee74fd560a012dc` has log lines from all five services (9/33/29/17/14)
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/EVENT_BUS.md`, `docs/OBSERVABILITY.md`
  - [x] Conventional commit created
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious — new
    `domains/observability.md` (indexed), pointer in `domains/checkout-saga.md`
  - [ ] Lead review + e2e; PR merged; then ship (spec `shipped`, ticket `completed`)

## Links
- Branch: `fix/BUG-TRACE-001-outbox-trace-context` (worktree `.claude/worktrees/agent-abc8f6df625fa3e7f`, from master `f66ba14`)
- Commits: `07ef226` spec and ticket; `462ed45` outbox trace context + migrations + tests; `432614c`
  span kinds + event-bus tests; then docs, memory and evidence (see `git log`)
- PRs:
- Files: `src/Shared/Mango.Infrastructure/Outbox/` (`OutboxMessage.cs`, `OutboxMessageConfiguration.cs`,
  `OutboxProcessor.cs`, `OutboxExtensions.cs`, new `OutboxTelemetry.cs`),
  `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`, `src/Services/{ShoppingCart.API,Mango.Orchestrators,Orders.API,Products.API,Payments.API}/Data/Migrations/`
- Docs: `specs/outbox-trace-context/`; `docs/EVENT_BUS.md` (Transactional outbox: trace paragraph,
  table, How to test), `docs/OBSERVABILITY.md` (Traces, Querying by `trace_id`, sources)
- Memory: `.agent/memory/domains/observability.md` (new, in `index.md`); `.agent/memory/domains/checkout-saga.md` (pointer)

## Decisions
- **Capture in `OutboxMessage.Create`, from `Activity.Current`.** It is the one factory every row
  goes through, so no caller (current or future) can forget it; `SagaRepository` creates no rows.
  Ambient rather than a parameter: the handlers that enqueue do not know about tracing, and the
  public `IOutbox` stays unchanged.
- **Store the W3C strings, not split ids.** `trace_parent` = `Activity.Id` (W3C only, 55 chars),
  `trace_state` = `TraceStateString`. `ActivityContext.TryParse` reads them back with no custom
  format. Hierarchical ids are not captured.
- **Never fail the business save.** A `traceparent` over 55 characters or a `tracestate` over 512
  (W3C's propagation minimum) is dropped, never truncated (a cut could split a list member).
- **Capture sampled-out spans too** (flags `00`): downstream keeps the trace id and the sampling
  decision, as with in-request publishing.
- **Baggage out of scope.** Nothing sets or reads it, no client sends it, and persisting it would
  store arbitrary caller-supplied data of unbounded size. Add a column if it is ever used.
- **Parent, not span link.** The user asked for one trace, and the Aspire dashboard follows parent
  ids. A retry hours later lands in the original trace, which is accurate.
- **Relay span:** static `ActivitySource` `Mango.Infrastructure.Outbox` (namespace-style name, like
  OpenTelemetry recommends; static because `OutboxProcessor<T>` is built per scope and in tests by
  hand), kind `Internal`, name `{EventName} outbox relay`, tags `messaging.message.id` and
  `mango.outbox.attempt`, no payload. It covers the publish and the outcome's log line, not the
  database save, and sets Error status on a failed or unroutable attempt. One span per attempt.
- **Rows without a context** (or an unparseable one): no relay span, published exactly as today.
- **`ConfigureOpenTelemetryTracerProvider` in `AddOutbox`**, not `AddOpenTelemetry().WithTracing`
  as `RabbitMqDependencyInjectionExtensions` does: it only adds the source to the tracer provider the
  host builds (`Mango.ServiceDefaults`) and never starts the SDK itself, so `AddOutbox` stays free of
  side effects in tests and hosts without telemetry. Same effect in the services.
- **~~No new package reference~~ — revised at the code review:** `Mango.Infrastructure` now
  references `OpenTelemetry.Api.ProviderBuilderExtensions` 1.17.0 explicitly (version central in
  `Directory.Packages.props`, matching `OpenTelemetry.Extensions.Hosting` in ServiceDefaults), so
  `ConfigureOpenTelemetryTracerProvider` no longer depends on Aspire's Npgsql package.
- **Span kinds** `Producer` (publish) and `Consumer` (receive), per the OpenTelemetry messaging
  conventions; the stream consumer already uses `Consumer`. Names and `messaging.*` tags unchanged,
  so nothing that filters on them moves.
- **Migrations with `dotnet-ef` 10.0.5.** The brief expected EF Core 11, but the repo holds EF Core at
  10.0.15 (`.agent/memory/stack.md`), so the installed tool fits. `--project`/`--startup-project` per
  service (from the repo root it would pick `docker-compose.dcproj`).
- **Add `SagaDbContextTests.HasPendingModelChanges_…`.** The other four outbox services already pin
  their migrations this way; the orchestrator was the one gap, and this ticket adds a migration there.
- **Timeout-sweeper messages start their own trace.** They have no ambient request or message;
  joining them to the checkout would need a context on the saga state. Out of scope.
- **No open questions.** Every choice above is technical and the lead's brief delegated them.
- **Unsampled parents need no code (lead review point 2).** The lead worried that a not-sampled stored
  parent makes `StartActivity` return null. With `isRemote: true`, OpenTelemetry's sampler returns
  PropagationData for a remote unsampled parent (an unrecorded span), not None, so the bus injects
  that span's context and the trace id survives. Pinned by AC-13's test with a real `TracerProvider`;
  `isRemote: false` makes it fail.
- **Relay span covers the outcome's log line, not the save.** The final `TrySaveAsync` moved from
  `PublishAsync` to its caller, so the span (a `using var` in `PublishAsync`) ends before the
  database round trip.
- **No `.claude/rules/memory/` rule for the new memory file.** `index.md` points to it; a path rule
  would add a harness change (Copilot mirror) for little gain.
- **Code review (2026-12-06, verdict approve), minors applied:**
  - `StartRelayActivity` never throws: a throwing listener (`Sample` or `ActivityStarted`) yields no
    span, and `Activity.Current` is restored, because `ActivityStarted` runs once the span is
    current. Not inside the publish `try`, so a broken listener never counts as a failed publish.
  - A shutdown cancellation no longer marks the relay span Error.
  - Early return when the source has no listeners; tags only when `IsAllDataRequested`.
  - Tests added: throwing listeners, shutdown, unroutable Error, a two-row batch pinning that the
    next publish and every save run outside the previous row's span, registration order, and the
    bus's fallback injection under the real SDK sampler (completes AC-13).
- **Follow-ups, not done here:**
  - Strip an inbound `tracestate` at the gateway: today it is client-supplied and travels through
    the outbox (bounded at 512, never logged), as it travelled in message headers before.
  - Rename the Orchestrators design-time factory, called `ProductDbContextFactory` in
    `src/Services/Mango.Orchestrators/Data/IDesignTimeDbContextFactory.cs` (pre-existing copy-paste
    name; the new `SagaDbContextTests` uses it as is).

## Gotchas
- .NET 11 sets W3C level 2's random-trace-id flag: `Activity.Id` and OpenTelemetry's injected
  `traceparent` end in `-03`/`-02`. The first test drafts compared `-01`/`-00` text and failed;
  tests compare parsed fields and the Recorded bit.
- Unit tests that check the `traceparent` header must install the SDK's default propagator first
  (`Sdk.SetDefaultTextMapPropagator`): `RabbitMQTelemetry` reads it once, and it is a no-op until
  the SDK's static constructor runs.
- `sed -i` turned `RabbitMQEventBus.cs` from CRLF to LF in the working tree; restored byte-safe
  (`git ls-files --eol` shows `w/crlf` again), as DOTNET11-001's gotcha warns.
- `dotnet ef` needs `--namespace`: Mango.Orchestrators' migrations live in
  `Mango.SagaOrchestrators.Data.Migrations` and Products' in `Mango.Services.Products.Data.Migrations`.
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-06
- Branch from `origin/master` `f66ba14` (master moved past `43d15ca`: #76, AppHost telemetry opt-out,
  unrelated). Baseline `dotnet build MangoAspire.sln` on master: 106 warnings, 0 errors.
- Root cause confirmed from the code and `git show 3f28b2b`; propagator checked in a scratch host.
- Spec `specs/outbox-trace-context/` written (12 ACs, AC-12 `lead e2e`, no OQs); stopped for the
  lead's approval.
- Approved by the lead; fix approach approved by the user on 2026-12-06 ("please commit and create a
  new branch to fix"). Spec `approved`, ticket `in_progress`. The lead added: record the unsampled-
  parent edge case (handled, AC-13 appended), keep `tests/e2e` passing (untouched), and BUG-ORDER-001
  runs in parallel (`CartCheckedOutEvent.CartDetailsDto`, `CheckoutHandler`, Orders `CreateOrder`).
- Implemented: outbox capture/restore, registration, five migrations (`dotnet ef migrations script`
  shows two `ADD` columns each), span kinds; 17 new tests. Verified: build 106 → 106 warnings,
  `dotnet test` 1051 passed (default and `Testing`), format clean on changed files, `-Check` OK.
- Docs (`EVENT_BUS.md`, `OBSERVABILITY.md`) and memory (`domains/observability.md`) updated. Status
  `awaiting_approval`: lead review, AC-12 and the e2e run remain.
- Code review (verdict approve, minors and nits): relay-span start can no longer throw (and restores
  `Activity.Current`), shutdown not marked Error, `HasListeners` early return and tags only when
  all data is requested, explicit `OpenTelemetry.Api.ProviderBuilderExtensions` 1.17.0 reference,
  honest `tracestate` privacy wording, `OBSERVABILITY.md` exceptions. 7 more tests (throwing
  listeners, shutdown, unroutable Error, two-row isolation, registration order, the bus's fallback
  under the real sampler); AC-13 now proven on both halves, AC-14 appended. Red checks: each new
  test failed with its fix removed. Build 106 → 106 warnings; `dotnet test` 1058 passed (default and
  `Testing`); format clean; `-Check` OK.
- Lead e2e at `6904c24` (AppHost from this worktree): full suite 79/79 under Duende and 79/79 under
  OpenIddict. AC-12 ticked: trace `0c7cc099c71194907ee74fd560a012dc` → shoppingcart-api 9,
  mango-saga-orchestrators 33, orders-api 29, products-api 17, payments-api 14 Loki lines; without
  the fix (BUG-ORDER-001 branch, master's outbox) trace `a5769ef1b171bae9c4cfae0896b4f2a4` →
  shoppingcart-api 9 only. PR summary added under Plan. Status stays `awaiting_approval` (PR, merge,
  ship).
