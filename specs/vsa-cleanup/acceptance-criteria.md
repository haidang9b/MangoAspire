# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given the repository, when it is searched for Azure Service Bus, then `src/EventBus.ServiceBus` exists neither on disk nor in `MangoAspire.sln`, and `git grep -n ServiceBus -- src Directory.Packages.props MangoAspire.sln` finds nothing (no package version, no AppHost package reference, no commented-out code).
- [ ] AC-2: Given the repository, when it is searched, then `TestUsers.cs`, `CheckoutHeaderDto.cs` and `CheckOutCartRequestDto.cs` are gone and `git grep -n -w -e TestUsers -e CheckoutHeaderDto -e CheckOutCartRequestDto -- src tests` finds nothing.
- [ ] AC-3: Given `.gitignore`, when a path under `.claude/worktrees/` is checked, then `git check-ignore` reports it ignored.
- [ ] AC-4: Given Identity.API and OpenIdentity.App, when their views are searched, then no view references `~/lib/`, neither app tracks a `wwwroot/lib` file, and the never-rendered `_ValidationScriptsPartial.cshtml` is gone from both (OQ-1).
- [ ] AC-5: Given Mango.Web, when its layout and validation partial are read, then jQuery 3.7.1, jquery-validation 1.22.1 and jquery-validation-unobtrusive 4.0.0 load from `cdn.jsdelivr.net` with a `sha384` `integrity` attribute that matches the served file and `crossorigin="anonymous"`, and Mango.Web tracks no `wwwroot/lib` file (OQ-1).
- [ ] AC-6: Given the running stack under each identity provider (Duende and OpenIddict), when the existing e2e suite signs in through the login page and the new `identity-pages.spec.ts` opens the login and register pages in an empty, signed-out browser context, then sign-in succeeds as on master, both forms show their fields, and no request to the identity provider's own origin fails (4xx, 5xx or `requestfailed`); off-origin requests are ignored and nothing is submitted (OQ-1).
- [ ] AC-7: Given each of the seven services that consume integration events (ChatAgent, Coupons, Orchestrators, Orders, Payments, Products, ShoppingCart), when its `Program.cs` is read, then it is at most 15 lines, has no commented-out code, and calls `AddIntegrationEvents()` from a new `Extensions/IntegrationEventsExtensions.cs` instead of subscribing inline.
- [ ] AC-8: Given `AddIntegrationEvents()` in each of those services, when it registers on a host builder, then it subscribes exactly the same event types to the same exchanges and streams, with the same handlers, as `Program.cs` did on master.
- [ ] AC-9: Given an admin, when `DELETE /api/products/00000000-0000-0000-0000-000000000000` is sent, then validation rejects it with a 400 before the handler runs; a delete with a real id behaves as on master.
- [ ] AC-10: Given `DELETE /api/carts/coupon`, when the caller's token carries no user id, then validation rejects it with a 400 and no cart changes; with a user id the coupon is cleared as on master (OQ-2).
- [ ] AC-11: Given `CancelOrder`, `CompleteOrder`, `ProcessPayment` and `ReserveProductStock`, when their failure paths run, then they behave as on master (failure result, failure event where one was enqueued), and each handler and `.agent/memory/architecture.md` state why it returns rather than throws.
- [ ] AC-12: Given Orders.API, when its services are registered, then the pipeline is `LoggingBehavior`, `ValidationBehavior`, `TxBehavior`, `IdentifiedBehavior`, `Behaviours/TransactionBehavior.cs` is gone, and an Orders command still logs no request body and starts a retried attempt with a clean change tracker.
- [ ] AC-13: Given the repository, when `git grep -n Intergration -- src tests` runs, then it finds nothing and Orders' integration handlers live in `Integrations/Handlers` under namespace `Orders.API.Integrations.Handlers`.
- [ ] AC-14: Given Identity.API's `AccountController` and `ExternalController`, when searched, then neither contains `throw new Exception(`, `.GetAwaiter().GetResult()`, `.Result;` or `.Wait()`; an invalid return URL throws `ArgumentException` and an impossible state `InvalidOperationException`.
- [ ] AC-15: Given `.agent/memory/architecture.md`, when read, then it names `src/Shared/Mango.ServiceDefaults/`, lists `Mango.Orchestrators.Tests`, no longer lists `EventBus.ServiceBus`, and documents `ChatHistoryRepository`, `ProcessedMessageRepository` and the saga-step failure results as deliberate exceptions; `.claude/rules/backend.md` points at that list.

## Non-functional
- [ ] Build: `dotnet build MangoAspire.sln --no-incremental` reports no warning that the `df3db7e` baseline (106) lacks, compared by file and warning code.
- [ ] Tests and format: `dotnet test MangoAspire.sln` passes; `dotnet format --verify-no-changes MangoAspire.sln` and `sync-agent-harness.ps1 -Check` report nothing.
- [ ] Security: no new unauthenticated surface; every CDN script carries SRI; no loaded library version has an OSV advisory.

## Out of scope (reminder)
- Deleting Mango.Web or Identity.API; changing Identity.API's CSP; adding `signin-redirect.js`.
- REFACTOR-CONFIG-001 work: constants, options validation, CancellationTokens, a shared `MigrateDatabaseAsync`.
- Editing `ChatHistoryRepository.cs`.
