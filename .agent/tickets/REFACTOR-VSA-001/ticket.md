---
id: REFACTOR-VSA-001
kind: refactor
status: awaiting_approval
priority: low
createdUtc: 2026-12-06T09:32:58Z
updatedUtc: 2026-12-06T10:43:05Z
completedUtc: null
tags: [cleanup, vertical-slice, eventbus, validators, orders, identity, mango-web, static-assets]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REFACTOR-VSA-001 — Remove dead code and bring services back in line with the project rules

## Plan
*Approved by the user before Step 2 starts.* Approved by the lead on 2026-12-06 under the user's
instruction to orchestrate these tickets end to end, with OQ-1 and OQ-2 as decided.

**Absorbs CHORE-CLEANUP-001.** The user asked on 2026-12-06 to combine CHORE-CLEANUP-001 into this
ticket, so both backlog sections are done here as one ticket. Spec: `specs/vsa-cleanup/`.

Backlog source: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, sections "19.
CHORE-CLEANUP-001" and "20. REFACTOR-VSA-001" (both P3), plus follow-up row 17 (the two unused
checkout DTOs SEC-PCI-001 left for CHORE-CLEANUP-001). Evidence re-confirmed on `origin/master` at
`df3db7e`; see the spec's Problem section for each item with its file and line.

**Parallel run (lead brief).** Agent A of three. Siblings: B = REFACTOR-CONFIG-001 (options
validated on start, shared resource-name constants, CancellationToken through the event bus and EF
calls, shared `MigrateDatabaseAsync`), C = SPA-DEBT-001 (`src/UI/mango-ui` only). Not touched here:
any `WebApplicationExtensions.cs`, options and `Configure<T>` registrations, CancellationToken
parameters, the resource-name strings in `AppHost.cs` (only its commented-out ServiceBus block is
deleted), and `ChatHistoryRepository.cs` (documented, not edited).

### Motivation
- Dead code costs reading time and keeps unused Azure Service Bus packages in the restore graph and
  the NuGet audit.
- Three vendored copies of 2017–2021 front-end libraries (171 files) of which only Mango.Web's
  jQuery and jquery-validation are loaded. The loaded jquery-validation 1.17.0 has four published
  advisories (three ReDoS, one XSS; OSV: CVE-2021-21252, CVE-2021-43306, CVE-2022-31147,
  CVE-2025-3573).
- The rules in `AGENTS.md` and `.claude/rules/backend.md` (thin `Program.cs`, a validator per
  command, `DataVerificationException` instead of ad-hoc failure results, no repository layer, one
  shared transaction behaviour) no longer describe the code. Either the code follows them or the
  exception is written down, so the next agent does not "fix" a deliberate choice or copy a mistake.

### Before / after
| Area | Before (`df3db7e`) | After |
|---|---|---|
| Service Bus | `src/EventBus.ServiceBus` in the sln; 2 `PackageVersion`s; `Aspire.Hosting.Azure.ServiceBus` referenced by the AppHost; commented-out refs in 3 csproj, `AppHost.cs:70-86`, 3 `Program.cs` | Gone |
| Leftovers | `MainModule/TestUsers.cs` (+ commented refs in `AccountController`), `ShoppingCart.API/Dtos/CheckoutHeaderDto.cs`, `Mango.RestApis/Requests/CheckOutCartRequestDto.cs` | Deleted |
| `.gitignore` | `.claude/worktrees/` not ignored | Ignored |
| Front-end libraries | `wwwroot/lib` ×3 (Bootstrap 5.1.0 unused everywhere; jQuery 3.6.0, jquery-validation 1.17.0, unobtrusive 4.0.0 loaded only by Mango.Web) | Identity.API and OpenIdentity.App: `wwwroot/lib` and the never-rendered `_ValidationScriptsPartial.cshtml` deleted. Mango.Web: jsDelivr with SRI, like its Bootstrap 5.3.3 and Font Awesome: jQuery 3.7.1, jquery-validation 1.22.1, unobtrusive 4.0.0 (OQ-1) |
| `Program.cs` | 7 services subscribe inline (19–30 lines); Orchestrators also registers saga services there | `builder.AddIntegrationEvents()` in a new `Extensions/IntegrationEventsExtensions.cs` per service; Orchestrators' saga services in `AddServices`; every `Program.cs` ≤ 15 lines, no commented-out code |
| Validators | none for `DeleteProduct`, `RemoveCoupon` | `DeleteProduct.Command.Validator` (`Id` not empty); `RemoveCoupon` gets a `UserId` set by the route from `ICurrentUserContext`, validated not empty (OQ-2) |
| Ad-hoc failure results | `CancelOrder`, `CompleteOrder`, `ProcessPayment`, `ReserveProductStock` | Kept, each reached only from the bus; reason in a code comment and in `architecture.md` (Decisions) |
| Orders | own `Behaviours/TransactionBehavior.cs`; `Intergrations/` | shared `TxBehavior`; `IntegrationHandlers/` (folder and namespace, as in every other service) |
| Identity.API | 9 bare `throw new Exception` | `ArgumentException` (invalid return URL), `InvalidOperationException` (states that cannot happen); the cited `.GetAwaiter().GetResult()` was already removed by #69 |
| Memory | `architecture.md`: wrong ServiceDefaults path, lists ServiceBus, no `Mango.Orchestrators.Tests`, one exception | fixed; exceptions list adds `ChatHistoryRepository`, `ProcessedMessageRepository`, saga-step failure results; `backend.md` rule points at the list |

