---
id: SEC-LOG-002
kind: security
status: awaiting_approval
priority: high
createdUtc: 2026-12-10T13:30:22Z
updatedUtc: 2026-12-10T13:45:00Z
completedUtc: null
tags: [logging, pii, mediator, observability]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-LOG-002 — Keep customers' personal data out of the mediator's response log

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/response-log-pii/`. The threat, the acceptance criteria and the test plan live there.

Reported by the lead on 2026-12-10 (verified by the lead): `LoggingBehavior` logs every mediator
response at Information, and `GET /api/orders/{id}` writes the customer's name, email and phone to
the Aspire dashboard and Loki.

### Threat / goal
Severity **medium**: personal data (name, email, phone) exposed to anyone with log access, kept
for the log stores' retention, written on every order-details view. Mechanism:
`ResultModel<T>` is a `record`, Microsoft.Extensions.Logging plus OpenTelemetry render a `{@X}` value
with `ToString()`, and a record's `ToString()` prints every property, nested records included.
Goal: the "handled" line keeps the type name and the outcome (`IsError`) and drops the response.

### Scope
In: `LoggingBehavior`'s "handled" line; a non-generic `IResultModel` in `Mango.Core` so the
behaviour can read `IsError`; unit tests; the search of `src/` for other object-rendering log
calls, each with a decision.
Out: SEC-LOG-001 (event-bus card data, separate branch), the request side (already type name
only), Identity.API's unreachable `{@claims}`, ChatAgent's free-text `{Query}`, and scrubbing
stored logs. Details are in the spec's Scope → Out.

### Steps
1. Red: `tests/Mango.Infrastructure.Tests/Behaviors/LoggingBehaviorTests.cs` with record DTOs;
   AC-1 to AC-3 fail against the current line.
2. `src/Shared/Mango.Core/Domain/Cqrs.cs`: `IResultModel { bool IsError { get; } }`;
   `ResultModel<T> : IResultModel`.
3. `src/Shared/Mango.Infrastructure/Behaviors/LoggingBehavior.cs`: log
   `"Command {CommandName} handled - is error: {IsError}"` with `(response as IResultModel)?.IsError`,
   plus a comment saying why the response is never logged.
4. Green; then the full verification below.

### Verification
`dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj` (red before, green
after); `dotnet test MangoAspire.sln`; `dotnet build MangoAspire.sln` against a baseline build of
`origin/master` (no new warnings); `dotnet format --verify-no-changes MangoAspire.sln`;
`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`;
a search of `src/` for `{@` templates.

### Risks and open questions
- Operators lose the response body in logs. It was only ever useful for records, and for those it
  is exactly the leak.
- `IResultModel` touches the shared response type. It adds no member, so JSON is unchanged; the full
  test suite and the lead's e2e run confirm it.
- No open questions; the choices are under Decisions for the lead to confirm.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write `specs/response-log-pii/` (analyze-requirement)
  - [x] Write the plan above
  - [ ] Plan approved by the user
- [ ] **Step 2 — Execute**
  - [ ] Carry out the planned changes
- [ ] **Step 3 — Verification**
  - [ ] Affected build/lint/tests passing
  - [ ] Security check clean (scan/audit shows no new findings)
  - [ ] Zero compiler warnings (fix-warnings), if code changed
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`, if applicable
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `fix/SEC-LOG-002-response-log-pii` (from `origin/master` at `4cb7b1c`)
- Commits:
- PRs:
- Files:
  - `src/Shared/Mango.Infrastructure/Behaviors/LoggingBehavior.cs`
  - `src/Shared/Mango.Core/Domain/Cqrs.cs`
  - `tests/Mango.Infrastructure.Tests/Behaviors/LoggingBehaviorTests.cs` (new)
  - Read only: `src/Services/Orders.API/Dtos/OrderDtos.cs`, `src/Shared/Mango.ServiceDefaults/Extensions.cs`,
    `tests/Services/ShoppingCart.API.Tests/Features/Carts/Checkout/CheckoutPipelineLoggingTests.cs`
- Docs:
  - Spec: `specs/response-log-pii/`
- Memory:

## Decisions
- **D1 — Log `IsError`, read through a new non-generic `IResultModel`.** `TResponse` is an open
  generic, so the behaviour cannot pattern-match `ResultModel<>`. Reflection would be slower and
  untyped. A marker interface is the pattern the behaviours already use (`ITransactionRequest`,
  `IIdentifiedCommand`). It adds no member to `ResultModel<T>`, so its JSON is unchanged. The outcome
  matters because saga-step commands return `IsError = true` instead of throwing.
- **D2 — `ErrorMessage` is not logged.** It is free text a handler composes and could later carry
  anything. Handlers that need their reason in the logs log it with typed placeholders already
  (ProcessPayment, CompleteOrder, ReserveProductStock). CancelOrder's not-found path is covered by
  its consumer's `{OrderId}` line in the same trace.
- **D3 — One template, null for a non-`ResultModel` response.** Every mediator request in `src/`
  returns `ResultModel<T>` (`ICommand<T>` / `IQuery<T>`). A second branch for other responses would
  be code with no caller.
- **D4 — Level and message prefix unchanged** (Information, `Command {CommandName} handled`), so
  existing Loki queries keep matching.
- **D5 — `Identity.API` `ExternalController` `{@claims}` stays out.** It cannot run today: no
  external authentication handler is registered, it is guarded by `IsEnabled(LogLevel.Debug)`, and
  every `appsettings*.json` sets `Default` to `Information`. Changing Duende quickstart UI for a path
  that cannot run is outside a minimal fix. Reported as a follow-up candidate.
- **D6 — ChatAgent's `{Query}` logging stays out.** It logs a free-text search string derived from
  chat, not a DTO or response. Redacting chat content is a different decision (what to keep for
  guard tuning), and ChatAgent is partly out of bounds for this run. Follow-up candidate.
- **D7 — The other search findings need no change.** `GlobalExceptionHandler` (exception message;
  FluentValidation names properties, not values), `PerformanceInterceptor` (parameterised SQL, no
  sensitive-data logging), `{UserId}` (pseudonymous ids, logged on purpose) and span tags (only
  `messaging.*`, outbox ids and exception tags).
- **D8 — `.agent/state/current.json` is not updated.** It is a derived cache, several branches run
  in parallel, and a shared `activeTicketId` line would conflict at every merge. Recent tickets did
  the same.

## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-10
- Branched from `origin/master` at `4cb7b1c`. Confirmed the leak path: `ResultModel<T>` and
  `OrderDetailDto` are records; `IncludeFormattedMessage = true`. Of the mediator responses, only
  `OrderDetailDto` carries personal data today.
- Searched `src/` for `{@…}` templates (two hits: `LoggingBehavior`, Identity.API's `{@claims}`) and
  for log calls that pass whole requests, responses or DTOs (none). Decisions D5 to D7.
- Wrote `specs/response-log-pii/`; status `awaiting_approval` for the lead's review.
