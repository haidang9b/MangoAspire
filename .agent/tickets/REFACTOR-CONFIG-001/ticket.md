---
id: REFACTOR-CONFIG-001
kind: refactor
status: awaiting_approval
priority: normal
createdUtc: 2026-12-06T09:00:00Z
updatedUtc: 2026-12-06T11:30:00Z
completedUtc: null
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
| Seed users | `Configure<SeedUsersOptions>` ×2 + `SeedUserOptions.Validate` | one `AddSeedUsersOptions(configuration)`; annotations replace `Validate` |
| OpenIddict clients | `configuration["OpenIddict:Clients:…"]` ×10 | `OpenIddictClientsOptions` (`OpenIdentity.App/Configurations/`), validated; new `tests/Services/OpenIdentity.App.Tests` |
| Resource names | literals in `AppHost.cs` and services | `Mango.Core.Hosting.ResourceNames`; AppHost references `Mango.Core` with `IsAspireProjectResource="false"` |
| Migration | 7 copies + 2 inline | `MigrateDatabaseAsync<TDbContext>()` in `Mango.Infrastructure` (runs `IAsyncStartupValidator` first, passes `ApplicationStopping`); per-service `MigrateDatabaseAsync()` delegates, so `Program.cs` is unchanged |
| Event handlers | `HandleAsync(event)` | `HandleAsync(event, CancellationToken)`; both consumers pass their stopping token and leave an in-flight message for redelivery on shutdown |
| Saga | no tokens | `ICheckoutSagaOrchestrator`, `ISagaRepository` take a token on every method |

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
   mechanical fix; tests and Moq setups.
7. Verify (build vs baseline, test, format, harness `-Check`); docs and memory.
8. After the lead says REFACTOR-VSA-001 is final: merge it, replace the `"eventbus"` literal wherever
   its `AddRabbitMQEventBus` calls now live, re-verify, push.

### Verification
`dotnet build MangoAspire.sln` warning list compared with the baseline; `dotnet test MangoAspire.sln`;
`dotnet format --verify-no-changes MangoAspire.sln`;
`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`; the
static `git grep` checks in the spec's test plan; the lead's e2e for AC-20.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [x] Write `specs/config-validation-and-tokens/` (spec, ACs, test plan, open questions) and link it under Links → Docs
  - [x] Define motivation and the before/after shape
  - [x] Identify risk and rollback strategy
  - [x] Write the plan above
  - [x] Answer every open question with `analyze-open-questions` (lead pre-authorised the choices)
  - [x] ~~Set `activeTicketId` in `.agent/state/current.json`~~ — skipped: three parallel tickets would conflict on it (lead's instruction)
  - [ ] Plan approved by the user
- [ ] **Step 2 — Execute**
  - [x] Baseline build and test on `origin/master` `df3db7e` (106 warnings, 903 tests passed)
  - [ ] Shared resource names (`ResourceNames`, AppHost reference, literals replaced)
  - [ ] Validated options: event bus and stream, service URLs, AIAgent, seed users
  - [ ] Typed OpenIddict client options and `OpenIdentity.App.Tests`
  - [ ] Shared `MigrateDatabaseAsync<TDbContext>()` with startup validation first
  - [ ] Cancellation token: event-bus interface and consumers (shutdown handling)
  - [ ] Cancellation token: handlers, orchestrator, repositories, EF calls, ChatAgent
  - [ ] Tests and Moq setups updated; new tests for every AC
- [ ] **Step 3 — Verification**
  - [ ] Build/tests green with behavior unchanged
  - [ ] Zero compiler warnings (fix-warnings) — no new warning against the 106 baseline
  - [ ] `dotnet format --verify-no-changes` clean; `sync-agent-harness.ps1 -Check` clean
  - [ ] ACs ticked with evidence; `lead e2e` ones left open
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`, if the refactor changes documented structure
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`
- [ ] **Step 5 — Integration with REFACTOR-VSA-001 (after the lead says it is final)**
  - [ ] `git merge origin/refactor/REFACTOR-VSA-001-cleanup-and-rules`; resolve conflicts
  - [ ] Replace the `"eventbus"` literal in the moved `AddRabbitMQEventBus` calls with `ResourceNames.EventBus` (AC-12)
  - [ ] Re-run every verification step; push

## Links
- Branch: `refactor/REFACTOR-CONFIG-001-config-and-tokens`
- Commits:
- PRs:
- Files: `src/EventBus/Abstractions/IIntegrationEventHandler.cs`; `src/EventBus.RabbitMQ/` (`RabbitMqDependencyInjectionExtensions.cs`, `EventBusOptions.cs`, `StreamSubscriptionInfo.cs`, `RabbitMQEventBus.cs`, `RabbitMqStreamConsumer.cs`); `src/Shared/Mango.Core/Options/`; `src/Shared/Mango.Infrastructure/Extensions/`, `ProcessedMessages/`; `src/Mango.AppHost/`; every service's `IntegrationHandlers/` (Orders: `Intergrations/Handlers/`) and `Extensions/`; `Mango.Orchestrators/Sagas/`, `Repositories/`; `ChatAgent.App/Configurations/AIAgentConfiguration.cs`, `Services/ChatHistory*.cs`, `Services/AgentService.cs`, `Plugins/ProductsPlugin.cs`; `Products.API/Features/Products/{DeleteProduct,GetProductById,CreateProduct}.cs`; `OpenIdentity.App/Data/DbInitializer.cs`
- Docs: `specs/config-validation-and-tokens/`
- Memory:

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
- **D5 — Token scope: OQ-2 option A.** Event bus → handlers → mediator/orchestrator/repositories/
  outbox → EF, and every EF call. HTTP route tokens and outbound HTTP calls are a follow-up.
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

## Gotchas
- A blank `AIAgent:ModelId` throws inside `AddAzureOpenAIChatCompletion` at registration (Semantic
  Kernel 1.78), before any `ValidateOnStart` can run; registration must skip the model when it is
  blank so the validator reports it.
- `ValidateDataAnnotations` validates nested objects only when the property carries
  `[ValidateObjectMembers]` (checked on .NET 11).

## Open Questions
None open: OQ-1 … OQ-4 in `specs/config-validation-and-tokens/open-questions.md` are decided (lead
pre-authorised). Follow-ups to record at the end: HTTP route tokens with `GlobalExceptionHandler`
handling of aborted requests; tokens on ChatAgent's outbound HTTP plugin calls.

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
