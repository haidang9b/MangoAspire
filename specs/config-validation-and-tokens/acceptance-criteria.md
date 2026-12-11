# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

## Startup validation

- [x] AC-1: Given a host that registers the RabbitMQ event bus with `EventBus:SubscriptionClientName`
  or `EventBus:DomainName` missing or blank, when the host starts, then start throws
  `OptionsValidationException` whose message names that key; with both set (as in every consuming
  service's `appsettings.json`) the event-bus options validate. (OQ-1)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:    46` EventBus.RabbitMQ.Tests). xUnit `StartAsync_When_QueueOrExchangeNameIsMissing_Then_ThrowsNamingTheKey` (5 cases), `ValidateAsync_When_OnlyTheTwoNamesAreSet_Then_TheDefaultsPass` (moved from Mango.Orchestrators.Tests at code review).
- [x] AC-2: Given `EventBus:RetryCount` < 0, `EventBus:PublishAttemptTimeout` ≤ 0,
  `EventBus:Stream:PrefetchCount` = 0, `EventBus:Stream:CheckpointEveryMessages` < 1,
  `EventBus:Stream:CheckpointInterval` ≤ 0 or `EventBus:Stream:HandlerRetryCount` < 0, when the host
  starts, then start throws `OptionsValidationException` naming the setting; the defaults validate.
  (OQ-1)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:    46` EventBus.RabbitMQ.Tests). xUnit `StartAsync_When_TuningValueIsOutOfRange_Then_ThrowsNamingTheKey` (7 cases), `ValidateAsync_When_OnlyTheTwoNamesAreSet_Then_TheDefaultsPass`.
- [x] AC-3: Given an API whose `ServiceUrls:IdentityApp` (or any other `ServiceUrls` entry) is blank
  or not an absolute `http`/`https` URL, when its host starts, then start throws
  `OptionsValidationException` naming the key; the defaults and an endpoint URL such as
  `https://localhost:5001` validate. (OQ-1)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   119` (Mango.Infrastructure.Tests). xUnit `AddMangoJwtAuthentication_When_IdentityAppIsNotAnAbsoluteHttpUrl_Then_StartThrowsNamingTheKey`, `AddServiceUrlsOptions_When_AUrlIsMalformed_Then_StartThrowsNamingTheKey`, `ValidateAsync_When_DefaultsOrAnEndpointUrl_Then_ServiceUrlsPass`.
- [x] AC-4: Given a valid `ServiceUrls` section, when the JWT bearer options and the Refit clients of
  ShoppingCart and ChatAgent are resolved, then the authority and base addresses equal the configured
  values, read from the validated `IOptions<ServiceUrlsOptions>`.
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   119` (Mango.Infrastructure.Tests); `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:    74` (ShoppingCart.API.Tests); `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   290` (ChatAgent.App.Tests). xUnit `AddMangoJwtAuthentication_When_IdentityAppIsConfigured_Then_TheAuthorityIsTheValidatedValue`, `AddServiceUrlsOptions_When_CalledByTwoRegistrations_Then_ValidatesOnce`, `AddServices_When_CouponsApiUrlIsConfigured_Then_TheClientUsesTheValidatedValue`, `AddServices_When_ServiceUrlsAreConfigured_Then_TheRefitClientsUseThem`.
- [x] AC-5: Given ChatAgent with `AIAgent:ModelId`, `AIAgent:ApiKey` or `AIAgent:ApiUrl` missing or
  blank, or `AIAgent:ApiUrl` not an absolute `http`/`https` URL, when `AddServices` runs and the host
  starts, then registration succeeds and start throws `OptionsValidationException` naming the key
  (not Semantic Kernel's `ArgumentException` at registration). (OQ-1)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   290` (ChatAgent.App.Tests). xUnit `AddServices_When_AModelSettingIsMissingOrMalformed_Then_RegistersAndStartThrowsNamingTheKey` (8 cases: each key absent or blank, `ApiUrl` relative or `ftp`).
- [x] AC-6: Given ChatAgent with all three model settings set and `AIAgent:ApiUrl` an absolute URL
  whose host does not resolve, when the host starts, then the options validate: nothing contacts the
  endpoint. (OQ-1)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   290` (ChatAgent.App.Tests). xUnit `ValidateAsync_When_TheEndpointHostDoesNotResolve_Then_TheModelSettingsPass` (`https://mango-model.invalid`).
- [x] AC-7: Given `SeedUsers:Admin` or `SeedUsers:Customer` with `Id`, `UserName`, `Password` or
  `Role` missing, when a host using the shared seed-user registration starts, then start throws
  `OptionsValidationException` naming the key; the values in both identity providers'
  `appsettings.json` validate. (OQ-1)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:   120` Mango.Infrastructure.Tests); `Passed!  - Failed:     0, Passed:    14` OpenIdentity.App.Tests. xUnit `AddSeedUsersOptions_When_AnAccountFieldIsMissing_Then_StartThrowsNamingTheExactKey` (asserts e.g. `SeedUsers:Admin:Role is required.`), `ValidateAsync_When_TheIdentityProvidersSeedAccounts_Then_SeedUsersPass`.
  - Amended by BUGHUNT-001 (`specs/bughunt-review-fixes/` AC-8), 2026-12-11: `Password` is no longer required. The seed passwords moved to each provider's `appsettings.Development.json`, and both seeders skip an account without one, so start must not refuse it. xUnit `AddSeedUsersOptions_When_AnAccountPasswordIsMissing_Then_ValidationPasses`, `AddOpenIdentitySeedOptions_When_ASeedAccountPasswordIsMissing_Then_ValidationPasses`.
- [x] AC-8: Given OpenIdentity.App with `OpenIddict:Clients:MangoWeb:ClientSecret` or
  `OpenIddict:Clients:MangoServices:ClientSecret` missing, or a redirect or post-logout URI that is
  not an absolute `http`/`https` URL, when the host starts, then start throws
  `OptionsValidationException` naming the key; with only the secrets set, every other value equals
  today's inline fallback (`mango`, `https://localhost:7002/signin-oidc`, …). (OQ-1)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:    14` (OpenIdentity.App.Tests). xUnit `AddOpenIdentitySeedOptions_When_AClientSettingIsMissingOrMalformed_Then_StartThrowsNamingTheKey` (11 cases, nested clients), `ValidateAsync_When_OnlyTheSecretsAreSet_Then_TheOtherValuesAreTheOldFallbacks`, `ValidateAsync_When_TheAppHostSuppliesEndpointUris_Then_TheyAreUsed`.
- [x] AC-9: Given `OpenIdentity.App/Data/DbInitializer.cs`, when it seeds clients, then it reads
  client settings only through `IOptions<OpenIddictClientsOptions>`: no `IConfiguration` dependency
  and no `OpenIddict:Clients` key string remain in it.
  - Evidence: `git grep -n -e "IConfiguration" -e "OpenIddict:Clients" -- src/Services/OpenIdentity.App/Data/DbInitializer.cs` -> no output (0 lines); the class takes `IOptions<OpenIddictClientsOptions> clients`.
- [x] AC-10: Given a host with invalid options, when `MigrateDatabaseAsync<TDbContext>()` runs, then
  it throws `OptionsValidationException` before it migrates the database.
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:   120` Mango.Infrastructure.Tests). xUnit `MigrateDatabaseAsync_When_OptionsAreInvalid_Then_ThrowsBeforeMigrating`, `MigrateDatabaseAsync_When_OptionsAreValid_Then_GoesOnToMigrate`.

## Shared names and migration

- [x] AC-11: Given `ResourceNames`, when it is compared with the names the AppHost used before, then
  every value is unchanged (`eventbus`, `productdb`, `orderdb`, `paymentdb`, `coupondb`, `identitydb`,
  `openidentitydb`, `shoppingcartdb`, `sagaorchestratorsdb`, `chatagentdb`, and the project names), so
  existing databases and volumes keep their names.
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   119` (Mango.Infrastructure.Tests). xUnit `ResourceName_When_Compared_Then_KeepsItsOriginalValue` (22 cases).
- [x] AC-12: Given `src/Mango.AppHost`, `src/Services` and `src/Shared`, when they are searched for
  the event-bus and database name literals outside `ResourceNames.cs` and `Program.cs`, then none
  remain; after the REFACTOR-VSA-001 integration step, none remain in `Program.cs` either.
  - Evidence: `grep -rnE '"(eventbus|productdb|orderdb|paymentdb|coupondb|identitydb|openidentitydb|shoppingcartdb|sagaorchestratorsdb|chatagentdb)"' src/Mango.AppHost src/Services src/Shared --include=*.cs` (excluding `ResourceNames.cs` and `Migrations/`) on `df641d9` -> no output; the seven `IntegrationEventsExtensions` from REFACTOR-VSA-001 call `AddRabbitMQEventBus(ResourceNames.EventBus)`.
- [x] AC-13: Given the solution, when it is searched for `Database.MigrateAsync`, then the only call
  is in `Mango.Infrastructure`'s shared `MigrateDatabaseAsync<TDbContext>()`, and every service's
  `Program.cs` line `await app.MigrateDatabaseAsync();` (or its identity-provider equivalent)
  compiles unchanged.
  - Evidence: `grep -rn "Database.MigrateAsync" src --include=*.cs` -> one line, `src/Shared/Mango.Infrastructure/Extensions/MigrationExtensions.cs:34`; `dotnet build MangoAspire.sln` -> `0 Error(s)` with every `Program.cs` calling `await app.MigrateDatabaseAsync();` (identity providers: their init methods) unchanged.

## Cancellation token

- [x] AC-14: Given a message on a classic queue, when `RabbitMQEventBus` dispatches it, then the
  handler's `HandleAsync` receives the consumer's stopping token, not `CancellationToken.None`; the
  same holds for a record dispatched by `RabbitMqStreamConsumer`. (OQ-2)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:    31` (EventBus.RabbitMQ.Tests). xUnit `OnMessageReceived_When_Delivered_Then_TheHandlerGetsTheStoppingToken`, ProcessDelivery_When_ARecordArrives_Then_TheHandlerGetsTheStoppingToken (removed with the stream consumer and CDC handlers, REFACTOR-CDC-001).
- [x] AC-15: Given a handler that throws `OperationCanceledException` because the consumer is
  stopping, when the classic consumer handles the failure, then the message is neither acknowledged
  nor dead-lettered; given the same in the stream consumer, the record is neither dead-lettered nor
  counted as processed, so its offset is not checkpointed. (OQ-3)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:    46` EventBus.RabbitMQ.Tests). xUnit `OnMessageReceived_When_StoppedWhileHandling_Then_NeitherAcksNorDeadLetters`, `OnMessageReceived_When_TheHandlerTimesOutOnItsOwn_Then_DeadLettersAsBefore`, ProcessDelivery_When_StoppedWhileHandling_Then_NeitherDeadLettersNorCheckpointsTheRecord (removed with the stream consumer and CDC handlers, REFACTOR-CDC-001), ProcessDelivery_When_StoppedDuringTheRetryDelay_Then_DoesNotDeadLetter (removed with the stream consumer and CDC handlers, REFACTOR-CDC-001), ProcessDelivery_When_TheHandlerTimesOutOnItsOwn_Then_RetriesThenDeadLettersAcksAndCheckpoints (removed with the stream consumer and CDC handlers, REFACTOR-CDC-001).
