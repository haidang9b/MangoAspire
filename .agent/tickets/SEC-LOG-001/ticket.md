---
id: SEC-LOG-001
kind: security
status: in_progress
priority: high
createdUtc: 2026-12-04T00:00:00Z
updatedUtc: 2026-12-04T00:00:00Z
completedUtc: null
tags: [pci, logging, tracing, rabbitmq]
---

# SEC-LOG-001 — Keep card data out of logs and traces in the RabbitMQ event bus

## Plan
*Approved by the user before Step 2 starts.*

### Threat / goal
Card number, CVV and expiry travel over RabbitMQ in `CartCheckedOutEvent` and `CreatePaymentCommand`.
`RabbitMQEventBus.OnMessageReceived` copied the raw message body into telemetry:

- `activity?.SetTag("message", message)` put the full JSON body on the receive span of **every**
  consumed message, so every checkout exported card number + CVV to the OTLP trace backend
  (Aspire dashboard). Severity: high (PCI DSS 3.2/3.3/3.4: CVV must never be stored after
  authorisation, PAN must not be written to logs/traces in clear).
- `logger.LogWarning(ex, "Error Processing message \"{Message}\"", message)` logged the full body
  whenever a handler failed.
- The `throw-fake-exception` test hook put the body into the exception message, which was logged
  and copied into the dead-letter headers.

### Scope
In: the three body-to-telemetry paths in `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`, plus a test
project that proves them.

Out (separate tickets, reported to the user):
- `Orders.API` persists `CardNumber`, `CVV` and `ExpiryMonthYear` on `OrderHeader` (DB storage of
  CVV) and card data travels in the events themselves. The fix is tokenisation, which changes the
  events, the saga, Orders and Payments.
- The mediator's `{@Command}` logging (`LoggingBehavior`, `ValidationBehavior`, Orders
  `TransactionBehavior`). Checked: with Microsoft.Extensions.Logging + OpenTelemetry, a class
  command renders as its type name, and all card-carrying commands are classes, so it does not leak
  today. It would leak if one became a `record`.

### Steps
1. Add `tests/EventBus.RabbitMQ.Tests` (xUnit/Moq/Shouldly) and failing tests for the three paths.
2. Make `OnMessageReceived` `internal` with `InternalsVisibleTo` for the test project.
3. Stop copying the body into the span tag, the warning log and the fake-exception message.

### Verification
`dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` red before the fix and
green after; `dotnet build MangoAspire.sln`; `dotnet test MangoAspire.sln`;
`dotnet format --verify-no-changes MangoAspire.sln`.

### Risks and open questions
- Losing the body in traces makes debugging a failing consumer harder; the routing key, the
  exception and the dead-letter queue (which keeps the full message) remain.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user — the user asked to "fix #5", was shown the corrected scope and
        asked to commit it (2026-12-04)
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — `RabbitMQEventBus.cs` (span tag removed, warning and
        fake-exception message name the event instead of the body), `OnMessageReceived` made
        `internal` + `InternalsVisibleTo`, new `tests/EventBus.RabbitMQ.Tests` added to the solution
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — the 3 new tests failed before the fix (span tag and
        warning contained `"CardNumber":"4111111111111111","Cvv":"737"`) and pass after;
        `dotnet test MangoAspire.sln`: 258 passed, 0 failed across 7 projects;
        `dotnet build MangoAspire.sln`: 0 errors
  - [x] Security check clean (scan/audit shows no new findings) — the tests above; the other
        consumers (`RabbitMqStreamConsumer`, `ServiceBusEventBus`) log only type names / message ids
  - [x] Zero compiler warnings (fix-warnings), if code changed — no warnings from
        `EventBus.RabbitMQ` or the new test project (108 solution-wide, all pre-existing)
  - [x] `dotnet format --verify-no-changes` — the touched files are clean; it still exits 2 on
        CHARSET in 25 untouched files, pre-existing and out of scope
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — no doc mentions the removed tag or log line
  - [x] Conventional commit created — `fix(eventbus): stop leaking card data to traces and logs (SEC-LOG-001)`
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `fix/SEC-LOG-001-redact-card-data` (from `origin/master` at `8181772`)
- Commits: `fix(eventbus): stop leaking card data to traces and logs (SEC-LOG-001)`,
  `fix(eventbus): address review notes (SEC-LOG-001)`
- PRs:
- Files: `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`, `tests/EventBus.RabbitMQ.Tests/`
- Docs:
- Memory: `.agent/memory/architecture.md` (Tests section)

## Decisions
- The user asked to "fix #5" after a brainstorm that blamed `LoggingBehavior`'s `{@Command}`.
  Investigation showed that path does not leak with the current logging stack; the live leaks are in
  the RabbitMQ consumer. The fix targets those.
- New test project `tests/EventBus.RabbitMQ.Tests` rather than borrowing a service test project,
  because the code under test is the shared event bus, not a service.

## Gotchas
- `{@X}` is Serilog syntax. Under Microsoft.Extensions.Logging the `@` is only part of the
  placeholder name, and OpenTelemetry exports a non-primitive value with `ToString()`: a class gives
  its type name, a `record` prints every property.

## Open Questions
## Blockers

## Session Log
### 2026-12-04
- Branched from `origin/master`. Traced card data through every log/trace sink; found the three
  RabbitMQ consumer paths.
- TDD: red (3 failing for the leak), green after the fix, full suite green. Status set to
  `awaiting_approval`: scope confirmation and the commit are the user's call.
- Gotcha: `dotnet sln add` on SDK 11.0.100 fails without `--include-references false` (it tries to
  re-add `EventBus.RabbitMQ.csproj` and refuses).
- The user approved the corrected scope and asked for the commit. Left open: promoting the
  `{@X}` gotcha into memory, and the PR.
- Review (`/ship`, review only, no `gh`): no Critical/Warning findings. Applied the three the user
  approved: the consumer comment now names the dead-letter queue as a known CVV-storage gap, the
  tests dispose their service provider, and `.agent/memory/architecture.md` lists the new test
  project. New tests 3/3, format clean on touched files, harness check OK. Committed as
  `fix(eventbus): address review notes (SEC-LOG-001)`.
  Left as is: the `throw-fake-exception` hook fires on user-entered text (pre-existing).
