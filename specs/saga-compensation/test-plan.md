# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly in the test project of the service that owns each type:
- `tests/Services/Mango.Orchestrators.Tests`: the orchestrator (completion, failure events,
  `TimeOutAsync`, late replies) with a mocked repository and outbox for call order, and with EF
  InMemory plus the real `SagaRepository` and `DbContextOutbox` for what is committed; the sweeper
  through a real service provider over EF InMemory; `FindStuckAsync`; the checkout-health handler;
  the model (partial index filter, no pending model changes).
- `tests/Services/Orders.API.Tests`: `CompleteOrder` enqueues `OrderCompletedEvent` before saving.
- `tests/Services/ShoppingCart.API.Tests`: `RestoreCart` over EF InMemory; pipeline registration;
  the model has no pending changes.
- `tests/EventBus.RabbitMQ.Tests`: the consumer start-up state and the health check, with a mocked
  `IConnection`/`IChannel`; the DI registration.

The SPA has no test runner: its AC maps to Lint/Build. The e2e column is the Playwright suite in
`tests/e2e`, typechecked here and run by the lead against the live stack. Postgres-only behaviour
(the unique-index race in a real restore, the `xmin` conflict) stays unit-level with simulated
exceptions, as in REL-SAGA-001; the repo has no database-backed integration tests (TEST-INT-001).

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |      x       |             |            |        |     |
| AC-2  |      x       |             |            |        |     |
| AC-3  |      x       |             |            |        |     |
| AC-4  |      x       |             |            |        |     |
| AC-5  |              |             |            |        |  x  |
| AC-6  |      x       |             |            |        |     |
| AC-7  |      x       |             |            |        |     |
| AC-8  |      x       |             |            |        |     |
| AC-9  |      x       |             |            |        |     |
| AC-10 |              |             |            |        |  x  |
| AC-11 |      x       |             |            |        |     |
| AC-12 |      x       |             |            |        |     |
| AC-13 |      x       |             |            |        |     |
| AC-14 |      x       |             |            |        |     |
| AC-15 |      x       |             |            |        |     |
| AC-16 |      x       |             |            |        |     |
| AC-17 |      x       |             |            |        |     |
| AC-18 |      x       |             |            |        |     |
| AC-19 |      x       |             |            |        |     |
| AC-20 |      x       |             |            |        |     |
| AC-21 |      x       |             |            |        |     |
| AC-22 |      x       |             |            |        |     |
| AC-23 |      x       |             |            |        |     |
| AC-24 |              |             |            |    x   |     |
| AC-25 |      x       |             |            |        |     |
| AC-26 |      x       |             |            |        |     |
| AC-27 |      x       |             |            |        |     |
| AC-28 |              |             |            |    x   |     |
| AC-29 |      x       |             |            |        |     |
| AC-30 |              |             |      x     |        |     |
| AC-31 |              |             |      x     |        |  x  |
| AC-32 |      x       |             |            |        |     |
| AC-33 |      x       |             |            |        |     |
| AC-34 |      x       |             |            |        |     |
| AC-35 |      x       |             |            |    x   |     |
| AC-36 |      x       |             |            |        |     |
| AC-37 |      x       |             |            |        |     |
| AC-38 |      x       |             |            |        |     |
| AC-39 |      x       |             |            |        |     |
| AC-40 |      x       |             |            |    x   |     |
| AC-41 |      x       |             |            |        |     |
| AC-42 |      x       |             |            |        |     |

## Scenarios
- Priority 1 (main flow): payment succeeded → `CompletingOrder` → order completed → `Completed`
  (AC-1, AC-2, AC-3, AC-5); every failure path enqueues `CheckoutFailedEvent` and the cart comes back
  (AC-6, AC-7, AC-10); each stuck state times out with its own compensation (AC-13 … AC-16).
- Priority 2 (functional): restore merges into an existing cart (AC-11); unknown or delisted
  products and out-of-range counts (AC-9); defaults and validation of the sweeper's settings (AC-12);
  dashboard mapping (AC-4, AC-29, AC-30, AC-31); `TimedOut` lets the cart retry (AC-22).
- Priority 3 (unhappy / edge): replays of every new step (AC-1, AC-2, AC-6, AC-8, AC-19); sagas
  that are not stuck or moved on mid-sweep (AC-17); two instances racing (AC-18); late replies after
  a timeout (AC-19, AC-20, AC-21); a failing saga does not stop the sweep (AC-23); consumer setup
  failure, start-up, closed channel (AC-25, AC-26, AC-27).
- Priority 3b (review fixes): no sweep before a whole timeout of consuming, after a restart or an
  outage (AC-32, AC-33); unsent awaited commands deleted, in-flight ones waited for (AC-34, AC-35);
  "payment outcome unknown" at Error (AC-36); connection drops during the consumer set-up retried
  (AC-37); a replayed late reservation changes nothing (AC-38); stale restores skipped (AC-39); the
  first-cart race merges (AC-40); a broker-cancelled consumer is not consuming (AC-41); acks go to
  the delivering channel (AC-42). The PostgreSQL halves of AC-35 (the saga change rolls back with a
  lost outbox-row race) and AC-40 (the savepoint rollback) are Manual: EF InMemory has no
  transactions.
- Priority 4 (live stack, lead): over-stock restore (AC-10), a NUL in the first name with a short
  timeout (AC-24), `/health` (AC-28).

## Risks
- No automated test runs against PostgreSQL: the `xmin` and outbox-key races are simulated with the
  exceptions Npgsql raises (pattern from REL-SAGA-001); the index filter is checked on the EF model.
- The sweeper's timing uses a fake `TimeProvider`, but `SagaRepository` stamps `UpdatedDate` with
  the system clock; tests seed `UpdatedDate` directly.
- AC-24 needs the orchestrator started with `SagaTimeout__Timeout` set short (e.g. `00:00:30`) and a
  message published straight to the broker.
