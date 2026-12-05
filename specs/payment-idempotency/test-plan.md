# Test plan

## Coverage strategy
Backend only; no frontend change. Handler logic is covered by xUnit + Moq + Shouldly in
`tests/Services/Payments.API.Tests`:

- `Features/ProcessPaymentTests.cs` runs `ProcessPayment.Handler` on EF InMemory with the real
  `DbContextOutbox`. Each delivery gets a fresh `PaymentDbContext` on the same store, as each message
  gets its own DI scope. The simulated charge is counted by its log line
  (`Charging order … with idempotency key …`), as the existing tests already do.
- A lost claim race is simulated the way `UpsertCartTests` does it: a `SaveChangesInterceptor`
  commits the competing payment through a second context, then throws the `DbUpdateException` with
  the `PostgresException` (23505 and the index name) that PostgreSQL raises. EF InMemory enforces no
  unique index, so it cannot raise this itself.
- `Data/PaymentDbContextTests.cs` builds the model with Npgsql through the design-time factory (no
  connection): unique indexes and their names, columns, and no pending model changes.
- `Extensions/PipelineRegistrationTests.cs` checks the behaviour order and the relay registration.

Two real PostgreSQL connections racing on the unique index, and the savepoint keeping the
transaction usable, need a database: they are TEST-INT-001 follow-ups (ticket → Open Questions).
AC-7's start-up and AC-14 need the running AppHost: the lead's e2e run.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |  TEST-INT-001 |          |        |
| AC-5  |      x       |  TEST-INT-001 |          |        |
| AC-6  |      x       |             |            |        |
| AC-7  |      x       |             |      x     |   x    |
| AC-8  |      x       |             |            |        |
| AC-9  |      x       |             |            |        |
| AC-10 |      x       |             |            |        |
| AC-11 |      x       |             |            |        |
| AC-12 |      x       |             |            |        |
| AC-13 |      x       |             |            |        |
| AC-14 |              |             |            |   x    |

## Scenarios
- Priority 1 (main flow): a new command succeeds or is declined per `PaymentOptions`, one payment
  row, one outbox row with the payment's `Id`, recorded in the same save (AC-1, AC-10). The same
  command delivered twice: one charge, the same result, one outbox row (AC-2, AC-13).
- Priority 2 (functional): a token-less command delivered twice is declined once (AC-3); the
  validator's rules unchanged (AC-6); the pipeline order and relay (AC-11); the model's unique
  indexes, columns and migration (AC-5, AC-7, AC-9).
- Priority 3 (unhappy / edge): the claim loses a race on either payment index → the winner's
  result, no charge (AC-4); loses to a payment with different details → `DataVerificationException`
  (AC-12); fails on another unique constraint → the error propagates (AC-8); a repeat with a
  different amount, a different order, or the same order under another correlation →
  `DataVerificationException`, nothing written (AC-12); a recorded payment still `Pending` (never
  committed in practice) → an error, not a silent acknowledgement.
- Priority 4 (running stack): a checkout on the AppHost completes with one payment row and a
  published outbox row (AC-14). Optional: re-publish the `CreatePaymentCommand` from the RabbitMQ
  management UI and check that no second `Charging order` line and no second outbox row appear.

## Risks
- The concurrency tests simulate PostgreSQL's behaviour; the real blocking insert and the
  constraint names PostgreSQL reports are only checked on a running database (TEST-INT-001; AC-14's
  run exercises the normal path).
- Counting charges by a log line ties the tests to its wording; a counterpart test asserts the line
  is logged for a normal charge, so a renamed line fails loudly.