- [x] AC-16: Given each integration event handler (Products, Coupons, ShoppingCart, Orders, Payments,
  Mango.Orchestrators, ChatAgent), when it handles an event with a token, then it passes that token
  to `ISender.SendAsync`, to the saga orchestrator, or to its EF Core calls. (OQ-2)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> 1,031 passed, 0 failed. xUnit `HandleAsync_When_GivenTheConsumerToken_Then_PassesItToTheOrchestrator` (7 orchestrator handlers), `HandleAsync_When_CreateOrderCommandArrives_Then_PassesTheConsumerTokenToTheMediator` and the Cancel/Complete twins, `HandleAsync_When_ReserveProductStockCommandArrives_Then_PassesTheConsumerTokenToTheMediator`, `HandleAsync_When_ReleaseProductStockCommandArrives_Then_PassesTheConsumerTokenToTheMediator`, `HandleAsync_When_GivenTheConsumerToken_Then_PassesItToTheMediator` (Payments, Coupons), `HandleAsync_When_CheckoutFailedEventArrives_Then_SendsRestoreCartKeyedOnTheEventId` (now verifies the token), `HandleAsync_When_TheConsumerIsStopping_Then_StopsWithoutWriting` (shared `SyncEventHandler`, which ChatAgent now uses, EF InMemory; replaces the ChatAgent CDC-handler test of the same name, removed with REFACTOR-CDC-001). `grep -rn "public async Task HandleAsync(" src/Services --include=*.cs | grep -v CancellationToken` -> no output.
