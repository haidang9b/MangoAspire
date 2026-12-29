# Architecture — source map and invariants

.NET 11 + .NET Aspire microservices e-commerce platform with a React/Vite SPA.
Dual identity providers (Duende IdentityServer via `Identity.API`, OpenIddict via
`OpenIdentity.App`), PostgreSQL, RabbitMQ, outbox-based data sync (`docs/DATA_SYNC.md`).

## Source map (`src/`)

- `Mango.AppHost/` — Aspire AppHost; orchestrates all services locally (the run entrypoint).
- `Gateway/` — API gateway (YARP). Proxies the business APIs only; both frontends reach the identity
  provider directly.
- `Services/` — the microservices, Vertical Slice Architecture:
  - `Products.API`, `Orders.API`, `Payments.API`, `ShoppingCart.API`, `Coupons.API`
  - `Identity.API` (Duende), `OpenIdentity.App` (OpenIddict) — mutually exclusive; the AppHost
    starts exactly one. See `.agent/memory/domains/identity.md`.
  - `Mango.Orchestrators` — the saga orchestrator service. See
    `.agent/memory/domains/checkout-saga.md`.
  - `ChatAgent.App` — RAG chat agent with guardrails (`docs/CHAT_AGENT_RAG.md`).
- `Shared/` — `Mango.Core`, `Mango.Events`, `Mango.Infrastructure`, `Mango.RestApis`, `Mediator`,
  `Mango.ServiceDefaults` (`src/Shared/Mango.ServiceDefaults/`: shared observability/resiliency
  defaults referenced by every service).
  - Caching: `ICacheManager` (`Mango.Core.Caching`) → `HybridCacheManager`
    (`Mango.Infrastructure.Caching`, HybridCache), registered via `AddCacheManager()`.
  - Outbox: `IOutbox` → `outbox_messages` + `OutboxRelay` (`Mango.Infrastructure.Outbox`), registered
    via `AddOutbox<TDbContext>()` plus `OutboxInterceptor` on the context. Handlers in services with a
    DB enqueue instead of calling `PublishAsync` on `IEventBus`. See `docs/EVENT_BUS.md`.
  - Data sync: `ISyncSource<TData>` / `ISyncReplica<TKey>` / `AddSyncSource` / `AddSync`
    (`Mango.Infrastructure.Sync`) replicate one service's data to read copies in others, on top of the
    outbox. Shared infrastructure, not a repository layer. See `.agent/memory/domains/data-sync.md`.
- `EventBus`, `EventBus.RabbitMQ` — abstracted event bus (`IEventBus`) on RabbitMQ (the unused
  Azure Service Bus implementation was deleted in REFACTOR-VSA-001). Each consuming service
  subscribes in `builder.AddIntegrationEvents()`, `Extensions/IntegrationEventsExtensions.cs`.
- `UI/mango-ui/` — React 19 + Vite + TypeScript SPA. See
  `.agent/memory/domains/frontend-spa.md`.

## Tests

- `tests/Services/`: `ChatAgent.App.Tests`, `Coupons.API.Tests`, `Mango.Orchestrators.Tests`,
  `OpenIdentity.App.Tests` (options only so far), `Orders.API.Tests`, `Payments.API.Tests`,
  `Products.API.Tests`, `ShoppingCart.API.Tests`.
- `tests/EventBus.RabbitMQ.Tests/`: the shared RabbitMQ event bus (consumer telemetry, publisher
  confirms and retries).
- `tests/Mango.Infrastructure.Tests/`: shared infrastructure (the outbox), EF InMemory.
- `tests/Mango.Architecture.Tests/`: the guardrails as tests, over every project in `src/Services/`.
  A new deliberate repository goes in its `AllowedRepositories` as well as in the list below.

All use xUnit + Moq + Shouldly.

## Project-wide invariants

- Solution file: `MangoAspire.sln` at the repo root.
- Agent guidance:
  - `AGENTS.md` is the always-on index, and `CLAUDE.md` imports it.
  - Rules, skills and agents live in `.claude/`.
  - `.github/instructions/` and `.github/agents/` are a generated Copilot mirror.
  - See `.agent/tools/harness.md`.

## Configuration, names, cancellation (REFACTOR-CONFIG-001)

