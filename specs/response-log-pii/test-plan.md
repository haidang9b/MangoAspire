# Test plan

## Coverage strategy
Backend only; no frontend change. xUnit + Moq + Shouldly.

- `tests/Mango.Infrastructure.Tests/Behaviors/LoggingBehaviorTests.cs` (new) covers AC-1 to AC-4
  and AC-6.
  It builds `LoggingBehavior` directly with a private recording logger, as the other test projects
  do. The logger keeps each entry's formatted message and every structured value, rendered with
  `Convert.ToString` (OpenTelemetry's rendering, which is how a record leaks) and serialised to JSON
  (a destructuring sink). Test DTOs are `record`s, so the tests fail against the current code.
- AC-5 is the existing ShoppingCart.API.Tests
  `HandleAsync_When_LoggingBehaviorRunsCheckoutCommand_Then_LogsNoCardData`, re-run unchanged.
- Non-functional: `dotnet build MangoAspire.sln` compared with a baseline build of `origin/master`
  (warnings); `dotnet test MangoAspire.sln` (compatibility: every API's tests deserialise or return
  `ResultModel<T>`); a search of `src/` for `{@` templates and for log calls that pass a response
  (security). The lead's e2e run then exercises the real JSON over HTTP (compatibility), and a
  Loki query after it shows which form of the "handled" line the stack wrote (security). The
  evidence for both is under Non-functional in `acceptance-criteria.md`.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |             |            |        |

## Scenarios
- Priority 1 (main flow): a successful query whose record DTO holds name, email and phone. Those
  values appear in no log entry, and the type name and `IsError` = false do (AC-1, AC-2, AC-4).
- Priority 2 (functional): a handler returning `IsError` = true with an `ErrorMessage` logs
  `IsError` = true and not the message (AC-3).
- Priority 3 (regression): the checkout command's card data stays out of the logs (AC-5).
- Priority 3 (edge): a `null` response does not throw and logs `IsError` as null (AC-6).

## Risks
- **Sinks configured differently** (for example Serilog with destructuring) are not run. The
  recording logger simulates both renderings, and the behaviour no longer passes the response
  object at all, so there is nothing left to render.
- **Log lines already stored** in the Aspire dashboard or Loki keep the data until retention removes
  them; no test covers that.
- **Operators lose the response body** in the "handled" line. A handler that needs data in its logs
  logs it itself, with typed placeholders.
