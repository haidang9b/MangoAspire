# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

The finding each AC covers is in parentheses; the IDs are defined in `spec.md`. "The full run"
below is `dotnet test MangoAspire.sln` on the merged branch: 1,222 passed, 0 failed across 10
projects (baseline at `276a1ea`: 1,091). Every new test was red before its fix, as recorded in the
ticket. An AC left unticked needs a running stack or a browser; it is listed in the ticket and the PR
as a manual check.

## Identity
- [x] AC-1: (C1) Given an OpenIddict user who belongs to no role but has a stored `role: Admin` user claim, when a principal is built for a token, then it carries no `role` claim.
  - Evidence: the full run, `Passed!  - Failed:     0, Passed:    30` OpenIdentity.App.Tests. xUnit `CreatePrincipalAsync_When_UserHasNoRolesLeft_Then_IssuesNoRoleAndNoSecurityStamp`, `ApplyRoleClaims_When_UserHasNoRoles_Then_RemovesStoredRoleClaims`.
- [x] AC-2: (C1) Given an OpenIddict user in the Customer role with a stored `role: Admin` user claim, when a principal is built for a token, then its only `role` claim is Customer.
  - Evidence: xUnit `ApplyRoleClaims_When_UserHasRoles_Then_EmitsOnlyCurrentRoles`, in the same run.
- [x] AC-3: (C1) Given a new OpenIddict registration or seed user, when the account is created, then no `role` user claim is stored.
  - Evidence: xUnit `Register_When_Succeeded_Then_StoresNoRoleClaim`, `InitializeAsync_When_SeedingUsers_Then_StoresNoRoleClaim`.
- [x] AC-4: (C1b) Given the Duende clients that receive refresh tokens, when an access token is refreshed, then its claims are rebuilt from the profile service (`UpdateAccessTokenClaimsOnRefresh` is true).
  - Evidence: `grep -c UpdateAccessTokenClaimsOnRefresh src/Services/Identity.API/sd.json` -> `2` (`mango` and `mango-spa`, the only clients with `AllowOfflineAccess`).
- [ ] AC-5: (C3) Given a Duende registration with a blank first or last name, when it is submitted, then the account is created without a 500, and `given_name` is the first name and `family_name` the last name.
- [ ] AC-6: (K1) Given either identity provider, when a user enters a wrong password 5 times, then the account is locked for 15 minutes and the login page says so.
  - Partial evidence (OpenIddict only; Duende needs the manual check): xUnit `Login_When_PasswordIsWrong_Then_CountsTheFailureTowardsLockout`, `Login_When_AccountIsLockedOut_Then_ShowsTheLockedOutMessage`, `AddOpenIdentityServices_When_Registered_Then_LocksAnAccountForFifteenMinutesAfterFiveFailures`.
- [ ] AC-7: (K2) Given either identity provider, when one client IP posts login or register more often than the limit, then it gets 429.
  - Partial evidence (OpenIddict only; Duende needs the manual check): xUnit `UseOpenIdentityPipeline_When_OneIpPostsTheLoginFormElevenTimes_Then_TheEleventhGets429`, `AddOpenIdentityServices_When_OneIpSendsMoreThanTenAccountPosts_Then_TheEleventhGets429`, `LoginAndRegister_When_Posted_Then_UseTheAccountPolicy`.