- Options are `AddOptions<T>()` + data annotations + `ValidateOnStart()`; nested objects need
  `[ValidateObjectMembers]` or `ValidateDataAnnotations` skips them. A type shared by two parents
  (`SeedUserOptions`) cannot name its full key; the parent validates it (`IValidatableObject`). Registrations that receive an
  `IConfiguration` use `.Bind(section)`, not `BindConfiguration` (their unit tests register none).
  Shared: `AddServiceUrlsOptions` (idempotent, marker singleton) and `AddSeedUsersOptions` in
  `Mango.Infrastructure`; `AbsoluteHttpUrlAttribute` in `Mango.Core.Options` (required + absolute
  http/https). Consumers read `IOptions<T>`, never a second raw `.Get<T>()` at registration.
- Every `Program.cs` migrates before `Run`, so the host's own start-up validation would come after
  migrating and seeding: the shared `MigrateDatabaseAsync<TDbContext>()` (`Mango.Infrastructure`)
  runs the `IAsyncStartupValidator` first. Each service's `MigrateDatabaseAsync()` is a
  one-line call to it.
- `ResourceNames` (namespace `Mango.Core.Hosting`) holds the Aspire resource names; the AppHost references
  `Mango.Core` with `IsAspireProjectResource="false"`. Values must never change (a renamed database is
  created empty on the shared volume); `ResourceNamesTests` pins them.
- `IIntegrationEventHandler.HandleAsync(event, CancellationToken)` gets the consumer's stopping token.
  A stop-caused `OperationCanceledException` (also one during a retry wait) is neither acked nor
  dead-lettered; a handler's own timeout is still a failure (retried only if a `TimeoutException`
  is in its chain).
- Routes bind the request token. Exceptions that pass `CancellationToken.None` because they change
  something outside their transaction: the checkout route (coupon use counted in Coupons.API first),
  OpenIdentity's role-delete cache invalidation, and ChatAgent's assistant-answer save (already in
  the cached history). Migrations and seeding pass none too: before `Run`, `ApplicationStopping`
  cannot fire. `TxBehavior` uses the execution strategy's token overload, so the retry delay is
  cancellable. ASP.NET Core's exception-handler middleware answers an aborted
  request's `OperationCanceledException` with 499 without calling `GlobalExceptionHandler`.

## Deliberate exceptions to the stated rules

These look like violations and are not — do not "fix" them:

- **`Mango.Orchestrators` uses `Repositories/SagaRepository.cs`** even though the rest of the
  codebase forbids the repository pattern. Saga state persistence is where it is wanted.
- **`ChatAgent.App/Services/ChatHistoryRepository.cs`** is a repository too, kept on purpose
  (REFACTOR-VSA-001, lead decision): `ChatRoute` and the singleton `ChatHistoryMemoryStorage` (through
  a scope per call) share the same history queries, so they live in one scoped service rather than in
  a handler.
- **`Mango.Infrastructure/ProcessedMessages/ProcessedMessageRepository.cs`** is shared
  infrastructure behind `IdentifiedBehavior`, not a data layer for handlers; handlers never call it.
- **ShoppingCart's `CheckoutDto` and `ApplyCoupon.Command` are plain `IRequest<ResultModel<bool>>`,
  not `ICommand`** (PERF-API-001): each calls Coupons.API and then saves once, and as `ICommand`
  `TxBehavior` held a connection idle in a transaction for the whole HTTP call. Their validators
  still run (`ValidationBehavior` is not tied to `ICommand`). A second save or a savepoint in either
  handler needs another answer, not a return to `ICommand`.
- **Saga-step commands return their failure instead of throwing `DataVerificationException`:**
  `ReserveProductStock`, `ProcessPayment`, `CancelOrder`, `CompleteOrder`. Only integration-event
  handlers send them, never a route. A throw rolls back `TxBehavior` (and any failure event in the
  outbox) and dead-letters the command, so the saga would never hear; a returned failure acks it.
  `ProcessPayment` still throws for the one case that should dead-letter (a repeat with different
  details). The rule applies to commands a route sends.
- **Integration handlers throw for a failed validation but not for other error results**
  (REFACTOR-VALIDATION-001): `ValidationBehavior` returns its failure, and `ThrowIfInvalid()` throws only
  when `ValidationErrors` is not empty, so the message is dead-lettered as before. Throwing on every
  `IsError` would dead-letter the saga-step failures above. The exception names fields and rules, never
  the messages: the bus writes its text to logs, spans and dead-letter headers.
- `Mango.Common` was removed in commit `2a525cf`; references to it in older docs are stale.
