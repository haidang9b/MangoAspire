# Feedback loops in this repo

Pick the first row that can show the reported symptom. Lower rows cost more to run.

| The symptom is in | Loop | It can't show |
|---|---|---|
| A business rule, query or validator | xUnit test on the handler or validator, in `tests/Services/<Service>.Tests/Features/` | EF InMemory has no transactions, SQL, unique indexes, foreign keys, row locks or `xmin` |
| Validation, transaction or logging behaviours | A test through the mediator pipeline, as in `tests/Services/ShoppingCart.API.Tests/Features/Carts/Checkout/CheckoutPipelineLoggingTests.cs` | The same |
| A route or its authorization | A route test, as in `tests/Services/Coupons.API.Tests/Routes/RouteAuthorizationTests.cs` | The gateway |
| The checkout saga | An orchestrator test in `tests/Services/Mango.Orchestrators.Tests/Sagas/`. Deliver the event twice, late, or out of order | A real broker |
| The event bus or the outbox | `tests/EventBus.RabbitMQ.Tests/` or `tests/Mango.Infrastructure.Tests/` | A real broker |
| The SPA | A Playwright spec in `tests/e2e/tests/`, with `page.route` faking the API. The SPA has no unit test runner | Needs the AppHost |
| Several services at once | A request through the gateway (`https://localhost:7000`), then the trace in the Aspire dashboard and the logs in Loki by `trace_id` | Needs the AppHost |

One xUnit loop:

```powershell
dotnet test tests/Services/<Service>.Tests/<Service>.Tests.csproj --filter "FullyQualifiedName~<Class>.<Method>"
```

Only one AppHost runs per machine, on shared dev data. Ask before you start one if the user or another
agent may be using it.

## Harder cases

- **Nothing happens downstream.** A failing event handler sends its message to the service's `.dlx`
  dead-letter exchange and acks it, so the broker never redelivers it. Only transient failures are retried
  first (`docs/EVENT_BUS.md`). Look there and in the consumer's log before you suspect the publisher.
- **A race or a constraint.** Reproduce the losing interleaving with an EF interceptor, as
  `ConcurrentCartCreationInterceptor` does in
  `tests/Services/ShoppingCart.API.Tests/Features/Carts/UpsertCartTests.cs`, or run it against the real
  PostgreSQL through the AppHost.
- **It only affects some users.** Seed two users, two carts or two orders. A test with one of
  everything can't show a missing filter.
- **It used to work.** Find the change with `git log -S "<code>" -- <path>`, or run `git bisect` in a
  separate worktree so the user's checkout stays put.
- **It is flaky.** Build once, then repeat the test with `--no-build` and count the failures. Tests that
  share process-wide state (an `ActivitySource`, a static) may fail only in parallel.
- **It is slow.** Record a number first: span durations in the Aspire dashboard, or a timed test. Then
  look for a query inside a loop, a missing index or a read that tracks entities.
- **Only a person can trigger it.** Give numbered steps and say exactly which output to paste back.
