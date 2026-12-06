# Validate configuration at startup; pass the cancellation token through

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-06 (approved by the lead with three changes: HTTP routes and outbound
Refit calls in scope, AC-21 … AC-25; `AIAgent` keys required only with evidence; nested validation
proven by test)

## Problem
Backlog item 21 (REFACTOR-CONFIG-001, P3, severity low) in
`docs/audits/2026-12-05-security-tech-debt-backlog.md`. REL-OUTBOX-001 (#52) already added a token
to `IEventBus.PublishAsync` and validates `OutboxOptions` on start. Re-confirmed on `origin/master`
at `df3db7e`:

1. **A missing setting fails late, or with an unclear message.** These options types are bound with
   `Configure<T>` and never validated:
   - `EventBusOptions` and `StreamConsumerOptions` (`EventBus.RabbitMQ/RabbitMqDependencyInjectionExtensions.cs:29-30`);
   - `ServiceUrlsOptions` (`ShoppingCart.API/Extensions/IServiceCollectionExtensions.cs:68`), also read
     raw with `.Get<ServiceUrlsOptions>()` at registration in
     `Mango.Infrastructure/Extensions/JwtAuthenticationExtensions.cs:33` (every API),
     `ShoppingCart.API/Extensions/IServiceCollectionExtensions.cs:72` and
     `ChatAgent.App/Extensions/IServiceCollectionExtensions.cs:143`;
   - `AIAgentConfiguration` (`ChatAgent.App/Extensions/IServiceCollectionExtensions.cs:68`);
   - `SeedUsersOptions` in both identity providers (`Identity.API/Extensions/IdentityServerExtensions.cs:18`,
     `OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs:83`), checked by hand only
     when seeding (`SeedUserOptions.Validate`).

   *Observed:* a blank `EventBus:SubscriptionClientName` reaches the broker as an empty queue name;
   a malformed `ServiceUrls:*` fails inside `new Uri(...)` on the first call; a blank
   `AIAgent:ModelId` stops ChatAgent with Semantic Kernel's
   `ArgumentException: … (Parameter 'deploymentName')` thrown during service registration
   (verified against Semantic Kernel 1.78), and a blank `AIAgent:ApiUrl` or `ApiKey` fails only
   on the first chat. *Expected:* the service refuses to start, with an `OptionsValidationException`
   that names the configuration key.
2. **Magic strings.** `"eventbus"` appears in the AppHost and in every consuming service's
   `Program.cs` (7); each database name is written twice, once in `AppHost.cs:36-44` and once in
   the service's `GetConnectionString`/`AddNpgsqlDataSource` calls. A typo on one side compiles,
   then hangs or fails at runtime.
3. **Raw configuration keys.** `OpenIdentity.App/Data/DbInitializer.cs:158-225` reads ten
   `configuration["OpenIddict:Clients:…"]` keys, each with its own inline fallback.
4. **No token in event handlers.** `IIntegrationEventHandler.HandleAsync` takes no
   `CancellationToken` (`EventBus/Abstractions/IIntegrationEventHandler.cs`), so the RabbitMQ
   consumers (`RabbitMQEventBus.cs:656`, `RabbitMqStreamConsumer.cs:355`) cannot stop a handler, and
   no handler can pass a token onward: not to the mediator, the saga orchestrator and its repository,
   or EF Core. EF calls without a token: 18 in ChatAgent (CDC handlers, `ProductsPlugin`,
   `ChatHistoryRepository`, migration), plus `DeleteProduct.cs:16`, `GetProductById.cs:31`,
   `CreateProduct.cs:56`, `UpsertCart.cs:94,161`, ShoppingCart's `ProductCdcEventHandler`,
   `SagaRepository` (8), `ProcessedMessageRepository.ExistsAsync` and every `MigrateAsync`.
5. **Copied migration code.** Seven services each carry the same `MigrateDatabaseAsync` in
   `Extensions/WebApplicationExtensions.cs`; the two identity providers inline it.
6. **Migration hygiene.** One migration is misspelt (`Orders.API` `20260209085353_AddIdempotanceConsumer`),
   and seed data lives inside migrations (`Coupons.API` `SeedData`, `HasData` in
   `CouponConfiguration`).

## User & outcome
- **Operator / developer:** a service with a missing or malformed setting fails at startup, before
  it migrates or seeds a database, with a message naming the key to fix, instead of starting and
  failing on the first request or message.
- **Operator:** stopping a service cancels the event handlers it is running; the in-flight message
  is redelivered (queue) or re-read (stream), never dead-lettered because of the shutdown.
- **Developer:** one place names the Aspire resources, one place migrates a database, and the
  compiler requires every event handler to accept and pass the token.

## Scope
### In
- **Validated options**, each registered with `AddOptions<T>()` + bind + `ValidateDataAnnotations()`
  (nested objects through `[ValidateObjectMembers]`) + `ValidateOnStart()`, with an error message
  naming the configuration key:

  | Options type | Section | Required / checked (OQ-1) |
  |---|---|---|
  | `EventBusOptions` | `EventBus` | `SubscriptionClientName`, `DomainName` required; `RetryCount` ≥ 0; `PublishAttemptTimeout` > 0 |
  | `StreamConsumerOptions` | `EventBus:Stream` | `PrefetchCount` ≥ 1; `CheckpointEveryMessages` ≥ 1; `CheckpointInterval` > 0; `HandlerRetryCount` ≥ 0 (defaults unchanged) |
  | `ServiceUrlsOptions` | `ServiceUrls` | every URL required and an absolute `http`/`https` URL; defaults unchanged (`https://<resource name>`) |
  | `AIAgentConfiguration` | `AIAgent` | `ApiUrl` (absolute `http`/`https`), `ApiKey`, `ModelId` required, each because today's code already fails without it (evidence below); no reachability check |
  | `SeedUsersOptions` | `SeedUsers` | `Admin` and `Customer`: `Id`, `UserName`, `Password`, `Role` required (what `SeedUserOptions.Validate` checks today, which it replaces) |
  | `OpenIddictClientsOptions` (new) | `OpenIddict:Clients` | `MangoWeb:ClientSecret`, `MangoServices:ClientSecret` required; client ids required; redirect and post-logout URIs absolute `http`/`https`; defaults equal today's inline fallbacks |

  **Why each `AIAgent` key is required** (checked on `df3db7e` with Semantic Kernel 1.78 and
  Azure.AI.OpenAI 2.9.0-beta.1, the versions ChatAgent restores; scratch programs, not committed):

  | Key | Absent | Present but `""` (the committed `appsettings.json` value) |
  |---|---|---|
  | `ModelId` | `config.ModelId ?? throw new ArgumentNullException(...)` at registration (`IServiceCollectionExtensions.cs:217`): ChatAgent does not start | `AddAzureOpenAIChatCompletion("")` throws `ArgumentException: The value cannot be an empty string or composed entirely of whitespace. (Parameter 'deploymentName')` at registration: ChatAgent does not start |
  | `ApiUrl` | `?? throw new ArgumentNullException(...)` at registration (`:176`): ChatAgent does not start | `new Uri("")` throws `UriFormatException: Invalid URI: The URI is empty.` each time the Azure OpenAI client is built (`:205`): every model call fails |
  | `ApiKey` | `?? throw new ArgumentNullException(...)` at registration (`:177`): ChatAgent does not start | `new ApiKeyCredential("")` throws `ArgumentException: Value cannot be an empty string. (Parameter 'key')` (`:206`): every model call fails |

  ChatAgent has no keyless path: it always builds `AzureOpenAIClient` with an `ApiKeyCredential`,
  so a keyless local model server already needs a non-empty placeholder key (`AzureOpenAIClient`
  accepts any non-empty key for `http://localhost:1234`). `ApiKey` is therefore required, not optional.

  `ServiceUrlsOptions` and `SeedUsersOptions` get one shared registration each in
  `Mango.Infrastructure`, used by every service that binds them. The JWT authority and the Refit
  base addresses read the validated `IOptions<ServiceUrlsOptions>` instead of a second raw read at
  registration. ChatAgent reads `ApiUrl`/`ApiKey` from the validated options when the Azure OpenAI
  client is built, and skips registering the chat model when `ModelId` is blank so that startup
  validation, not Semantic Kernel, reports it.
- **Fail before side effects:** the shared `MigrateDatabaseAsync` runs the host's startup
  validation (`IAsyncStartupValidator`) before it migrates, so invalid settings stop the service
  before it touches its database or seeds.
- **Shared resource names:** `Mango.Core.Hosting.ResourceNames` holds the event-bus connection name,
  the nine database names and the project resource names. The AppHost references `Mango.Core`
  (`IsAspireProjectResource="false"`) and uses them; services use them in their connection-string
  and data-source calls and in the `ServiceUrlsOptions` defaults. Values are unchanged. The
  `"eventbus"` literal in each `Program.cs` is replaced in the integration step after
  REFACTOR-VSA-001 merges (it owns `Program.cs` and moves those calls).
- **Typed OpenIddict client options** in `OpenIdentity.App`, used by `DbInitializer` in place of the
  raw keys, with a new `tests/Services/OpenIdentity.App.Tests` project for their validation.
- **Cancellation token (OQ-2, OQ-3):**
  - `IIntegrationEventHandler.HandleAsync(event, CancellationToken)` (generic and non-generic),
    no default value, so the compiler finds every implementation and call site.
  - Both RabbitMQ consumers pass their stopping token. A handler cancelled by shutdown leaves its
    message unacknowledged (the queue redelivers it) or its stream offset unadvanced (re-read on
    restart); it is never dead-lettered or checkpointed for that reason.
  - Every handler passes the token onward: `ISender.SendAsync`, `ICheckoutSagaOrchestrator` (all
    methods), `ISagaRepository` (all methods), `IOutbox.EnqueueAsync`, EF Core.
  - Every EF Core async call in `src/Services` and `src/Shared` passes a token: the caller's where it
    has one. Migrations and identity seeding pass `CancellationToken.None`: they run before `Run`,
    where `ApplicationStopping` cannot fire yet (the console lifetime hooks Ctrl+C and SIGTERM only in
    `WaitForStartAsync`), so no token could cancel them.
  - ChatAgent: `IChatHistoryRepository` and `IChatHistoryMemoryStorage` take a token; the turn
    passes the request token to history loads and to saving the customer's question. The
    assistant's answer is saved with `CancellationToken.None` on purpose: it is already in the
    cached history, and the database must match it even if the customer has gone.
    `ProductsPlugin` kernel functions take the invocation token.
  - `EventBus.ServiceBus` gets only the mechanical signature fix (REFACTOR-VSA-001 deletes it).
  - **HTTP routes (lead's change to OQ-2):** every Minimal API route in `src/Services` (Products,
    Coupons, ShoppingCart, Orders, Mango.Orchestrators, ChatAgent, OpenIdentity.App: 13 route files)
    takes the request's `CancellationToken` and passes it to `ISender.SendAsync` and to every direct
    async call. A write that would leave a side effect half-done outside its own transaction if
    cancelled passes `CancellationToken.None` instead, decided per case in the ticket's
    `## Decisions`: the checkout (it counts a coupon use in Coupons.API before its own commit).
    OpenIdentity's role delete has nothing to cancel (`RoleManager` takes no token); its cache
    invalidation passes `CancellationToken.None` so a disconnect cannot skip it. Commands whose
    only effects are their own database transaction (plus its outbox) take the token: a cancel rolls
    the transaction back.
  - A client disconnect is not logged as a server error: ASP.NET Core's `ExceptionHandlerMiddleware`
    (behind `UseGlobalExceptionHandler`) already answers an `OperationCanceledException` on an
    aborted request with 499 without calling `GlobalExceptionHandler` (checked on .NET 11), so the
    handler needs no change; a test pins it.
  - **Outbound calls:** every Refit method in `src/Services` and `src/Shared` takes a
    `CancellationToken` and every caller passes its own (ShoppingCart's `ICouponsApi`; ChatAgent's
    `ICouponsApi` and `ICartApi` through the plugins' kernel-function token), as does ChatAgent's
    web-search `HttpClient` call. Mango.Web stays out.
- **Shared migration:** `Mango.Infrastructure` gets `MigrateDatabaseAsync<TDbContext>()`. Each
  service's existing `MigrateDatabaseAsync()` becomes a one-line call to it, so every `Program.cs`
  stays unchanged; the identity providers migrate through it before they seed.

### Out
- Mango.Web's routes, controllers and Refit clients (legacy).
- **The misspelt migration (OQ-4):** `20260209085353_AddIdempotanceConsumer` keeps its id, class
  and file name: existing databases have applied that id.
- **Seed data inside migrations:** `Coupons.API` `SeedData` and `HasData` stay. Moving them needs a
  data migration on databases that already hold the rows; not a trivial, safe fix.
- **Mango.Web** (legacy, retirement undecided): its `Configure<ServiceUrlsOptions>` and
  `Configure<OpenIdConnectOptions>` are unchanged. The new annotations on `ServiceUrlsOptions` have
  no effect there, because it does not call `ValidateDataAnnotations`.
- ChatAgent's nested tuning options (`Guard`, `History`, `RateLimit`, `KnowledgeBase`,
  `ToolAuthorization`, `Http`, `Embedding`): they keep their defaults and in-code clamps.
- Code-built registries (`RabbitMQInfo`, `StreamSubscriptionInfo`, `EventBusSubscriptionInfo`),
  which are filled by `AddSubscription` rather than bound from configuration; `PaymentOptions`
  (one bool); exchange names such as `"orders-domain.events"`, which come from each service's
  `EventBus:DomainName` rather than from Aspire; the Gateway's YARP cluster addresses (JSON).

## Constraints & assumptions
- **Must not break the dev stack or e2e.** Every required value is supplied today: each consuming
  service's `appsettings.json` sets `EventBus:DomainName` and `SubscriptionClientName`; the
  `ServiceUrls` defaults are valid and the AppHost sets `ServiceUrls__IdentityApp` to an endpoint
  URL; both identity providers' `appsettings.json` set every seed-user field;
  `OpenIdentity.App/appsettings.json` sets both client secrets and the AppHost sets the redirect URIs
  to endpoint URLs; ChatAgent's user secrets on the dev machine set `AIAgent:ApiUrl` (an absolute
  `https` URL whose host does not resolve), `ApiKey` and `ModelId`. Validation never contacts the
  endpoint, so chat keeps falling back as it does today.
