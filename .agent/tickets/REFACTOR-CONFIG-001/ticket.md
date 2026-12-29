---
id: REFACTOR-CONFIG-001
kind: refactor
status: completed
priority: normal
createdUtc: 2026-12-06T09:00:00Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-06T11:22:52Z
tags: [config, options, cancellation, eventbus, aspire, migrations]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REFACTOR-CONFIG-001 — Validate configuration at startup and pass the cancellation token through

## Plan
*Approved by the user before Step 2 starts.* Source: backlog section 21 in
`docs/audits/2026-12-05-security-tech-debt-backlog.md` (partly done by REL-OUTBOX-001, #52). The
backlog's "Follow-ups found while fixing" table has no row for this id. Spec:
`specs/config-validation-and-tokens/` — it holds the re-confirmed evidence (file:line on
`df3db7e`), the scope, the required-settings table and the ACs; this plan does not repeat them.

### Motivation
- A missing or malformed setting fails late: `EventBusOptions`, `StreamConsumerOptions`,
  `ServiceUrlsOptions`, `AIAgentConfiguration` and both `SeedUsersOptions` use `Configure<T>`, and
  several are also read raw at registration. A blank `AIAgent:ModelId` already stops ChatAgent, but
  with Semantic Kernel's `ArgumentException (Parameter 'deploymentName')` from inside registration.
- Event handlers cannot be cancelled: `IIntegrationEventHandler.HandleAsync` takes no token, so
  nothing below it (mediator, saga orchestrator, repositories, EF Core) gets one; about 35 EF calls
  pass none.
- Duplication: resource names written twice (AppHost and service), seven copies of
  `MigrateDatabaseAsync`, ten raw `OpenIddict:Clients:*` keys in `DbInitializer`.

### Before / after
| Area | Before | After |
|---|---|---|
| Options | `Configure<T>`; raw `.Get<T>()` at registration | `AddOptions<T>()` + bind + `ValidateDataAnnotations()` (+ `[ValidateObjectMembers]`) + `ValidateOnStart()`; consumers read `IOptions<T>` |
| ServiceUrls | read raw in `AddMangoJwtAuthentication`, ShoppingCart, ChatAgent | one `AddServiceUrlsOptions(configuration)` in `Mango.Infrastructure`; JWT authority and Refit base addresses from `IOptions<ServiceUrlsOptions>` |
| Seed users | `Configure<SeedUsersOptions>` ×2 + `SeedUserOptions.Validate` | one `AddSeedUsersOptions(configuration)`; `SeedUsersOptions` validates both accounts (`IValidatableObject`, messages name the exact key) and replaces `Validate` |
| OpenIddict clients | `configuration["OpenIddict:Clients:…"]` ×10 | `OpenIddictClientsOptions` (`OpenIdentity.App/Models/`), validated; new `tests/Services/OpenIdentity.App.Tests` |
| Resource names | literals in `AppHost.cs` and services | `Mango.Core.Hosting.ResourceNames`; AppHost references `Mango.Core` with `IsAspireProjectResource="false"` |
| Migration | 7 copies + 2 inline | `MigrateDatabaseAsync<TDbContext>()` in `Mango.Infrastructure` (runs `IAsyncStartupValidator` first; no token, since nothing can cancel before `Run`); per-service `MigrateDatabaseAsync()` delegates, so `Program.cs` is unchanged |
| Event handlers | `HandleAsync(event)` | `HandleAsync(event, CancellationToken)`; both consumers pass their stopping token and leave an in-flight message for redelivery on shutdown |
| Saga | no tokens | `ICheckoutSagaOrchestrator`, `ISagaRepository` take a token on every method |
| HTTP routes, Refit | 2 of 13 route files bind a token; Refit methods mostly take none | every route binds the request token and passes it on (the checkout uses `CancellationToken.None`, D12); every Refit method takes the caller's token |

### Risk and rollback
- **A required value missing in some environment stops that service.** Checked: every required value
  is supplied by the dev stack (spec → Constraints). The lead's e2e is the confirmation (AC-20).
- **Shutdown could dead-letter in-flight messages** once handlers are cancellable. Mitigated by OQ-3:
  `OperationCanceledException` while stopping skips ack, dead-letter and checkpoint.
- **ChatAgent history desync** if the assistant's answer save is cancelled after it entered the
  cached history: saved with `CancellationToken.None` on purpose (AC-19).
- **Merge conflicts with REFACTOR-VSA-001** (parallel): it owns `Program.cs`, renames Orders'
  `Intergrations/`, folds Orders' `TransactionBehavior`, deletes `EventBus.ServiceBus`, edits
  Identity.API. This branch edits handlers in place, never touches `Program.cs`, and gives
  `EventBus.ServiceBus` only the mechanical signature fix. Integration step (Step 5) resolves them.
- **Rollback:** revert the branch's commits; no schema change, no migration, no data change, and every
  resource name value is unchanged.

### Steps
1. Baseline: build `origin/master` and save the warning list (done: 106 warnings, 903 tests passing).
2. `ResourceNames` + AppHost reference; replace literals in the AppHost and the services' extensions.
3. Options validation per the spec's table, with tests that build a host and assert the
   `OptionsValidationException` message; deferred reads instead of raw `.Get<T>()`.
4. Typed OpenIddict client options; new OpenIdentity test project.
5. Shared `MigrateDatabaseAsync<TDbContext>()`; per-service delegation; identity providers.
6. Token: interface, consumers (+ shutdown handling), every handler, orchestrator and repository,
   `ProcessedMessageRepository`, EF calls, ChatAgent history and plugin; `EventBus.ServiceBus`
   mechanical fix; every Minimal API route and Refit call (lead's change); tests and Moq setups.
7. Verify (build vs baseline, test, format, harness `-Check`); docs and memory.
8. After the lead says REFACTOR-VSA-001 is final: merge it, replace the `"eventbus"` literal wherever
   its `AddRabbitMQEventBus` calls now live, re-verify, push.

### Verification
`dotnet build MangoAspire.sln` warning list compared with the baseline; `dotnet test MangoAspire.sln`;
`dotnet format --verify-no-changes MangoAspire.sln`;
`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`; the
static `git grep` checks in the spec's test plan; the lead's e2e for AC-20.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Write `specs/config-validation-and-tokens/` (spec, ACs, test plan, open questions) and link it under Links → Docs
  - [x] Define motivation and the before/after shape
  - [x] Identify risk and rollback strategy
  - [x] Write the plan above
  - [x] Answer every open question with `analyze-open-questions` (lead pre-authorised the choices)
  - [x] ~~Set `activeTicketId` in `.agent/state/current.json`~~ — skipped: three parallel tickets would conflict on it (lead's instruction)
  - [x] Plan approved by the user — approved by the lead under the user's 2026-12-06 instruction to orchestrate these tickets end to end (with three changes: HTTP routes and outbound Refit calls in scope; `AIAgent` keys required only with evidence; nested validation proven by test)
- [x] **Step 2 — Execute**
  - [x] Baseline build and test on `origin/master` `df3db7e` (106 warnings, 903 tests passed)
  - [x] Shared resource names (`ResourceNames`, AppHost reference, literals replaced) — `d3369da`
  - [x] Validated options: event bus and stream, service URLs, AIAgent, seed users — `1fb4461`
  - [x] Typed OpenIddict client options and `OpenIdentity.App.Tests` — `1fb4461`, `d734bc1`
  - [x] Shared `MigrateDatabaseAsync<TDbContext>()` with startup validation first — `1fb4461`
  - [x] Cancellation token: event-bus interface and consumers (shutdown handling) — `06691d9`
  - [x] Cancellation token: handlers, orchestrator, repositories, EF calls, ChatAgent — `06691d9`, `e9bee9b`
  - [x] Cancellation token: every Minimal API route, Refit and outbound HTTP calls (lead's change) — `e9bee9b`, `b3c9ee2`
  - [x] Tests and Moq setups updated; new tests for every AC — 903 → 1,015 before the merge
- [x] **Step 3 — Verification**
  - [x] Build/tests green with behavior unchanged — merged `df641d9`: `dotnet test MangoAspire.sln` 1,031 passed, 0 failed
  - [x] Zero compiler warnings (fix-warnings) — no new warning: `--no-incremental` build `106 Warning(s)`, same set as the baseline
  - [x] `dotnet format --verify-no-changes` clean on every changed file (`--include`); `sync-agent-harness.ps1 -Check` → `harness check: OK`. The whole-solution verify still fails on 18 untouched files, as on master
  - [x] `dotnet test` without user secrets (`DOTNET_ENVIRONMENT=Testing`, `ASPNETCORE_ENVIRONMENT=Testing`) (AC-25) — exit 0, all passed
  - [x] ACs ticked with evidence; `lead e2e` ones left open — AC-20 ticked from the lead e2e at `6eb6958`
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if the refactor changes documented structure — `docs/EVENT_BUS.md`, `docs/ARCHITECTURE.md`, `docs/CHAT_AGENT_RAG.md`, `docs/api/endpoints.md`, `docs/CDC.md`, `docs/CHECKOUT_SAGA.md`
  - [x] Conventional commit created — see Links
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` — `architecture.md`, `stack.md`, `domains/identity.md`, `ops/delegation.md`, `index.md`
- [x] **Step 5 — Integration with REFACTOR-VSA-001 (after the lead says it is final)**
  - [x] `git merge origin/refactor/REFACTOR-VSA-001-cleanup-and-rules` (`2e4d84f`); resolve conflicts — merge `df641d9`
  - [x] Replace the `"eventbus"` literal in the moved `AddRabbitMQEventBus` calls with `ResourceNames.EventBus` (AC-12) — the seven `IntegrationEventsExtensions`
  - [x] Re-run every verification step; push

## Links
- Branch: `refactor/REFACTOR-CONFIG-001-config-and-tokens`
- Commits: `87392a3` spec, `5e24317` spec approved, `d3369da` resource names, `1fb4461` options + shared migration, `06691d9` handler tokens, `e9bee9b` ChatAgent/Refit tokens, `b3c9ee2` route tokens, `d734bc1` test-project pruning, `4c7a544` base-address tests, `df641d9` merge of REFACTOR-VSA-001, then the docs/memory commit
- PRs: #74 (squash merge `43d15ca`)
- Files: `src/EventBus/Abstractions/IIntegrationEventHandler.cs`; `src/EventBus.RabbitMQ/` (`RabbitMqDependencyInjectionExtensions.cs`, `EventBusOptions.cs`, `StreamSubscriptionInfo.cs`, `RabbitMQEventBus.cs`, `RabbitMqStreamConsumer.cs`); `src/Shared/Mango.Core/Options/`; `src/Shared/Mango.Infrastructure/Extensions/`, `ProcessedMessages/`; `src/Mango.AppHost/`; every service's `IntegrationHandlers/` and `Extensions/`; `Mango.Orchestrators/Sagas/`, `Repositories/`; `ChatAgent.App/Configurations/AIAgentConfiguration.cs`, `Services/ChatHistory*.cs`, `Services/AgentService.cs`, `Plugins/ProductsPlugin.cs`; `Products.API/Features/Products/{DeleteProduct,GetProductById,CreateProduct}.cs`; `OpenIdentity.App/Data/DbInitializer.cs`
- Docs: `specs/config-validation-and-tokens/`; `docs/EVENT_BUS.md`, `docs/ARCHITECTURE.md`, `docs/CHAT_AGENT_RAG.md`, `docs/api/endpoints.md`, `docs/CDC.md`, `docs/CHECKOUT_SAGA.md`
- Memory: `.agent/memory/architecture.md`, `.agent/memory/stack.md`, `.agent/memory/domains/identity.md`, `.agent/memory/ops/delegation.md`

## Decisions
- **D1 — Constants live in `Mango.Core` (`Mango.Core.Hosting.ResourceNames`).** Every service already
  references it (through `Mango.Infrastructure`), and it is light (FluentValidation, Mediator); the
  AppHost references it with `IsAspireProjectResource="false"`. A new project would add a project for
  one file.
- **D2 — `Bind(configuration.GetSection(…))` where the registration method receives `IConfiguration`,
  `BindConfiguration(…)` where it does not.** `AddMangoJwtAuthentication`, ChatAgent's `AddServices`
  and the identity registrations take `IConfiguration`, and their unit tests build a provider without
  registering one; `BindConfiguration` would resolve `IConfiguration` from DI and fail there. Same
  validation either way.
- **D3 — Required settings: OQ-1 option B** (spec table). ChatAgent requires `ApiUrl` (absolute
  `http`/`https`), `ApiKey` and `ModelId`; no reachability check.
- **D4 — Startup validation also runs at the start of the shared `MigrateDatabaseAsync`**
  (`IAsyncStartupValidator.ValidateAsync`; the sync `IStartupValidator` is obsolete in .NET 11,
  SYSLIB0066). Every `Program.cs` migrates before `app.Run()`, so without this a bad setting would
  migrate and seed first and only fail at `StartAsync`. The host validates again at start (cached).
- **D5 — Token scope: OQ-2 as amended by the lead (option B).** Event bus → handlers →
  mediator/orchestrator/repositories/outbox → EF; every EF call; every Minimal API route in
  `src/Services`; every Refit method and ChatAgent's web-search `HttpClient` call. Mango.Web stays out.
- **D6 — Shutdown: OQ-3 option A.** A handler cancelled because the consumer is stopping leaves its
  message unacknowledged (queue) or its offset unadvanced (stream).
- **D7 — New token parameters have no default value** on `IIntegrationEventHandler`,
  `ICheckoutSagaOrchestrator`, `ISagaRepository`, `IChatHistoryRepository` and
  `IChatHistoryMemoryStorage`, so the compiler finds every call site (evidence for "every async
  path"). `ISagaRepository.FindStuckAsync` keeps its existing default.
- **D8 — ChatAgent's assistant answer is saved with `CancellationToken.None`.** It is already in the
  cached history; cancelling the save would desync the cache from the database.
- **D9 — Migration name kept (OQ-4)**; seed data in migrations out of scope (needs a data migration).
- **D10 — Mango.Web unchanged.** Legacy, retirement undecided; it binds `ServiceUrlsOptions` with
  `Configure<T>`, so the new annotations do not affect it, and its `Program.cs` is REFACTOR-VSA-001's.
- **D11 — `OpenIdentity.App.Tests` is added** so AC-8 has test evidence (OpenIdentity.App had no test
  project, backlog follow-up 9). It holds only options tests; TEST-INT-001 can extend it.

- **D12 — Route writes take the request token unless a cancel could leave a change half-done outside
  their transaction.** Commands whose effects are their own database transaction (and its outbox)
  take the token: a cancel rolls back. Exceptions, which pass `CancellationToken.None`:
  - `POST /api/carts/checkout`: `CheckoutHandler` counts the coupon use in Coupons.API
    (`RedeemCouponAsync`) before its own commit; a cancel in between leaves a use counted for a cart
    that never checked out (backlog follow-up 20 is the same leak from another cause). Running to the
    end is today's behaviour.
  - OpenIdentity `DELETE /api/roles/{name}` is not an exception but has nothing to cancel:
    `RoleManager` takes no token. Its cache invalidation, a separate step after the delete, passes
    `CancellationToken.None` so a disconnect cannot leave cached profiles listing the deleted role.
    `GET /api/roles` now binds the token and reads with `ToListAsync` (code review).
  - Routes that only read, and the other writes (Products, Coupons admin, coupon redemption, cart
    upsert/remove/coupon, CDC snapshot signal, OpenIddict client and scope create/delete), take the
    token.
- **D13 — `GlobalExceptionHandler` is unchanged.** ASP.NET Core's `ExceptionHandlerMiddleware`
  already answers an `OperationCanceledException` on an aborted request with 499 and never calls the
  registered `IExceptionHandler` (checked on .NET 11 with a scratch pipeline); a unit test pins it.
- **D14 — Outbound writes from ChatAgent's plugins take the turn's token.** Each is one HTTP call to
  another service, atomic on that side; a cancel leaves either the whole change or none, the same as a
  turn timeout today.
- **D15 — `AIAgent:ApiKey` stays required** (lead's condition): ChatAgent has no keyless path; it
  always builds `new ApiKeyCredential(apiKey)`, which throws on `""`, and `?? throw` on an absent key
  at registration. Evidence table in the spec.

- **D16 — `ValidateDataAnnotations` everywhere, with a package only where needed.** Services get
  `Microsoft.Extensions.Options.DataAnnotations` from the ASP.NET Core shared framework; the plain
  library EventBus.RabbitMQ references it (central version 11.0.0). `Microsoft.Extensions.Options`
  needed no package (NU1510 when referenced). TimeSpan ranges use an internal
  `PositiveTimeSpanAttribute` (invariant-culture limits); URLs use `AbsoluteHttpUrlAttribute`
  (`Mango.Core.Options`), which also rejects a blank value.
- **D17 — Docs and memory after the merge.** Written after merging REFACTOR-VSA-001 so they describe
  `AddIntegrationEvents()` and the renamed Orders folder, and to avoid conflicts in the docs both
  branches touch.

- **D18 — Design-time factories keep `ResourceNames.Databases.*`** with a comment: `dotnet ef`
  never connects while adding a migration, so the value is only a placeholder, and the name reads
  better than reverting to six literals (the orchestrator's said `productdb` by copy-paste).
- **D19 — Migrations and seeding pass `CancellationToken.None`** (code review): they run before `Run`,
  and `ApplicationStopping` only fires once the host has started, so it could never cancel them.
- **D20 — Seed-user messages name the exact key** (code review): `SeedUsersOptions` implements
  `IValidatableObject`, because the shared `SeedUserOptions` type cannot know whether it is the
  `Admin` or the `Customer` account. The nested-recursion proof stays with the OpenIddict clients.
- **Noted, left as is (lead):** the AppHost's reference to `Mango.Core` brings `FluentValidation.dll`
  and `Mediator.dll` into the AppHost output. Harmless.

## Gotchas
- A blank `AIAgent:ModelId` throws inside `AddAzureOpenAIChatCompletion` at registration (Semantic
  Kernel 1.78), before any `ValidateOnStart` can run; registration must skip the model when it is
  blank so the validator reports it.
- `ValidateDataAnnotations` validates nested objects only when the property carries
  `[ValidateObjectMembers]` (checked on .NET 11; pinned by the SeedUsers and OpenIddict tests).
- A config key present with a null value (`["Key"] = null` in an in-memory source, `"Key": null` in
  JSON) binds as null over the property's default; tests that mean "absent" must leave the key out.
- Moq `Callback<T>` with fewer parameters than the method throws at setup; every saga-repository
  callback needed `<CheckoutSagaState, CancellationToken>` once the token became required.
- The session scratchpad is shared by sibling agents: the first baseline log was overwritten; this
  ticket's later files live under `scratchpad/agentB/`.
- `dotnet format --verify-no-changes MangoAspire.sln` fails on master (18 untouched files); verify a
  change with `--include`.

## Open Questions
None open: OQ-1 … OQ-4 in `specs/config-validation-and-tokens/open-questions.md` are decided (OQ-2
amended by the lead at plan approval: routes and outbound calls in scope).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-06
- Agent B of three parallel agents (siblings: REFACTOR-VSA-001, SPA-DEBT-001), worktree branch
  `refactor/REFACTOR-CONFIG-001-config-and-tokens` from `origin/master` `df3db7e`.
- Baseline on `df3db7e`: `dotnet build MangoAspire.sln` → `106 Warning(s)`, `0 Error(s)`;
  `dotnet test MangoAspire.sln --no-build` → 903 passed, 0 failed (9 projects).
- Verified with scratch programs: Semantic Kernel 1.78 throws on a blank deployment name at
  registration; `[ValidateObjectMembers]` works with `ValidateDataAnnotations`;
  `IAsyncStartupValidator.ValidateAsync(CancellationToken)` is what `Host.StartAsync` calls, and the
  failure message is `DataAnnotation validation failed for '<Type>' members: '<Member>' with the
  error: '<ErrorMessage>'.`
- Dev-machine config checked by key name only (no values read out): ChatAgent user secrets set
  `AIAgent:ApiUrl` (an `https` URL), `ApiKey`, `ModelId`.
- Step 1 written; stopped for the lead's approval.
- Lead approved with three changes (routes and Refit in scope, AC-21 … AC-25 appended; `AIAgent`
  keys only with evidence; nested validation by test). Verified: `new ApiKeyCredential("")` and
  `new Uri("")` throw (Azure.AI.OpenAI 2.9.0-beta.1); ASP.NET Core answers an aborted request's
  `OperationCanceledException` with 499 without calling `IExceptionHandler`.
- Implemented Steps 2–4: options validation, resource names, shared migration, tokens through the
  event bus, handlers, saga, EF, ChatAgent, Refit and every route. 903 → 1,015 tests before the merge.
- Merged REFACTOR-VSA-001 `2e4d84f` (`df641d9`): took its deletion of `EventBus.ServiceBus`; kept its
  `RemoveCoupon` `UserId` from `ICurrentUserContext` and added the request token in `CartEndpoints`;
  Orders' handlers carried their tokens into `IntegrationHandlers/`; the seven new
  `IntegrationEventsExtensions` now use `ResourceNames.EventBus`. After the merge: 1,031 tests pass,
  106 warnings (same set), grep ACs re-run clean. Status back to `awaiting_approval` for lead review
  and e2e (AC-20).
- Code review (lead: approve, minor fixes): migration and seeding tokens → `CancellationToken.None`;
  seed-user messages name the exact key; `TxBehavior` uses the execution strategy's token overload
  (+ test); `GET /api/roles` async with the token; two more stream consumer tests (own timeout is
  retried then dead-lettered; a stop during the retry delay does not dead-letter); the plugin token
  tests go through Semantic Kernel; nits (D12/AC-22 wording, stale paths, stricter OpenIddict
  validation documented, design-time comment D18, test tidy-ups, event-bus options tests moved to
  EventBus.RabbitMQ.Tests with a `Microsoft.Extensions.Hosting` test reference).
- Lead e2e at `6eb6958` (AppHost from this worktree): Duende 63/64 and OpenIddict 63/64 (authority
  `https://localhost:7101`); the one failure is master's `coupon-limits.spec.ts:57` 403 (fixed in
  `fix/e2e-coupon-limits-admin-stock`; with that fix applied temporarily it passed here, covering the
  payment-failure saga path). All services stayed up under the start-up validation; RabbitMQ `.dlx`
  counts unchanged across the run (the 21 messages there are old ones on the shared volume). AC-20
  ticked; status stays `awaiting_approval`.

### 2026-12-29
- #74 merged on 2026-12-06 as `43d15ca`. Ticket completed, spec shipped. The whole-solution format item stays unticked:
  `dotnet format --verify-no-changes MangoAspire.sln` still exits 2, on 16 files, none of them changed by #74.
