# Response log PII: the mediator logs the outcome, not the response

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-10

## Problem
Security ticket SEC-LOG-002. Severity: **medium**. Customers' personal data (name, email, phone)
is written to the logs at Information level on every order-details request, and kept wherever the
logs go. There is no card data and no credential, but anyone with log access can read it.

`LoggingBehavior` (`src/Shared/Mango.Infrastructure/Behaviors/LoggingBehavior.cs:21`) runs for every
mediator request in seven services and logs the whole response:

```csharp
_logger.LogInformation("Command {CommandName} handled - response: {@Response}", request.GetGenericTypeName(), val);
```

- Every handler returns `ResultModel<T>` (`src/Shared/Mango.Core/Domain/Cqrs.cs`), a `record`
  whose `Data` is the handler's DTO.
- `{@X}` is Serilog syntax. Microsoft.Extensions.Logging treats the `@` as part of the name and
  renders the value with `ToString()`: in the formatted message (`IncludeFormattedMessage = true`,
  `src/Shared/Mango.ServiceDefaults/Extensions.cs:63`) and in the OpenTelemetry attribute
  `@Response`. A record's generated `ToString()` prints every public property, and a nested record
  prints its own. A class prints only its type name. SEC-LOG-001 recorded the same gotcha.
- So `GET /api/orders/{id}` (Orders `GetOrderById`, `ResultModel<OrderDetailDto>`) logs
  `ResultModel { Data = OrderDetailDto { …, FirstName = …, LastName = …, Email = …, Phone = …, … } }`
  to the Aspire dashboard and to Loki. This happens each time a customer or an admin opens an order.
- The other record responses (`CouponDto`, `ProductDto`, `SettingDto`, `StockLevelsDto`,
  `CheckoutHealthDto`, `CouponRedemptionDto`) carry no personal data, but they put business data in
  every "handled" line. A record response added later would leak whatever it carries, with no change
  to the logging code.

**History.** SEC-PCI-001 (`specs/checkout-card-data/`) made the pipeline behaviours log the
**request** by type name only (line 19). It left the `{@Response}` value out of scope because
responses carry no card data. Nobody checked them for other personal data.

## User & outcome
- **Customers:** their name, email and phone no longer reach the logs when they or an admin open
  an order.
- **Operators / developers:** the "handled" line still shows which request finished and whether it
  returned an error (`IsError`), which tells saga-step failures apart. Those steps return an error
  result rather than throw (payment declined, stock not reserved, order not found).

## Scope
### In
- `LoggingBehavior`'s "handled" line logs `{CommandName}` (the type name, as now) and `{IsError}`,
  and nothing else from the response: not `Data` and not `ErrorMessage`.
- To read `IsError` from an open-generic `TResponse`, `Mango.Core` gains a non-generic
  `IResultModel { bool IsError { get; } }`, which `ResultModel<T>` implements. This is the same
  marker-interface pattern the behaviours already use (`ITransactionRequest` in `TxBehavior`,
  `IIdentifiedCommand` in `IdentifiedBehavior`). The record's members and its JSON stay as they
  are. A response that is not an `IResultModel` logs `IsError` as null; none exists today.
- Unit tests in `tests/Mango.Infrastructure.Tests/Behaviors/LoggingBehaviorTests.cs` (new).
- A search of `src/` (bin/obj excluded) for other log calls that destructure (`{@…}`) or pass whole
  DTOs or responses. Each finding gets a decision; the findings are listed under Out.

### Out
- **SEC-LOG-001** (card data in the RabbitMQ event bus's span tags and warning logs,
  `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`), fixed on master in #46. Its leak was different
  (the raw JSON message body on a span tag and in a `{Message}` warning). This ticket touches no
  `EventBus.RabbitMQ` file and no event; the two only share the `{@X}` / record-`ToString()`
  gotcha, which SEC-LOG-001 wrote down.