- **ChatAgent without model settings** (docker-compose, a fresh clone) already fails to start today
  (blank `ModelId`); after this change it fails at the same point in startup with a message naming
  `AIAgent:ModelId`, `AIAgent:ApiUrl` and `AIAgent:ApiKey`.
- **Behaviour change, OpenIddict:** the two client secrets were required only when the client did
  not exist yet; now they are required at every start. Validation is stricter in two more ways:
  besides the two secrets, the client ids (`mango`, `mango-spa`, `mango-services` by default) must not be blank and every redirect and post-logout URI must be an absolute `http`/`https` URL. `appsettings.json` and the AppHost supply valid values for all of them.
- **Ownership (parallel tickets):** `Program.cs` files belong to REFACTOR-VSA-001, which also renames
  Orders' `Intergrations/` folder and deletes `EventBus.ServiceBus`. This ticket edits handlers in
  place and keeps each service's `await app.MigrateDatabaseAsync();` call working unchanged.
- **Technical impact per service:**
  - `EventBus` / `EventBus.RabbitMQ`: interface change; consumers pass and honour the token;
    options annotations and validated registration.
  - `Mango.Core`: `ResourceNames`; annotations on `ServiceUrlsOptions` and `SeedUsersOptions`
    (`SeedUserOptions.Validate` removed).
  - `Mango.Infrastructure`: `AddServiceUrlsOptions`, `AddSeedUsersOptions`,
    `MigrateDatabaseAsync<TDbContext>`; `ProcessedMessageRepository.ExistsAsync` token;
    `IdentifiedBehavior` passes it.
  - `Mango.AppHost`: reference to `Mango.Core`; constants for every resource name.
  - Products, Coupons, ShoppingCart, Orders, Payments, Mango.Orchestrators, ChatAgent: handlers,
    EF calls, extensions; ChatAgent options and history interfaces; the orchestrator's interfaces.
  - Identity.API, OpenIdentity.App: shared seed-user options and migration; OpenIdentity typed
    client options and a new test project.
  - No new endpoints, no schema change, no migration, no SPA change, no change to either identity
    provider's tokens.

## Open questions
- [x] OQ-1: Which settings become required at startup, in particular ChatAgent's model settings? — owner: lead (acting PO)
- [x] OQ-2: How far does "the token is passed through every async path" reach: HTTP route handlers and outbound HTTP calls too? — owner: lead (acting PO)
- [x] OQ-3: What happens to a message whose handler is cancelled because the service is stopping? — owner: lead (acting PO)
- [x] OQ-4: Rename the misspelt migration `AddIdempotanceConsumer`? — owner: lead (acting PO)

## Related
- Ticket: `.agent/tickets/REFACTOR-CONFIG-001/ticket.md`
- Backlog: [docs/audits/2026-12-05-security-tech-debt-backlog.md](../../docs/audits/2026-12-05-security-tech-debt-backlog.md) (section 21)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
- Event bus: [docs/EVENT_BUS.md](../../docs/EVENT_BUS.md)