### Risk and rollback
- **Subscriptions lost in the move:** a handler left out of `AddIntegrationEvents()` silently stops
  consuming. Guard: one unit test per service asserting the exact (exchange or stream, event type)
  list and keyed handler registrations match master; plus the lead's checkout e2e.
- **Mango.Web without network to jsDelivr** loses jQuery (datetimepicker, chat widget, client
  validation). Its Bootstrap already has this dependency; server-side validation still runs.
  jquery-validation 1.17 → 1.22 is a minor-line upgrade with the same API.
- **Identity pages:** they load no vendored file today (checked), so deleting `wwwroot/lib` changes
  nothing the browser fetches. The lead's e2e signs in through them.
- **RemoveCoupon:** the command shape changes; only the route builds it.
- **Merge with B:** B replaces the `"eventbus"` literal and may touch `Program.cs`; this ticket moves
  those lines into the new files. Whoever merges second re-applies B's constant there. Orders'
  handlers are renamed here and get CancellationTokens in B; git's rename detection carries B's hunks.
- **Rollback:** each item is its own commit; revert the commit.

### Steps
1. ServiceBus, leftovers and `.gitignore` (deletions only).
2. Front-end libraries per OQ-1, SRI hashes computed from two CDNs that agree byte for byte.
3. `IntegrationEventsExtensions.cs` per service, thin `Program.cs`, registration tests.
4. Validators (`DeleteProduct`, `RemoveCoupon`) with tests.
5. Orders: `TxBehavior`, `IntegrationHandlers/`, tests moved to `TxBehavior`.
6. Saga-step verdict comments; Identity.API exception types.
7. Memory (`architecture.md`, `stack.md`, `checkout-saga.md`, `ui-web.md`), `backend.md` rule,
   add-feature-slice references, `/docs`.

### Verification
- Baseline on `df3db7e`: `dotnet build MangoAspire.sln --no-incremental` → 106 warnings (list
  saved by file and code). After: no new warning by file and code.
- `dotnet test MangoAspire.sln`, `dotnet format --verify-no-changes MangoAspire.sln`,
  `sync-agent-harness.ps1 -Check`.
- Grep checks for each removed item (in the ACs).
- Lead e2e: sign-in through both identity providers, checkout end to end, product delete, coupon
  apply and remove.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Re-confirm the evidence of both backlog sections on `origin/master` (`df3db7e`)
  - [x] Write `specs/vsa-cleanup/` (spec, acceptance criteria, test plan, open questions) per `analyze-requirement`
  - [x] Run each open question through `analyze-open-questions` (OQ-1, OQ-2)
  - [x] Define motivation and the before/after shape
  - [x] Identify risk and rollback strategy
  - [x] Write the plan above
  - [x] Record the baseline build warnings (106 on `df3db7e`)
  - [x] ~~Set `activeTicketId` in `.agent/state/current.json`~~ — skipped: three parallel tickets would conflict on it (lead brief)
  - [x] Plan approved by the user — approved by the lead under the user's 2026-12-06 instruction to orchestrate these tickets end to end
