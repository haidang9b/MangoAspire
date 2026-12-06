# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

## Startup validation

- [ ] AC-1: Given a host that registers the RabbitMQ event bus with `EventBus:SubscriptionClientName`
  or `EventBus:DomainName` missing or blank, when the host starts, then start throws
  `OptionsValidationException` whose message names that key; with both set (as in every consuming
  service's `appsettings.json`) the event-bus options validate. (OQ-1)
- [ ] AC-2: Given `EventBus:RetryCount` < 0, `EventBus:PublishAttemptTimeout` ≤ 0,
  `EventBus:Stream:PrefetchCount` = 0, `EventBus:Stream:CheckpointEveryMessages` < 1,
  `EventBus:Stream:CheckpointInterval` ≤ 0 or `EventBus:Stream:HandlerRetryCount` < 0, when the host
  starts, then start throws `OptionsValidationException` naming the setting; the defaults validate.
  (OQ-1)
- [ ] AC-3: Given an API whose `ServiceUrls:IdentityApp` (or any other `ServiceUrls` entry) is blank
  or not an absolute `http`/`https` URL, when its host starts, then start throws
  `OptionsValidationException` naming the key; the defaults and an endpoint URL such as
  `https://localhost:5001` validate. (OQ-1)
- [ ] AC-4: Given a valid `ServiceUrls` section, when the JWT bearer options and the Refit clients of
  ShoppingCart and ChatAgent are resolved, then the authority and base addresses equal the configured
  values, read from the validated `IOptions<ServiceUrlsOptions>`.
- [ ] AC-5: Given ChatAgent with `AIAgent:ModelId`, `AIAgent:ApiKey` or `AIAgent:ApiUrl` missing or
  blank, or `AIAgent:ApiUrl` not an absolute `http`/`https` URL, when `AddServices` runs and the host
  starts, then registration succeeds and start throws `OptionsValidationException` naming the key
  (not Semantic Kernel's `ArgumentException` at registration). (OQ-1)
- [ ] AC-6: Given ChatAgent with all three model settings set and `AIAgent:ApiUrl` an absolute URL
  whose host does not resolve, when the host starts, then the options validate: nothing contacts the
  endpoint. (OQ-1)
- [ ] AC-7: Given `SeedUsers:Admin` or `SeedUsers:Customer` with `Id`, `UserName`, `Password` or
  `Role` missing, when a host using the shared seed-user registration starts, then start throws
  `OptionsValidationException` naming the key; the values in both identity providers'
  `appsettings.json` validate. (OQ-1)
- [ ] AC-8: Given OpenIdentity.App with `OpenIddict:Clients:MangoWeb:ClientSecret` or
  `OpenIddict:Clients:MangoServices:ClientSecret` missing, or a redirect or post-logout URI that is
  not an absolute `http`/`https` URL, when the host starts, then start throws
  `OptionsValidationException` naming the key; with only the secrets set, every other value equals
  today's inline fallback (`mango`, `https://localhost:7002/signin-oidc`, …). (OQ-1)
- [ ] AC-9: Given `OpenIdentity.App/Data/DbInitializer.cs`, when it seeds clients, then it reads
  client settings only through `IOptions<OpenIddictClientsOptions>`: no `IConfiguration` dependency
  and no `OpenIddict:Clients` key string remain in it.
- [ ] AC-10: Given a host with invalid options, when `MigrateDatabaseAsync<TDbContext>()` runs, then
  it throws `OptionsValidationException` before it migrates the database.

## Shared names and migration

- [ ] AC-11: Given `ResourceNames`, when it is compared with the names the AppHost used before, then
  every value is unchanged (`eventbus`, `productdb`, `orderdb`, `paymentdb`, `coupondb`, `identitydb`,
  `openidentitydb`, `shoppingcartdb`, `sagaorchestratorsdb`, `chatagentdb`, and the project names), so
  existing databases and volumes keep their names.
- [ ] AC-12: Given `src/Mango.AppHost`, `src/Services` and `src/Shared`, when they are searched for
  the event-bus and database name literals outside `ResourceNames.cs` and `Program.cs`, then none
  remain; after the REFACTOR-VSA-001 integration step, none remain in `Program.cs` either.
- [ ] AC-13: Given the solution, when it is searched for `Database.MigrateAsync`, then the only call
  is in `Mango.Infrastructure`'s shared `MigrateDatabaseAsync<TDbContext>()`, and every service's
  `Program.cs` line `await app.MigrateDatabaseAsync();` (or its identity-provider equivalent)
  compiles unchanged.

## Cancellation token

- [ ] AC-14: Given a message on a classic queue, when `RabbitMQEventBus` dispatches it, then the
  handler's `HandleAsync` receives the consumer's stopping token, not `CancellationToken.None`; the
  same holds for a record dispatched by `RabbitMqStreamConsumer`. (OQ-2)
- [ ] AC-15: Given a handler that throws `OperationCanceledException` because the consumer is
  stopping, when the classic consumer handles the failure, then the message is neither acknowledged
  nor dead-lettered; given the same in the stream consumer, the record is neither dead-lettered nor
  counted as processed, so its offset is not checkpointed. (OQ-3)
- [ ] AC-16: Given each integration event handler (Products, Coupons, ShoppingCart, Orders, Payments,
  Mango.Orchestrators, ChatAgent), when it handles an event with a token, then it passes that token
  to `ISender.SendAsync`, to the saga orchestrator, or to its EF Core calls. (OQ-2)
- [ ] AC-17: Given the saga orchestrator, when it handles any step or a timeout with a token, then it
  passes that token to every `ISagaRepository` call and to `IOutbox.EnqueueAsync`, and the repository
  passes it to EF Core. (OQ-2)
- [ ] AC-18: Given `src/Services` and `src/Shared`, when they are searched for EF Core async calls
  (`ToListAsync`, `FirstOrDefaultAsync`, `SaveChangesAsync`, `FindAsync`, `AddAsync`, `AnyAsync`,
  `CountAsync`, `MigrateAsync`, …) without a token argument, then none remain (`EventBus.ServiceBus`
  excepted: REFACTOR-VSA-001 deletes it). (OQ-2)
- [ ] AC-19: Given a ChatAgent turn, when the customer's request token is cancelled after the answer
  was produced, then the answer is still saved to the chat history (saved with
  `CancellationToken.None`), and history loads and the customer's question receive the request token.
  (OQ-2)

## Behaviour unchanged

- [ ] AC-20: Given the dev stack started by the AppHost (Duende), when every service starts, then
  each starts without an options validation error, chat still answers with its fallback, and the e2e
  suite passes. (lead e2e)

## Added at plan approval (lead, 2026-12-06)

- [ ] AC-21: Given any Minimal API route in `src/Services` (13 route files), when it handles a
  request, then it binds the request's `CancellationToken` and passes it to `ISender.SendAsync` and to
  every direct async call, except the writes listed under the ticket's `## Decisions`, which pass
  `CancellationToken.None`. (OQ-2)
- [ ] AC-22: Given `POST /api/carts/checkout` and OpenIdentity's `DELETE /api/roles/{name}`, when the
  client disconnects mid-request, then the command still runs to the end (`CancellationToken.None`),
  because each makes a change outside its own transaction (a coupon use counted in Coupons.API;
  cached profiles invalidated after the delete). (OQ-2)
- [ ] AC-23: Given a request whose client has disconnected, when its handler throws
  `OperationCanceledException`, then the response status is 499 and `GlobalExceptionHandler` is not
  invoked (nothing is logged as a server error); any other exception still reaches it. (OQ-2)
- [ ] AC-24: Given a Refit interface in `src/Services` or `src/Shared`, or ChatAgent's web-search
  `HttpClient` call, when its caller has a token, then every method takes a `CancellationToken` and
  the caller passes its own (Mango.Web excepted). (OQ-2)
- [ ] AC-25: Given no user secrets (CI), when `dotnet test MangoAspire.sln` runs with
  `DOTNET_ENVIRONMENT=Testing` and `ASPNETCORE_ENVIRONMENT=Testing`, then every test passes, and no
  test project declares a `UserSecretsId` or calls `AddUserSecrets`.

## Non-functional
- [ ] Build: `dotnet build MangoAspire.sln` adds no warning to the 106 on the `origin/master` baseline
  (`df3db7e`).
- [ ] Format: `dotnet format --verify-no-changes MangoAspire.sln` is clean.
- [ ] Security: no new endpoint or unauthenticated surface; no secret value added to source or logs
  (validation messages name keys, never values).

## Out of scope (reminder)
- Renaming the misspelt migration (OQ-4); moving seed data out of migrations; Mango.Web; ChatAgent's
  nested tuning options.