- **The request side** of the pipeline (`LoggingBehavior` line 19, `ValidationBehavior`,
  `TxBehavior`): it already logs type names only (SEC-PCI-001) and stays unchanged.
- **Findings from the search, not changed here:**
  - `Identity.API` `MainModule/Account/ExternalController.cs:88`,
    `LogDebug("External claims: {@claims}", …)`. Would log an external login's claims (email,
    name). It cannot run today: Identity.API registers no external authentication handler, the
    call only runs when Debug is on (`IsEnabled(LogLevel.Debug)`), and every `appsettings*.json`
    sets `Default` to `Information`. It is Duende quickstart UI code. Follow-up candidate if an
    external provider is ever added.
  - ChatAgent's `{Query}` placeholders (`KnowledgeSearchService` at Debug, `WebSearchPlugin` at
    Warning) log a search string built from the customer's chat text. That is free text, not a
    response or DTO. It is a different class of problem (redacting chat content) and a follow-up
    candidate. ChatAgent's CDC handlers are also out of bounds for this run.
  - `GlobalExceptionHandler` logs `exception.Message`. FluentValidation's messages name the
    property, not the value; this is not object rendering.
  - `PerformanceInterceptor` logs a slow query's `CommandText`. EF Core parameterises values and
    sensitive-data logging is off, so no row data appears.
  - User ids (`{UserId}`) in saga, cart and chat logs: pseudonymous subject ids, logged on purpose
    for support.
  - Traces: no span tag carries a request or response (checked: only `messaging.*`, outbox ids and
    exception tags).
- **Log lines already written** to the dashboard or Loki are not scrubbed. They age out with the
  stores' retention.
- `ErrorMessage` in logs: see Constraints.

## Constraints & assumptions
- **No `ErrorMessage` in the log.** It is free text a handler composes (today, e.g., `"Order {id}
  not found"` or a decline reason), and a later handler could interpolate anything into it.
  Handlers that need their reason in the logs already log it with typed placeholders: ProcessPayment
  logs `"Payment declined for order {OrderId}: {Reason}"`, and CompleteOrder and ReserveProductStock
  log their warnings. CancelOrder's not-found path does not, but its consumer logs
  `Handling CancelOrderCommand: {OrderId}` in the same trace, and `IsError = True` marks the result.
- **Log level and message prefix unchanged** (Information, `Command {CommandName} handled`), so
  existing Loki queries on that text keep matching.
- **No new package and no `Program.cs` change.** `LoggingBehavior`'s constructor and registration are
  unchanged, so the seven services' pipeline-registration tests still hold.
- **Technical impact:**

  | Area | Change |
  |------|--------|
  | Mango.Core | `Domain/Cqrs.cs`: `IResultModel` interface; `ResultModel<T> : IResultModel`. |
  | Mango.Infrastructure | `Behaviors/LoggingBehavior.cs`: the "handled" line logs `{CommandName}` and `{IsError}` only. |
  | Tests | `tests/Mango.Infrastructure.Tests/Behaviors/LoggingBehaviorTests.cs` (new). The existing `CheckoutPipelineLoggingTests` (ShoppingCart.API.Tests) keeps covering the request side. |
  | Services, endpoints, persistence, events, SPA | None. |

- **Edge cases:** a `null` response logs `IsError` as null and does not throw (AC-6, appended after
  approval at the lead's code review). Value-type responses
  are boxed by the `as` check; none exist today. i18n, currency, timezones and the identity
  providers are not involved.

## Open questions
None. The choices above (the `IResultModel` interface, leaving out `ErrorMessage`, and the scope of
each finding) are recorded in the ticket's `## Decisions`, for the lead to confirm at approval.

## Related
- Ticket: `.agent/tickets/SEC-LOG-002/ticket.md`
- Related ticket: `.agent/tickets/SEC-LOG-001/ticket.md` (event-bus card data; no overlap)
- Earlier spec: [specs/checkout-card-data/spec.md](../checkout-card-data/spec.md) (request logging, `{@Response}` left out)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
