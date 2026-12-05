# Test plan

## Coverage strategy
The saga's decisions (start, guards, replays, retries) are backend logic, covered by xUnit + Moq +
Shouldly in `tests/Services/Mango.Orchestrators.Tests`:

- `Sagas/CheckoutSagaOrchestratorTests.cs`: the orchestrator against a mocked `IOutbox` and
  `ISagaRepository` (call order, enqueued commands and ids, saves), and against EF InMemory with the
  real `SagaRepository` and `DbContextOutbox` for multi-delivery flows (one `SagaDbContext` per
  delivery where the scope matters).
- `Repositories/SagaRepositoryTests.cs`: `TryStartAsync` rules, and the change-tracker clearing on a
  refused start or a failed save, with a save interceptor (`FailNextSaveInterceptor`) that throws
  the exceptions Postgres raises, constraint name included; which unique violations count as a lost
  race; and the constraint names of a Npgsql-configured model.
- `Sagas/SagaCommandIdTests.cs`: determinism and the RFC 4122 test vector.
- `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusTests.cs`: the removed fault hook.

EF InMemory has no unique indexes, partial indexes, `xmin` or transactions, so the Postgres
behaviour (AC-9, AC-11, AC-12) is **Manual**: a scratch PostgreSQL 16 cluster (`initdb` in a temp
folder, no Docker), the ticket's index SQL, `dotnet ef database update` against three prepared
databases, and a throwaway console program for the same-step race. Automating these needs
Testcontainers (TEST-INT-001). **e2e** is the Playwright suite in `tests/e2e`, run by the lead
against the AppHost.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |      x       |             |            |        |     |
| AC-2  |      x       |             |            |        |     |
| AC-3  |      x       |             |            |        |     |
| AC-4  |      x       |             |            |        |     |
| AC-5  |      x       |             |            |        |     |
| AC-6  |      x       |             |            |        |     |
| AC-7  |      x       |             |            |        |     |
| AC-8  |      x       |             |            |        |     |
| AC-9  |      x       |             |            |   x    |     |
| AC-10 |      x       |             |            |        |     |
| AC-11 |              |             |            |   x    |     |
| AC-12 |              |             |     x      |   x    |     |
| AC-13 |      x       |             |            |        |     |
| AC-14 |              |             |            |        |  x  |
| AC-15 |      x       |             |            |   x    |     |
| AC-16 |      x       |             |            |   x    |     |
| AC-17 |      x       |             |            |        |     |
| AC-18 |      x       |             |            |        |     |
| AC-19 |              |             |            |   x    |     |

## Scenarios
- Priority 1 (main flow): a new checkout starts one saga and commits its `CreateOrderCommand`; each
  step in its expected status commits its new status and commands together.
- Priority 2 (functional): every event delivered twice; the same checkout event redelivered at any
  status; a double submit for one cart, also after the first saga completed; a retry after a failed
  saga.
- Priority 3 (unhappy / edge): events out of order; a step failing before its save, then
  redelivered; a stale `xmin` once, and on every attempt; a same-step race colliding on the outbox
  primary key; legacy rows without `source_event_id`; migrations on empty, master-state and
  branch-state databases.
- Priority 4 (rare): a checkout field containing `throw-fake-exception`.

## Risks
- Postgres-only behaviour (unique and partial indexes, `xmin`, the 23505 on the outbox primary key)
  was verified by hand once; nothing in CI guards it until TEST-INT-001.
- Payments.API does not de-duplicate: a re-delivered `CreatePaymentCommand` (relay retry after a
  lost confirm, or a dead-letter replay) charges again in the simulation.
- The e2e checkout specs (AC-14) have not run on the merged branch yet.