- [x] AC-17: Given the saga orchestrator, when it handles any step or a timeout with a token, then it
  passes that token to every `ISagaRepository` call and to `IOutbox.EnqueueAsync`, and the repository
  passes it to EF Core. (OQ-2)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:   177` Mango.Orchestrators.Tests). xUnit `StartAsync_When_GivenTheConsumerToken_Then_PassesItToTheRepositoryAndTheOutbox`, `OnPaymentFailedAsync_When_GivenTheConsumerToken_Then_PassesItToEveryRepositoryAndOutboxCall`; every `ISagaRepository` method takes a required token and `SagaRepository` passes it to each EF call.
- [x] AC-18: Given `src/Services` and `src/Shared`, when they are searched for EF Core async calls
  (`ToListAsync`, `FirstOrDefaultAsync`, `SaveChangesAsync`, `FindAsync`, `AddAsync`, `AnyAsync`,
  `CountAsync`, `MigrateAsync`, …) without a token argument, then none remain (`EventBus.ServiceBus`
  excepted: REFACTOR-VSA-001 deletes it). (OQ-2)
  - Evidence: `grep -rnE "\.(ToListAsync|FirstOrDefaultAsync|SingleOrDefaultAsync|AnyAsync|CountAsync|SaveChangesAsync|FindAsync|AddAsync|MigrateAsync|ExecuteSqlRawAsync|ExecuteSqlInterpolatedAsync)\(\)" src/Services src/Shared --include=*.cs` (excluding `Migrations/`) -> no output; the same calls with arguments all pass a token (multi-line ones on their last line; migrations pass `CancellationToken.None`, D19). `TxBehavior` hands the token to the execution strategy: xUnit `HandleAsync_When_CancelledDuringATransientFailure_Then_TheStrategyStopsRetrying`.
- [x] AC-19: Given a ChatAgent turn, when the customer's request token is cancelled after the answer
  was produced, then the answer is still saved to the chat history (saved with
  `CancellationToken.None`), and history loads and the customer's question receive the request token.
  (OQ-2)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   290` (ChatAgent.App.Tests). xUnit `ChatStreamingAsync_When_TheCustomerLeavesAfterTheDraft_Then_TheAnswerIsStillSaved`.

