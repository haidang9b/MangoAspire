# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"A log entry" below means the formatted message plus every structured value. Values are rendered
both ways a sink can render them: with `ToString()` (what OpenTelemetry exports) and serialised in
full (what a destructuring sink writes).

- [x] AC-1: Given a request whose handler returns a `ResultModel` with a record DTO holding a
  customer's first name, last name, email and phone (shaped like Orders' `OrderDetailDto`), when
  `LoggingBehavior` handles it, then no log entry contains any of those four values and no entry
  has a `Response` value.
  - Evidence: xUnit `HandleAsync_When_ResponseCarriesPersonalData_Then_LogsNoneOfIt`. Red before
    the fix (`Message = Command GetCustomerQuery handled - response: ResultModel { Data =
    CustomerTestDto { …, FirstName = FirstName-DoNotLog, …, Email = customer-do-not-log@example.com,
    Phone = +84-900-000-001 } … }`), green after:
    `dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj --filter "FullyQualifiedName~LoggingBehaviorTests"`
    -> Passed: 4, Failed: 0 (5 of 5 after AC-6 was added).
- [x] AC-2: Given a handler that returns a successful `ResultModel`, when `LoggingBehavior` handles
  the request, then it writes one Information "handled" entry that names the request's type and
  carries `IsError` = false.
  - Evidence: xUnit `HandleAsync_When_HandlerSucceeds_Then_LogsTypeNameAndNoError`. Red before the
    fix (no `IsError` value), green after in the same run.
- [x] AC-3: Given a handler that returns a `ResultModel` with `IsError` = true and an
  `ErrorMessage`, when `LoggingBehavior` handles the request, then the "handled" entry carries
  `IsError` = true and no log entry contains the `ErrorMessage` text.
  - Evidence: xUnit `HandleAsync_When_HandlerReturnsAnError_Then_LogsTheOutcomeButNotTheMessage`.
    Red before the fix, green after in the same run.
- [x] AC-4: Given any request, when `LoggingBehavior` handles it, then it returns the handler's
  response instance unchanged.
  - Evidence: xUnit `HandleAsync_When_Handled_Then_ReturnsTheHandlersResponse` (a regression
    guard: passed before and after the fix).
- [x] AC-5: Given ShoppingCart's checkout command, which carries the card number and CVV, when
  `LoggingBehavior` handles it, then its entries still name `CheckoutDto` and contain no card data.
  This is the request side, unchanged by this ticket.
  - Evidence: xUnit `HandleAsync_When_LoggingBehaviorRunsCheckoutCommand_Then_LogsNoCardData`,
    unchanged: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj --filter "FullyQualifiedName~CheckoutPipelineLoggingTests"`
    -> Passed: 3, Failed: 0.
- [x] AC-6: Given a handler that returns a `null` response, when `LoggingBehavior` handles the
  request, then it does not throw, returns `null`, and the "handled" entry carries `IsError` = null.
  Appended after approval at the lead's code review (the spec's edge case).
  - Evidence: xUnit `HandleAsync_When_ResponseIsNull_Then_LogsIsErrorAsNull`:
    `dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj --filter "FullyQualifiedName~LoggingBehaviorTests"`
    -> Passed: 5, Failed: 0.

## Non-functional
- [x] Security: no new endpoint or package; no log call in `src/` passes a mediator response
  object.
  - Evidence: `git diff --name-only origin/master...HEAD` contains no route, csproj or
    `Directory.Packages.props`. `grep -rnE "\{@[A-Za-z]+\}" src --include=*.cs` -> one hit, Identity.API
    `ExternalController.cs` `{@claims}` (out of scope, ticket D5); `{@Response}` -> 0 hits.
    Runtime (the lead, 2026-12-10, stack from `874e941` under Duende, started 21:22:11): Loki at
    `localhost:3100`, queried after `pnpm --dir tests/e2e test`, has 494 lines matching
    `handled - is error`, all between 21:23:33 and 21:26:40. The newest line matching the old
    `handled - response` is from 21:20:39, before this stack started (an earlier run of a
    master-based branch), so this branch wrote none.
- [x] Compatibility: `ResultModel<T>` keeps its members and its JSON (`data`, `isError`,
  `errorMessage`), so the API and client test suites pass unchanged.
  - Evidence: `dotnet test MangoAspire.sln` -> 1070 passed, 0 failed across 10 projects, including
    `HandleAsync_When_CouponsApiRefusesTheCoupon_Then_RefusesWithItsReasonAndKeepsCart`, which
    reads a `ResultModel` from JSON. A scratch xUnit check (deleted after the run) of
    `JsonSerializer.Serialize(ResultModel<int>.Create(5), JsonSerializerOptions.Web)` ->
    `{"data":5,"isError":false,"errorMessage":null}`, Passed: 1. Over HTTP (the lead, 2026-12-10,
    `874e941`, Duende): `pnpm --dir tests/e2e test` -> 81 passed (2.8m), 0 failed, including
    `order-details`, which reads `GET /api/orders/{id}`. RabbitMQ dead-letter counts were the same
    before and after the run (carts 10, chatagent 10, orders 1, all from earlier runs).
- [x] Build: no new compiler warnings against a baseline build of `origin/master`.
  - Evidence: `dotnet build MangoAspire.sln` -> 154 Warning(s), 0 Error(s) both on the baseline
    (`d7da9de`, docs only on top of `origin/master` `4cb7b1c`) and after the fix; the sorted unique
    warning lines (130) are identical, none in a changed file. Re-checked after the review fixes
    with `dotnet build MangoAspire.sln --no-incremental`: same 154 / 0 and the same 130 lines.

## Out of scope (reminder)
- Card data in the RabbitMQ event bus (SEC-LOG-001).
- Identity.API's unreachable Debug-level `{@claims}`; ChatAgent's free-text `{Query}` logging.
- Scrubbing log lines already stored in the Aspire dashboard or Loki.