- [x] **Step 2 — Execute**
  - [x] Remove `EventBus.ServiceBus`, its packages and every commented-out reference
  - [x] Delete `TestUsers.cs`, `CheckoutHeaderDto.cs`, `CheckOutCartRequestDto.cs`; ignore `.claude/worktrees/`
  - [x] Front-end libraries per OQ-1 (plus Mango.Web's wrong Bootstrap bundle hash, AC-16)
  - [x] `AddIntegrationEvents()` per service, thin `Program.cs`, registration tests
  - [x] `DeleteProduct` and `RemoveCoupon` validators with tests (OQ-2)
  - [x] Orders: shared `TxBehavior`, `IntegrationHandlers/` rename
  - [x] Saga-step failure results: verdict comments
  - [x] Playwright `tests/e2e/tests/identity-pages.spec.ts` (AC-6, lead note 2), typecheck, README table
  - [x] Code-review fixes (lead, 2026-12-06): harness wording, AC-8 evidence, CancelOrder and TxBehavior comments, add-feature-slice folder name, Orders `IntegrationHandlers/`, `[FromServices]`, stale test comment, `mango-web.spec.ts` (AC-17)
  - [x] Identity.API exception types
  - [x] Memory `architecture.md` fixes and exceptions; `backend.md` rule; harness sync
- [ ] **Step 3 — Verification**
  - [x] Build/tests green with behavior unchanged — `dotnet test MangoAspire.sln`: 919 passed, 0 failed
  - [x] No new compiler warnings against the baseline (fix-warnings) — 106 before and after, identical by file and code
  - [ ] `dotnet format --verify-no-changes` and `sync-agent-harness.ps1 -Check` clean — `-Check` OK; whole-solution format reports 20 findings, all pre-existing on `origin/master` in files this branch does not touch (see Gotchas); `--include` the 43 changed `.cs` files -> exit 0
  - [x] ACs ticked with evidence; e2e-only ACs marked `lead e2e` — AC-6 and AC-17 ticked from the lead's e2e at `2e4d84f`
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if the refactor changes documented structure — `a7c53b3`
  - [x] Conventional commit created — see Commits
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` — `83b81d4`
  - [x] ~~Set `completed`~~ — skipped: left `awaiting_approval` for the lead's review and e2e (lead brief)

## Links
- Branch: `refactor/REFACTOR-VSA-001-cleanup-and-rules`
- Commits: `7231632`, `7fb45d1` (spec), `d3657df` (Service Bus), `a1821e8` (leftovers),
  `7970eab` (front-end libraries), `e2cc444`, `1c4931d` (`AddIntegrationEvents`), `40aaa26`
  (validators), `62b4097` (Orders), `8955a6d` (saga verdicts), `2f23b48` (Identity exceptions),
  `97d3037` (e2e spec), `83b81d4` (memory, rules, skill), `a7c53b3` (docs), `c1c8f85` (Bootstrap
  hash), `eaa613a` (evidence), `8848d56` (cart route test)
- PRs:
- Files: `src/EventBus.ServiceBus/`, `MangoAspire.sln`, `Directory.Packages.props`,
  `src/Mango.AppHost/AppHost.cs`, `src/Mango.AppHost/Mango.AppHost.csproj`,
  `src/Services/{Orders,Payments,ShoppingCart}.API/*.csproj`, `src/Services/*/Program.cs`,
  `src/Services/*/Extensions/IntegrationEventsExtensions.cs` (new),
  `src/Services/Products.API/Features/Products/DeleteProduct.cs`,
  `src/Services/ShoppingCart.API/Features/Carts/RemoveCoupon.cs`,
  `src/Services/ShoppingCart.API/Routes/CartEndpoints.cs`,
  `src/Services/Orders.API/Behaviours/TransactionBehavior.cs`,
  `src/Services/Orders.API/Extensions/IServiceCollectionExtensions.cs`,
  `src/Services/Orders.API/Intergrations/` → `IntegrationHandlers/`,
  `src/Services/Orders.API/Features/Orders/{CancelOrder,CompleteOrder}.cs`,
  `src/Services/Identity.API/MainModule/Account/{AccountController,ExternalController}.cs`,
  `src/Services/Identity.API/MainModule/TestUsers.cs`,
  `src/{Services/Identity.API,Services/OpenIdentity.App,UI/Mango.Web}/wwwroot/lib/`,
  `src/UI/Mango.Web/Views/Shared/{_Layout,_ValidationScriptsPartial}.cshtml`,
  `src/Services/{Identity.API,OpenIdentity.App}/Views/Shared/_ValidationScriptsPartial.cshtml`,
  `.gitignore`, tests under `tests/Services/*/Extensions/`, `Features/` and `ShoppingCart.API.Tests/Routes/`,
  `tests/e2e/tests/identity-pages.spec.ts` and `tests/e2e/tests/mango-web.spec.ts` (new),
  `tests/e2e/README.md`, `AGENTS.md`, `.claude/skills/{code-review,implement-ticket,add-feature-slice}/`
- Docs: `specs/vsa-cleanup/`; `docs/EVENT_BUS.md`, `docs/CDC.md`, `docs/CHECKOUT_SAGA.md`,
  `docs/ARCHITECTURE.md`, `docs/architecture/overview.md`, `docs/OBSERVABILITY.md`,
  `docs/PACKAGE_MANAGEMENT.md`, `README.md`, `tests/e2e/README.md`
- Memory: `.agent/memory/architecture.md`, `.agent/memory/stack.md`,
  `.agent/memory/domains/checkout-saga.md`, `.agent/memory/domains/ui-web.md`; rule
  `.claude/rules/backend.md`; skill `.claude/skills/add-feature-slice/` (SKILL.md and two
  references; wording only, evals not re-run)

## Decisions
- **One ticket, two backlog sections** (user, 2026-12-06): CHORE-CLEANUP-001 is absorbed here.
- **OQ-1 — front-end libraries:** delete the unused copies; Mango.Web loads its three remaining
  libraries from jsDelivr with SRI. Analysis in `specs/vsa-cleanup/open-questions.md`. Reason: it is
  how these apps already load Bootstrap 5.3.3 and Font Awesome, it needs no build step or new NuGet
  package (LibMan would add both, plus a network fetch in every Docker build), and it moves the
  loaded jquery-validation past its four advisories. jQuery stays on 3.x (3.7.1) because Mango.Web's
  2012 datetimepicker in `site.js` uses `$.proxy` and other 3.x APIs; 3.8.0 is three weeks old.
- **OQ-2 — `RemoveCoupon` validator:** the route sets `UserId` from `ICurrentUserContext` and the
  validator requires it, the same shape as Orders' `GetUserOrders`. Rejected: an empty validator
  (validates nothing) and a validator that injects `ICurrentUserContext` (a pattern no other
  validator uses).
- **Saga-step failure results, verdict per handler** (none is mapped to a route; all are sent only
  by an `IIntegrationEventHandler`):
  - `ReserveProductStock` — keep. `FailAsync` writes `StockReservationFailedEvent` to the outbox; a
    throw would roll it back in `TxBehavior` and dead-letter the command, so the saga would never
    hear.
  - `ProcessPayment` — keep. Declines record the payment and `PaymentFailedEvent`; the one case
    that should dead-letter (a repeat with different details) already throws
    `DataVerificationException`.
  - `CancelOrder` — keep. "Order not found" on a compensation means there is nothing to cancel;
    acknowledging is right; a throw would only dead-letter a no-op (the consumer dead-letters on the
    first exception, `RabbitMQEventBus`, and never retries).
  - `CompleteOrder` — keep. A throw would only dead-letter; the saga's timeout sweeper already logs
    the order that never completed as an error for an operator (`CheckoutSagaOrchestrator`).
- **Extension method:** `builder.AddIntegrationEvents()` on `IHostApplicationBuilder`, not
  `app.SubscribeIntegrationEvents()`: subscriptions are service registrations and must run before
  `Build()`. `IHostApplicationBuilder` lets the tests use `Host.CreateApplicationBuilder()` like
  `ConsumerHealthCheckRegistrationTests`. Each service keeps its own extension style (classic
  `this` or a C# 14 extension block).
- **Orchestrators' saga registrations go to `AddServices`, not `AddIntegrationEvents()`** (changed
  from the plan while implementing): `SagaTimeoutSweeper`, registered in `AddServices`, resolves
  `ISagaRepository` and `ICheckoutSagaOrchestrator` too, so they belong beside it.
- **ChatAgent `Program.cs`** keeps `SeedKnowledgeBaseAsync()` and `MapGroup("/api").MapChatRoutes()`
  (startup and routing; moving the route map into `UseApiPipeline` would edit B's file).
- **`TxBehavior` unchanged.** Orders' copy did the same work (ReadCommitted, execution strategy,
  cleared change tracker, joins an open transaction); it only added a `TransactionContext` log scope
  and begin/commit log lines, which the other six services never had.
- **Identity.API exception types** follow Duende's current quickstart UI: `ArgumentException` for an
  invalid return URL, `InvalidOperationException` for states that cannot happen (user missing after
  a successful sign-in, failed external cookie, no user id claim, Identity errors while
  auto-provisioning). Behaviour is unchanged: the error page.
- **Merge order** (lead, 2026-12-06): this branch merges first; REFACTOR-CONFIG-001 merges it and
  re-applies its resource-name constant in the new `IntegrationEventsExtensions.cs` files. The
  `"eventbus"` lines move here unchanged.
- **Mango.Web's Bootstrap bundle hash fixed, the identity layouts' left** (found while verifying
  SRI, appended as AC-16): the `integrity` value in all three layouts matched only the first 26
  characters of the served file's hash, so browsers refused the Bootstrap JS bundle. Mango.Web is
  where this ticket owns the CDN assets, so it is corrected there; the identity pages must not change
  in this ticket, so their copies are a follow-up.
- **`dotnet format` findings not fixed:** 20 CHARSET/FINALNEWLINE findings sit in files this branch
  does not touch (some, such as `Mango.Core/Options/OpenIdConnectOptions.cs`, are likely in
  REFACTOR-CONFIG-001's way); fixing them here would only cause merge conflicts.
- **Code review, lead decisions (2026-12-06):** Orders' handlers move to `IntegrationHandlers/`
  (namespace `Orders.API.IntegrationHandlers`) like every other service, and AC-13 is amended, not
  renumbered; Mango.Web gets e2e coverage (`mango-web.spec.ts`, new AC-17); `AGENTS.md`, the
  code-review rules and implement-ticket name `AddIntegrationEvents()` so a review does not flag
  the seven `Program.cs` as Critical. Orders' lost TransactionId log lines stay as recorded.
- **AC-6 by a read-only e2e spec** (lead, 2026-12-06): `identity-pages.spec.ts` opens the login and
  register pages signed out and checks their fields and that no request to the provider's own origin
  failed; it submits nothing, so no account is created per run.
- **ChatHistoryRepository** (lead decision): kept and documented as a deliberate exception; its code
  is not edited (B adds CancellationTokens there).
- **`ProcessedMessageRepository`** (shared, `Mango.Infrastructure`): documented as infrastructure
  behind `IdentifiedBehavior`, not a handler-facing repository.

## Gotchas
- The audit's `.GetAwaiter().GetResult()` at `AccountController.cs:267` was removed by #69 (SEC-AUTH-001's
  Register rewrite, `git log -S`); only the bare exceptions remain.
- Identity.API's Duende-quickstart CSP (`default-src 'self'`, `SecurityHeadersAttribute`) blocks the
  CDN Bootstrap, Font Awesome, Google Fonts and the inline theme script its own layout loads, so its
  pages render with `site.css` only. OpenIdentity.App and Mango.Web send no CSP. Out of scope here
  (fixing it changes the look); follow-up.
- Both identity apps' `Views/Shared/Redirect.cshtml` load `~/js/signin-redirect.js`, which neither
  app ships. Follow-up.
- `dotnet format --verify-no-changes MangoAspire.sln` is not clean on `origin/master`: 20 findings
  (missing BOM or final newline) in untouched files, for example `OpenIdentity.App/Program.cs`. Check
  a change by filtering the findings to the files it touches.
- On Windows, Git Bash `sed -i` rewrites CRLF files with LF; git normalises on commit (`* text=auto`),
  but `dotnet format` then flags WHITESPACE on the working copy. Re-check the working copy, not the
  commit.

## Follow-ups
Found while re-confirming the evidence; not fixed here (lead, 2026-12-06).
- **Identity.API's CSP blocks its own layout's assets.** `SecurityHeadersAttribute` sends the Duende
  quickstart policy (`default-src 'self'`), which blocks the jsDelivr Bootstrap 5.3.3, cdnjs Font
  Awesome, Google Fonts and the inline theme script that `Views/Shared/_Layout.cshtml` loads, so the
  pages render with `site.css` only. Fix: allow those origins (with SRI) and move or hash the inline
  script, or self-host them; check the look under both providers. Candidate home: SEC-HARDEN-001 or
  REFACTOR-IDP-001.
- **Wrong Bootstrap bundle SRI in the identity apps.** `Views/Shared/_Layout.cshtml` in Identity.API
  and OpenIdentity.App carries `sha384-YvpcrYf0tY3lHB60NNkmXc4s9bIOgUxi8T…`, which does not match
  `bootstrap@5.3.3/dist/js/bootstrap.bundle.min.js` (`…NkmXc5s9fDVZLESaAA55NDzOxhy9GkcIdslK1eN7N6jIeHz`),
  so the bundle never runs there (on Identity.API the CSP blocks it anyway). Fixed in Mango.Web
  (AC-16). Fix with the CSP follow-up above, and check the pages under both providers.
- **`dotnet format` is not clean on master:** 20 CHARSET/FINALNEWLINE findings in untouched files
  (Identity.API view models, OpenIdentity.App models and `Program.cs`, ChatAgent plugin interfaces,
  `Mango.Core/Options/OpenIdConnectOptions.cs`, two DTOs, two Mango.Web files). Candidate home:
  CI-GATE-001, which adds the format gate.
- **`js/signin-redirect.js` is missing in both identity apps.** `Views/Shared/Redirect.cshtml` in
  Identity.API and OpenIdentity.App loads `~/js/signin-redirect.js`, which neither `wwwroot/js`
  contains, so the native-client redirect page has no script (404). Fix: add the quickstart's
  script or drop the page if no native client is registered.

## Open Questions
OQ-1 and OQ-2 are in `specs/vsa-cleanup/open-questions.md`; both decided under the lead's
pre-authorisation, to be confirmed at plan approval.

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-06
- Agent A in its own worktree, branch from `origin/master` `df3db7e`. Re-confirmed every backlog
  item; found two more (Coupons.API also subscribes inline; `ProcessedMessageRepository`) and two
  already partly done (#69 removed the sync-over-async; Program.cs line counts moved).
- Baseline build: 106 warnings (`--no-incremental`).
- Wrote the spec and OQs; stopped for lead approval.
- Lead approved the plan with OQ-1 and OQ-2 as decided, asked for a read-only identity-pages e2e
  spec for AC-6, set the merge order (this branch first) and asked for the two follow-ups above.
- Implemented Steps 2–4 in 15 commits. SRI hashes from jsDelivr, byte-compared with unpkg (and
  jQuery with code.jquery.com); re-checking every CDN script found the wrong Bootstrap bundle hash
  (AC-16). Build: 106 warnings before and after, identical by file and code. Tests: 919 passed.
  `-Check` OK. Format: 20 pre-existing findings, none in a changed file. e2e spec typechecked, not
  run (lead). Status left `awaiting_approval` for lead review and e2e.
- Code review (approve, one important finding) addressed per the lead: `AddIntegrationEvents()`
  named in `AGENTS.md`, the code-review rules and implement-ticket (harness synced, `-Check` OK);
  AC-8 evidence states that the `Program.cs` call rests on the AC-7 grep and e2e; CancelOrder
  comment and Decisions say a throw only dead-letters (the consumer never retries); add-feature-slice
  names `IntegrationHandlers/`; Orders' handlers moved there (AC-13 amended); `[FromServices]` on
  the coupon route; stale comments in `ConsumerHealthCheckRegistrationTests` and `TxBehavior`;
  new `mango-web.spec.ts` (AC-17, typechecked, lead e2e). The skill edits (code-review rules,
  implement-ticket, add-feature-slice) are one-line wording fixes, so no eval re-run. Re-verified:
  106 warnings, identical by file and code; 919 tests passed; format on the 43 changed `.cs` files
  clean; e2e typecheck exit 0.
- Lead e2e at `2e4d84f`, AppHost started from this worktree: Duende 63/64 and OpenIddict 63/64
  (authority `https://localhost:7101`). Both new specs (`identity-pages.spec.ts`,
  `mango-web.spec.ts`) passed under both providers, and every checkout, saga, coupon, low-stock and
  token-audience spec passed, so the moved subscriptions work on the real broker. The one failure,
  `coupon-limits.spec.ts:57` (403 from the admin-only stock levels since SEC-AUTH-002), is on master
  and is fixed on the lead's `fix/e2e-coupon-limits-admin-stock`, not here. AC-6 and AC-17 ticked.
  Agent B merged this branch at `2e4d84f`; only ticket and spec files change after that. Status
  stays `awaiting_approval` until the PR merges.