## Behaviour unchanged

- [x] AC-20: Given the dev stack started by the AppHost (Duende), when every service starts, then
  each starts without an options validation error, chat still answers with its fallback, and the e2e
  suite passes. (lead e2e)
  - Evidence: lead e2e 2026-12-06 at `6eb6958`, AppHost from this worktree, Duende and OpenIddict: `pnpm --dir tests/e2e test` -> 63/64 passed under each provider; the one failure is the pre-existing master bug `coupon-limits.spec.ts:57` (`getStockLevels(customer)` is 403 since SEC-AUTH-002, fixed separately in `fix/e2e-coupon-limits-admin-stock`), and with that one-word fix applied temporarily it passed on this Duende stack (3 passed), exercising the payment-failure saga path. All services stayed running (Products, ShoppingCart, Orders, Payments, Coupons, ChatAgent, Orchestrators, Gateway, Mango.Web, plus Identity.API or OpenIdentity.App); RabbitMQ `.dlx` queue counts were unchanged across the run.

## Added at plan approval (lead, 2026-12-06)

- [x] AC-21: Given any Minimal API route in `src/Services` (13 route files), when it handles a
  request, then it binds the request's `CancellationToken` and passes it to `ISender.SendAsync` and to
  every direct async call, except the writes listed under the ticket's `## Decisions`, which pass
  `CancellationToken.None`. (OQ-2)
  - Evidence: `grep -rn "async (" src/Services/*/Routes/*.cs | grep -v CancellationToken` after the code-review fixes -> 5 lines: the two multi-line Orders lambdas (token on a later line), the checkout (D12), and OpenIdentity's role POST and DELETE (`RoleManager` takes no token; the delete passes `CancellationToken.None` to the cache). `GET /api/roles` now binds the token (`ToListAsync(cancellationToken)`). Every `sender.SendAsync(...)` in a route passes `cancellationToken` except the checkout.