- [x] AC-8: (K3) Given the base `appsettings.json` of either provider, then it holds no seed password; given a seed user with no password configured, when the seeder runs, then it skips that user with a warning.
  - Evidence: `grep -c Password src/Services/Identity.API/appsettings.json` -> `0`; in `src/Services/OpenIdentity.App/appsettings.json` the only match is the local database connection string (SEC-HARDEN-001 #4, out of scope). xUnit `InitializeAsync_When_ASeedUserHasNoPassword_Then_SkipsItAndLogsAWarning`, `AddSeedUsersOptions_When_AnAccountPasswordIsMissing_Then_ValidationPasses`, `AddOpenIdentitySeedOptions_When_ASeedAccountPasswordIsMissing_Then_ValidationPasses`. The Duende seeder's skip has no test project (TEST-INT-001); see AC-39.

## Messaging and saga
- [x] AC-9: (A1) Given the broker is unreachable when the event bus first resolves its connection, when it becomes reachable, then the consumer retries, starts consuming and reports Healthy; while it waits it reports Degraded, not Failed.
  - Evidence: the full run, `Passed!  - Failed:     0, Passed:    78` EventBus.RabbitMQ.Tests. xUnit `StartAsync_When_BrokerUnreachableWhenTheConnectionIsFirstCreated_Then_RetriesAndConsumes` (asserts Degraded while waiting, then Healthy).
- [x] AC-10: (A1) Given the CDC stream consumer's setup fails with a transient error, when the cause clears, then it retries and starts consuming, and its state is visible to health checks.
  - Superseded by REFACTOR-CDC-001 (stream consumer removed; merged from master 2026-12-11). The queue consumer's half of A1 is AC-9.
  - Evidence: `git grep -n -e RabbitMqStreamConsumer -e AddStreamSubscription -- src` -> no output. Before the merge: xUnit StartAsync_When_StreamSetupFailsTransiently_Then_RetriesAndStartsConsuming, StartAsync_When_TheStreamDoesNotExistYet_Then_RetriesAndConsumes, StartAsync_When_StreamSetupFailsForAReasonThatIsNotTransient_Then_ReportsUnhealthyWithoutRetrying, AddRabbitMQEventBus_When_Registered_Then_AddsTheStreamConsumerCheckToHealthButNotToAlive (all removed with the stream consumer and its health check, REFACTOR-CDC-001).
- [x] AC-11: (A2) Given a handler that fails with a transient database error and then succeeds, when the message is processed, then it is acked and not dead-lettered.
  - Evidence: xUnit `OnMessageReceived_When_HandlerFailsTransientlyThenSucceeds_Then_AcksWithoutDeadLettering`, `IsTransientHandlerFailure_When_AHandlerFails_Then_OnlyTransientDatabaseErrorsAndTimeoutsAtAnyDepthCount`.
- [x] AC-12: (A2) Given a handler that fails with a non-transient error, when the message is processed, then it is dead-lettered at once, as before.
  - Evidence: xUnit `OnMessageReceived_When_HandlerFailsNonTransiently_Then_DeadLettersAtOnce`, `OnMessageReceived_When_HandlerKeepsFailingTransiently_Then_DeadLettersAfterHandlerRetryCountPlusOneAttempts`.

## Shared infrastructure and commerce
- [x] AC-13: (B2) Given `pageIndex = int.MaxValue`, when a query is paginated, then it returns an empty page instead of a negative offset.
  - Evidence: the full run, `Passed!  - Failed:     0, Passed:   165` Mango.Infrastructure.Tests. xUnit `Paginate_When_PageIndexOverflowsSkip_Then_ReturnsEmptyPage`.
- [x] AC-14: (H2) Given a page size above 100, when a query is paginated, then at most 100 rows are returned.
  - Evidence: xUnit `Paginate_When_PageSizeAboveMaximum_Then_ClampsTo100`, `PaginatedItems_When_Created_Then_ReportsThePageSizePaginateUsed`.
- [x] AC-15: (C2) Given an http identity authority in Development, when the JwtBearer options are resolved, then they resolve without the HTTPS-metadata error; outside Development HTTPS metadata stays required.
  - Evidence: xUnit `AddMangoJwtAuthentication_When_AuthorityIsHttpInDevelopment_Then_ResolvesBearerOptions`, `AddMangoJwtAuthentication_When_AuthorityIsHttpInProduction_Then_RequiresHttpsMetadata`.
- [x] AC-16: (H1) Given an unhandled exception outside Development, when the global handler writes the 500, then the body does not contain the exception message; in Development it still does.
  - Evidence: xUnit `TryHandleAsync_When_UnhandledExceptionInProduction_Then_HidesExceptionMessage`, `TryHandleAsync_When_UnhandledExceptionInDevelopment_Then_IncludesExceptionMessage`, `TryHandleAsync_When_DataVerificationExceptionInProduction_Then_KeepsItsMessage`.
- [x] AC-17: (F6) Given a checkout request whose name, email, phone or other free-text field contains a control character or exceeds its column length, when it is validated, then it is rejected; a name with Vietnamese diacritics is accepted.
  - Evidence: the full run, `Passed!  - Failed:     0, Passed:    94` ShoppingCart.API.Tests. xUnit `Validate_When_FirstNameContainsNul_Then_Fails`, `Validate_When_PhoneContainsControlCharacter_Then_Fails`, `Validate_When_LastNameOrEmailContainsControlCharacter_Then_FailsOnThatField`, `Validate_When_FieldExceedsMaxLength_Then_Fails`, `Validate_When_NamesHaveVietnameseDiacritics_Then_IsValid`.
- [x] AC-18: (H3) Given the AppHost's Grafana resource, then anonymous visitors get the Viewer role and cannot save dashboards or change data sources, users, alerting or settings.
  - Evidence: `grep -n GF_AUTH_ src/Mango.AppHost/ObservabilityExtensions.cs` -> `.WithEnvironment("GF_AUTH_ANONYMOUS_ORG_ROLE", "Viewer")`, `.WithEnvironment("GF_AUTH_DISABLE_LOGIN_FORM", "true")`, `.WithEnvironment("GF_AUTH_BASIC_ENABLED", "false")` (no login form or basic auth left for the built-in admin account).

## Chat agent
- [x] AC-19: (D1) Given the plugins imported into a kernel as `AgentService` does, then every runtime function name is in `ToolCatalog`, and every write function is classified as a write.
  - Evidence: the full run, `Passed!  - Failed:     0, Passed:   353` ChatAgent.App.Tests. xUnit `AllFunctionNames_When_ComparedToThePlugins_Then_ContainsEveryKernelFunction`, `WriteFunctions_When_Listed_Then_AreAllRealFunctions`, `EnabledWriteTools_When_NotConfigured_Then_EnableEveryWriteFunction`.
- [x] AC-20: (D1) Given the real `CartPlugin` invoked through the kernel with a quantity above the cap, when the tool authorization filter runs, then the cart API is never called.
  - Evidence: xUnit `AutoFunctionCalling_When_RealCartPluginRequestsOverTheQuantityCap_Then_CartApiIsNeverCalled` (seeds the product and asserts the quantity-cap reason).
- [x] AC-21: (D2) Given grounding whose only matching digits are inside a product GUID, when a draft states that price or percentage, then the fact checker reports it as ungrounded.
  - Evidence: xUnit `Check_When_PriceMatchesOnlyDigitsInsideAProductId_Then_ReportsUngroundedPrice`, `Check_When_PercentageMatchesOnlyDigitsInsideAProductId_Then_ReportsUngroundedPercentage`, `Check_When_PriceMatchesOnlyDigitsInsideAnImageUrl_Then_ReportsUngroundedPrice`.
- [x] AC-22: (D3) Given a question the guards blocked, when the next allowed turn is sent, then the model does not receive the blocked text.
  - Evidence: xUnit `ChatStreamingAsync_When_PreviousQuestionWasBlocked_Then_ModelNeverReceivesTheBlockedText`, `GetChatHistoryAsync_When_AStoredQuestionWasBlocked_Then_ThePromptWithholdsIt`.
- [x] AC-23: (D4) Given a document whose content changes while the backfill is embedding it, when the backfill saves, then the document stays queued for embedding.
  - Evidence: xUnit `ExecuteAsync_When_ContentChangesWhileEmbedding_Then_TheDocumentStaysQueued`, `UpsertAsync_When_TheRowIsEmbeddedAfterItWasRead_Then_ItIsQueuedAgain`.
- [x] AC-24: (D5) Given a message or untrusted text containing Unicode Tag characters, then the format validator rejects the message and the untrusted-text filter strips them.
  - Evidence: xUnit `Validate_When_MessageHidesTextInUnicodeTagCharacters_Then_RejectsIt`, `Neutralize_When_TextContainsUnicodeTagCharacters_Then_StripsThem`, `Scan_When_AnInjectionIsSplitByAnInvisibleTagCharacter_Then_StillBlocksIt`.

## Frontends
- [ ] AC-25: (E1) Given the cart or checkout page is opened, then the cart is reloaded from the server; given a checkout succeeds, then the cart in the navbar is cleared; given a remove or coupon change fails, then the cart is reloaded and an error is shown.
- [ ] AC-26: (E2) Given a shopper in any time zone, when the checkout page opens, then the pre-filled pickup time passes validation, and the API receives the pickup time as an ISO UTC instant.
- [ ] AC-27: (E3) Given a completed sign-in, when the user presses Back, then the browser does not return to `/callback`.
- [ ] AC-28: (E4) Given a Mango.Web session whose saved access token has expired, when the next request arrives, then the user is signed in again instead of getting 401s.
- [ ] AC-29: (E5) Given a Mango.Web checkout that the cart service refuses, then the checkout page still shows the cart and the service's reason.
- [ ] AC-30: (H5) Given any state-changing Mango.Web request, then it is a POST that requires a valid antiforgery token; Logout and cart-line Remove are no longer GETs.
- [x] AC-31: (H6) Given Mango.Web's pipeline, then `UseAuthorization()` is called once.
  - Evidence: `grep -c UseAuthorization src/UI/Mango.Web/Program.cs` -> `1`.
- [ ] AC-32: (F10) Given a product description containing `&`, when Mango.Web shows it, then it reads `&`, and markup is still shown as text.
- [ ] AC-33: (F14) Given an admin edits a product in Mango.Web, when the save is sent, then it carries the product's `Version`, so a concurrent edit is refused.

## Added after the second review
- [x] AC-34: (R2-B1) Given the broker closes the consumer channel while the bus is running, then the bus subscribes again and reports Healthy; given a stop, it does not; given transient handler failures that outlast `EventBus:HandlerRetryBudget`, then the message is dead-lettered without further retries.
  - Evidence: xUnit `ChannelShutdown_When_TheBrokerClosesTheConsumerChannel_Then_SubscribesAgainAndReportsHealthy`, `StopAsync_When_TheConsumerChannelShutsDown_Then_DoesNotSubscribeAgain`, `OnMessageReceived_When_TransientFailuresOutlastTheRetryBudget_Then_StopsRetryingAndDeadLetters`.
- [x] AC-35: (R2-B2) Given `EventBus:RetryCount` or `EventBus:Stream:HandlerRetryCount` set to 0, then the bus starts and makes one attempt.
  - Superseded in part by REFACTOR-CDC-001 (stream consumer removed, so `EventBus:Stream:HandlerRetryCount` no longer exists).
  - Evidence: xUnit `PublishAsync_When_RetryCountIsZero_Then_TriesOnceAndThrows`, `OnMessageReceived_When_HandlerRetryCountIsZero_Then_DeadLettersATransientFailureAtOnce`; ProcessDelivery_When_HandlerRetryCountIsZero_Then_DeadLettersAfterOneAttempt (removed with the stream consumer, REFACTOR-CDC-001).
- [x] AC-36: (R2-C1) Given a customer asks the chat agent to check out, then the agent gets the manual-checkout guidance, not a refusal.
  - Evidence: xUnit `AutoFunctionCalling_When_TheCustomerAsksToCheckOut_Then_GetsTheManualCheckoutGuidance`.
- [x] AC-37: (R2-C2, R2-C3) Given a word split by a default-ignorable character or a noncharacter, then the validator rejects it and nothing throws; given grounding "09:00" or "10:00h", then "9:00" and "10:00" are grounded, and "50%" is not grounded by a price of 12.50.
  - Evidence: xUnit `Validate_When_AWordIsSplitByAnIgnorableOrFormatCharacter_Then_RejectsIt`, `Normalise_When_TextContainsANoncharacter_Then_DropsItInsteadOfThrowing`, `Scan_When_AnInjectionIsSplitByASoftHyphen_Then_StillBlocksIt`, `Check_When_PercentageOrTimeIsInTheGrounding_Then_Passes`, `Check_When_PercentageMatchesOnlyPartOfADecimalPrice_Then_ReportsUngroundedPercentage`.
- [ ] AC-38: (R2-F1, R2-F2) Given a Mango.Web session that has lapsed, when the user clicks Logout, then the IdP session ends; when the user posts a cart form, then after signing in again they are back on the form's page, not on a 405.
- [ ] AC-39: (R2-I1) Given Duende started once without `SeedUsers__Admin__Password`, when the password is set and the provider restarts, then the admin account is created.

## Added after the third and fourth reviews
- [x] AC-40: (R3-W3) Given a seed account whose Id or user name already belongs to a different account, when the seeder runs, then it creates nothing, does not fail, and logs a warning naming the `SeedUsers` key.
  - Evidence: xUnit `InitializeAsync_When_TheSeedIdBelongsToAnotherUserName_Then_LeavesItAndLogsAWarning`, `InitializeAsync_When_TheSeedUserNameBelongsToAnotherAccount_Then_LeavesItAndLogsAWarning` (OpenIddict; the Duende seeder has the same code and no test project).
- [ ] AC-41: (R3-W1) Given a Mango.Web Logout POST without a signed-in user, when it comes from another site (or carries neither `Sec-Fetch-Site` nor `Origin`), then it gets 400 and no cookie is deleted; from Mango.Web's own page it signs out.
- [x] AC-42: (R3, R4) Given `ToolAuthorization:EnabledWriteTools` is configured, then only the configured tools are enabled; given it is not, the defaults are. Given grounding with "09:05", "03", "22:30" or "9:00", then "5%", "3%", "30%" and "9%" are not grounded.
  - Evidence: xUnit `Bind_When_EnabledWriteToolsIsConfigured_Then_OnlyTheConfiguredToolsAreEnabled`, `Bind_When_EnabledWriteToolsIsNotConfigured_Then_TheDefaultsAreEnabled`, `Check_When_PercentageMatchesOnlyAZeroPaddedNumber_Then_ReportsUngroundedPercentage`, `Check_When_PercentageMatchesOnlyPartOfATime_Then_ReportsUngroundedPercentage`.
- [x] AC-43: (R3-B1) Given transient handler failures, then no retry starts or waits past `EventBus:HandlerRetryBudget`.
  - Evidence: xUnit `OnMessageReceived_When_TheNextRetryWouldStartPastTheBudget_Then_DeadLettersWithoutWaitingForIt`.

## Non-functional
- [ ] Security: no new unauthenticated surface; no secret, card data or personal data added to logs.
- [x] Build: no new compiler warnings in changed files; `dotnet test MangoAspire.sln` passes.
  - Evidence: `dotnet build MangoAspire.sln` -> `152 Warning(s)`, `0 Error(s)` (baseline `276a1ea`: 154); the per-file warning counts differ only in `Identity.API/MainModule/Account/AccountController.cs` CS8604, 18 -> 14. The full run: 1,222 passed, 0 failed.

## Out of scope (reminder)
- B1 (exact stock shown to shoppers) and the other items under `spec.md` → Scope → Out.
