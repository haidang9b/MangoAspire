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

- [ ] AC-1: Given a request whose handler returns a `ResultModel` with a record DTO holding a
  customer's first name, last name, email and phone (shaped like Orders' `OrderDetailDto`), when
  `LoggingBehavior` handles it, then no log entry contains any of those four values and no entry
  has a `Response` value.
- [ ] AC-2: Given a handler that returns a successful `ResultModel`, when `LoggingBehavior` handles
  the request, then it writes one Information "handled" entry that names the request's type and
  carries `IsError` = false.
- [ ] AC-3: Given a handler that returns a `ResultModel` with `IsError` = true and an
  `ErrorMessage`, when `LoggingBehavior` handles the request, then the "handled" entry carries
  `IsError` = true and no log entry contains the `ErrorMessage` text.
- [ ] AC-4: Given any request, when `LoggingBehavior` handles it, then it returns the handler's
  response instance unchanged.
- [ ] AC-5: Given ShoppingCart's checkout command, which carries the card number and CVV, when
  `LoggingBehavior` handles it, then its entries still name `CheckoutDto` and contain no card data.
  This is the request side, unchanged by this ticket.

## Non-functional
- [ ] Security: no new endpoint or package; no log call in `src/` passes a mediator response
  object.
- [ ] Compatibility: `ResultModel<T>` keeps its members and its JSON (`data`, `isError`,
  `errorMessage`), so the API and client test suites pass unchanged.
- [ ] Build: no new compiler warnings against a baseline build of `origin/master`.

## Out of scope (reminder)
- Card data in the RabbitMQ event bus (SEC-LOG-001).
- Identity.API's unreachable Debug-level `{@claims}`; ChatAgent's free-text `{Query}` logging.
- Scrubbing log lines already stored in the Aspire dashboard or Loki.