- [x] AC-22: Given `POST /api/carts/checkout`, when the client disconnects mid-request, then the
  command still runs to the end (`CancellationToken.None`), because it counts a coupon use in
  Coupons.API before its own commit; and given OpenIdentity's `DELETE /api/roles/{name}`, which has
  nothing to cancel (`RoleManager` takes no token), its cache invalidation passes
  `CancellationToken.None` so a disconnect cannot skip it. (OQ-2; reworded at code review)
  - Evidence: `git grep -n "CancellationToken.None" -- src/Services/ShoppingCart.API/Routes/CartEndpoints.cs src/Services/OpenIdentity.App/Routes/RoleEndpoints.cs` -> `CartEndpoints.cs:68: }, CancellationToken.None);` and `RoleEndpoints.cs:29: await userProfileCache.InvalidateAllAsync(CancellationToken.None);`.
- [x] AC-23: Given a request whose client has disconnected, when its handler throws
  `OperationCanceledException`, then the response status is 499 and `GlobalExceptionHandler` is not
  invoked (nothing is logged as a server error); any other exception still reaches it. (OQ-2)
  - Evidence: `dotnet test MangoAspire.sln` on `df641d9` -> `Passed!  - Failed:     0, Passed:   119` (Mango.Infrastructure.Tests). xUnit `UseGlobalExceptionHandler_When_TheClientDisconnected_Then_Answers499WithoutTheGlobalHandler`, `UseGlobalExceptionHandler_When_ACancellationIsNotAClientDisconnect_Then_TheGlobalHandlerAnswers500`.
- [x] AC-24: Given a Refit interface in `src/Services` or `src/Shared`, or ChatAgent's web-search
  `HttpClient` call, when its caller has a token, then every method takes a `CancellationToken` and
  the caller passes its own (Mango.Web excepted). (OQ-2)
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed).
  - Evidence: `dotnet test MangoAspire.sln` after the code-review fixes -> 1,034 passed, 0 failed (`Passed!  - Failed:     0, Passed:   290` ChatAgent.App.Tests; `Passed!  - Failed:     0, Passed:    74` ShoppingCart.API.Tests). xUnit `AddProductAsync_When_InvokedThroughTheKernel_Then_PassesTheInvocationTokenToTheCartApi`, `GetCouponAsync_When_InvokedThroughTheKernel_Then_PassesTheInvocationTokenToTheCouponsApi` (invoked through Semantic Kernel; the token stays out of the function's parameters), `HandleAsync_When_GivenTheRequestToken_Then_PassesItToTheCouponLookup`. `grep -rn -B1 "Task<" src/Services/*/Services/I*Api.cs | grep "Task<" | grep -v CancellationToken` -> no output.
- [x] AC-25: Given no user secrets (CI), when `dotnet test MangoAspire.sln` runs with
  `DOTNET_ENVIRONMENT=Testing` and `ASPNETCORE_ENVIRONMENT=Testing`, then every test passes, and no
  test project declares a `UserSecretsId` or calls `AddUserSecrets`.
  - Evidence: `DOTNET_ENVIRONMENT=Testing ASPNETCORE_ENVIRONMENT=Testing dotnet test MangoAspire.sln --no-build` after the code-review fixes -> exit 0, 10 projects `Passed!`, 0 failed; `grep -rn "UserSecretsId\|AddUserSecrets" tests --include=*.cs --include=*.csproj` -> 0 lines.

## Non-functional
- [x] Build: `dotnet build MangoAspire.sln` adds no warning to the 106 on the `origin/master` baseline
  (`df3db7e`).
  - Evidence: `dotnet build MangoAspire.sln --no-incremental` after the code-review fixes -> `106 Warning(s)`, `0 Error(s)`; the set of (file, code, message) equals the baseline's, no new and none gone.
- [ ] Format: `dotnet format --verify-no-changes MangoAspire.sln` is clean. Unmet as worded: master
  already fails it on 18 files this ticket does not touch (CHARSET, FINALNEWLINE in Identity.API,
  OpenIdentity.App, Mango.Web and others). Every file this branch changes passes
  `dotnet format --verify-no-changes MangoAspire.sln --include <changed files>` (exit 0).
- [x] Security: no new endpoint or unauthenticated surface; no secret value added to source or logs
  (validation messages name keys, never values).
  - Evidence: `git diff origin/master...HEAD -- src` adds no `Map*` route and no `AllowAnonymous`; every new `ErrorMessage` names a configuration key, for example `[Required(ErrorMessage = "AIAgent:ApiKey is required: the key of the Azure OpenAI endpoint.")]`.

## Out of scope (reminder)
- Renaming the misspelt migration (OQ-4); moving seed data out of migrations; Mango.Web; ChatAgent's
  nested tuning options.
