---
id: SEC-LOG-002
kind: security
status: awaiting_approval
priority: high
createdUtc: 2026-12-10T13:30:22Z
updatedUtc: 2026-12-10T21:45:00Z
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
Out: SEC-LOG-001 (event-bus card data, fixed on master in #46), the request side (already type name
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
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write `specs/response-log-pii/` (analyze-requirement)
  - [x] Write the plan above
  - [x] Plan approved by the user — Dang Phan (repo owner) approved `specs/response-log-pii/` and
    D1–D8 as written on 2026-12-10 in the lead session, relayed by the lead
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — TDD: `LoggingBehaviorTests` red first (3 failed, 1 passed:
    the AC-4 guard), then `IResultModel` in `Cqrs.cs` and the new "handled" line in
    `LoggingBehavior.cs`; 4/4 green
  - [x] Lead code review fixes (approved, no Critical): memory note corrected on how SEC-LOG-001
    leaked; Security evidence reworded; SEC-LOG-001 described as fixed on master in #46; AC-6 and
    `HandleAsync_When_ResponseIsNull_Then_LogsIsErrorAsNull` added; command name computed once
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — `dotnet test MangoAspire.sln`: 1070 passed, 0 failed
    across 10 projects (Mango.Infrastructure.Tests 145, incl. the 5 new);
    `CheckoutPipelineLoggingTests` 3/3; `sync-agent-harness.ps1 -Check`: OK;
    `dotnet format --verify-no-changes` exits 2 on 22 pre-existing diagnostics (CHARSET,
    FINALNEWLINE, ASP0019) in untouched files, none in a changed file
  - [x] Security check clean (scan/audit shows no new findings) — `{@…}` search of `src/`: only
    Identity.API's out-of-scope `{@claims}` remains (D5); no package or endpoint added; AC-1 to
    AC-6 met with evidence in `specs/response-log-pii/acceptance-criteria.md`
  - [x] Zero compiler warnings (fix-warnings), if code changed — no new ones: 154 warnings / 0
    errors before and after, identical sorted unique list (130), none in a changed file; same
    after the review fixes (`--no-incremental`)
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — not applicable: no doc quotes the "handled" line;
    `docs/OBSERVABILITY.md` ("every `ILogger<T>` call, including the `LoggingBehavior<,>`
    entries") stays true
  - [x] Conventional commit created — `de7aa59`
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious — the
    logged-record gotcha (also open on SEC-LOG-001) into `.agent/memory/domains/observability.md`
  - [x] Lead e2e — the lead, 2026-12-10, at `874e941` under Duende: `pnpm --dir tests/e2e test`
    81 passed, 0 failed (incl. `order-details`); dead-letter counts unchanged; Loki shows 494
    `handled - is error` lines from this stack and no `handled - response` line since it started
  - [ ] Merge; then spec `shipped`, ticket `completed`

## Links
- Branch: `fix/SEC-LOG-002-response-log-pii` (from `origin/master` at `4cb7b1c`)
- Commits: `d7da9de` (spec), `de7aa59` (fix and tests), `c43273d` (ticket, ACs, memory); review
  fixes `52da744` (refactor), `11bea6c` (AC-6 test), and the docs commit after it
- PRs:
- Files:
  - `src/Shared/Mango.Infrastructure/Behaviors/LoggingBehavior.cs`
  - `src/Shared/Mango.Core/Domain/Cqrs.cs`
  - `tests/Mango.Infrastructure.Tests/Behaviors/LoggingBehaviorTests.cs` (new)
  - Read only: `src/Services/Orders.API/Dtos/OrderDtos.cs`, `src/Shared/Mango.ServiceDefaults/Extensions.cs`,
    `tests/Services/ShoppingCart.API.Tests/Features/Carts/Checkout/CheckoutPipelineLoggingTests.cs`
- Docs:
  - Spec: `specs/response-log-pii/`
- Memory: `.agent/memory/domains/observability.md` (Gotchas: logged records), `.agent/memory/index.md`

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
- `dotnet format --verify-no-changes MangoAspire.sln` already fails on `origin/master` (CHARSET,
  FINALNEWLINE and ASP0019 in untouched files), so check that its output names no changed file
  rather than expecting exit 0. New `.cs` files need UTF-8 with BOM (`.editorconfig`
  `charset = utf-8-bom`) and CRLF to match.
- Shouldly here has no `ShouldHaveSingleItem(predicate)`: use `.Where(...).ShouldHaveSingleItem()`.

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
- Baseline `dotnet build MangoAspire.sln` on `d7da9de` (docs only over `origin/master`): 154
  warnings, 0 errors, 130 unique warning lines.
- The lead relayed approval: Dang Phan approved the spec and D1–D8 on 2026-12-10. Spec `approved`,
  ticket `in_progress`.
- TDD red: 3 of 4 `LoggingBehaviorTests` failed; the AC-1 failure printed the customer's name, email
  and phone from the record's `ToString()`. Green after the fix (4/4). Full suite 1069/1069; build
  warnings unchanged; harness check OK; format shows only pre-existing findings in untouched files.
  A scratch check confirmed `ResultModel<T>`'s JSON is still `data` / `isError` / `errorMessage`.
- Committed `de7aa59`. Promoted the logged-record gotcha to observability memory. AC-1 to AC-5 and
  the non-functional items ticked with evidence.
- Status `awaiting_approval`: what remains is the lead's e2e run and the merge (then spec `shipped`,
  ticket `completed`). AppHost and `tests/e2e` were not run, per the brief.
- Lead code review: approved, no Critical. Applied the five requested fixes (see Step 2). Appended
  AC-6 for the null-response edge case the spec promised; never renumbered. Re-verified: 5/5
  `LoggingBehaviorTests`, full suite 1070/1070, `--no-incremental` build 154 warnings / 0 errors
  with the baseline's 130 unique lines, format clean on changed files, harness check OK.
- Lesson from the review (process): commit the spec's `approved` flip before the first `src/`
  commit. Here it went into the commit after the fix; history was not rewritten.
- The lead's runtime checks at `874e941` (Duende) passed: e2e 81/81 (incl. `order-details`, which
  calls `GET /api/orders/{id}`), dead-letter counts unchanged (carts 10, chatagent 10, orders 1, all
  from earlier runs), and Loki has 494 `handled - is error` lines from this stack (21:23:33–21:26:40,
  stack up at 21:22:11) and no `handled - response` line since it started (newest 21:20:39).
  Recorded under the spec's Security and Compatibility evidence. Still `awaiting_approval`: only the
  PR and merge are left.
