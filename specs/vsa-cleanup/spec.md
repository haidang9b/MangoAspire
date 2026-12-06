# Dead-code removal and Vertical Slice rule compliance

**Status:** approved
**Owner:** lead (orchestrating REFACTOR-VSA-001 for the user)
**Last updated:** 2026-12-06

## Problem
The 2026-12-05 audit found dead code (section 19, CHORE-CLEANUP-001) and services that no longer
follow `AGENTS.md` and `.claude/rules/backend.md` (section 20, REFACTOR-VSA-001). The user asked on
2026-12-06 to do both as one ticket. Re-confirmed on `origin/master` at `df3db7e`:

**Dead code**
- `src/EventBus.ServiceBus` is in `MangoAspire.sln` but no project references it. Commented-out
  references sit in `Orders.API.csproj:21`, `Payments.API.csproj:21`, `ShoppingCart.API.csproj:26`,
  `AppHost.cs:70-86` and the `Program.cs` of Orders (9-11), Payments (9-13) and ShoppingCart (11-14).
  `Directory.Packages.props` still pins `Aspire.Azure.Messaging.ServiceBus` and
  `Aspire.Hosting.Azure.ServiceBus`, and `Mango.AppHost.csproj:19` still references the latter.
- `Identity.API/MainModule/TestUsers.cs` (Duende quickstart) is referenced only by commented-out
  lines in `AccountController.cs:34,52-54`.
- SEC-PCI-001 left `ShoppingCart.API/Dtos/CheckoutHeaderDto.cs` and
  `Mango.RestApis/Requests/CheckOutCartRequestDto.cs` unused (backlog follow-up 17).
- `.claude/worktrees/` (agent worktrees) is not in `.gitignore`.

**Vendored front-end libraries.** `wwwroot/lib` holds Bootstrap 5.1.0, jQuery 3.6.0,
jquery-validation 1.17.0 and jquery-validation-unobtrusive 4.0.0 in Mango.Web, Identity.API and
OpenIdentity.App (57 files each, 171 in all). What each app actually loads:
- All three `_Layout.cshtml` load Bootstrap 5.3.3 and Font Awesome 6.5.0 from CDNs with SRI; no
  view loads the vendored Bootstrap.
- Identity.API and OpenIdentity.App load no vendored file: no layout loads jQuery, and no view
  renders their `_ValidationScriptsPartial.cshtml` (it would fail anyway without jQuery).
- Mango.Web loads the vendored jQuery in `_Layout.cshtml:125` (its `site.js` datetimepicker and
  chat widget need it) and jquery-validation plus unobtrusive through `_ValidationScriptsPartial` in
  `Home/Details`, `Product/ProductCreate`, `ProductEdit` and `ProductDelete`.
- jquery-validation 1.17.0 has four published advisories (OSV: CVE-2021-21252, CVE-2021-43306,
  CVE-2022-31147 ReDoS; CVE-2025-3573 XSS). jQuery 3.6.0 and unobtrusive 4.0.0 have none.
- Security headers: Identity.API sends the Duende quickstart CSP (`default-src 'self'`) from
  `SecurityHeadersAttribute`; OpenIdentity.App and Mango.Web send no CSP; the SPA's nginx headers
  (SEC-XSS-001) do not apply to these apps.

**Rule drift**
- *Thin `Program.cs`* (rule: under 15 lines). Seven services subscribe to the event bus inline:
  ChatAgent 30 lines, ShoppingCart 29, Orchestrators 27 (also registers its saga services), Orders
  24, Payments 24, Products 20, Coupons 19.
- *A validator per command.* Of the 22 commands, `Products.API/Features/Products/DeleteProduct.cs`
  and `ShoppingCart.API/Features/Carts/RemoveCoupon.cs` (an empty command) have none.
- *No ad-hoc failure results.* `CancelOrder`, `CompleteOrder`, `ProcessPayment` and
  `ReserveProductStock` return `ResultModel.Create(false, true, …)`. None is mapped to a route; each
  is sent only by an integration-event handler.
- *No repository layer outside the saga.* `ChatAgent.App/Services/ChatHistoryRepository.cs`, shared by
  `ChatRoute` and the singleton `ChatHistoryMemoryStorage` (through scopes); and
  `Mango.Infrastructure/ProcessedMessages/ProcessedMessageRepository.cs`, used by `IdentifiedBehavior`.
  `backend.md` calls the saga repository "the one deliberate exception".
- *One shared transaction behaviour.* Orders registers its own `Behaviours/TransactionBehavior.cs`,
  which since REL-OUTBOX-001 (#52) does what the shared `TxBehavior` does; its integration handlers
  live in a misspelt `Intergrations/` folder and namespace.
- *Identity.API.* Nine bare `throw new Exception(...)`: `AccountController.cs:130,160,318` and
  `ExternalController.cs:54,82,157,217,222,226`. The audit's `.GetAwaiter().GetResult()` was already
  removed by #69.
- *Memory.* `.agent/memory/architecture.md` lists `src/Mango.ServiceDefaults/` (the project is
  `src/Shared/Mango.ServiceDefaults/`), still lists `EventBus.ServiceBus`, and omits
  `tests/Services/Mango.Orchestrators.Tests`.

## User & outcome
- **Shoppers and admins (SPA, Mango.Web):** nothing changes for valid requests. Two edge requests
  are now refused by validation (400 with a `ResultModel` error body, as every validator failure):
  deleting product id `00000000-0000-0000-0000-000000000000`, and removing a coupon with a token
  that carries no user id. Both were 400s before, with a different message.
- **Mango.Web users:** same pages and behaviour; jQuery and validation scripts come from jsDelivr
  with SRI, and jquery-validation moves past its advisories.
- **Identity pages** (login, register, logout, consent, under Duende and OpenIddict): the browser
  fetches exactly what it fetched before.
- **Developers and agents:** no dead project; every `Program.cs` reads the same; each rule either
  holds or has a written exception.

## Scope
### In
1. Delete `src/EventBus.ServiceBus` (disk and sln), its two `PackageVersion`s, the AppHost's
   `Aspire.Hosting.Azure.ServiceBus` reference, and every commented-out reference listed above.
2. Delete `TestUsers.cs` (and the commented-out lines naming it), `CheckoutHeaderDto.cs` and
   `CheckOutCartRequestDto.cs`; add `.claude/worktrees/` to `.gitignore`.
3. Front-end libraries as decided in OQ-1.
4. Per service, a new `Extensions/IntegrationEventsExtensions.cs` with `AddIntegrationEvents()`
   holding the event-bus subscriptions (Orchestrators' saga service registrations move into its
   `AddServices`, next to the timeout sweeper that also uses them);
   every `Program.cs` at most 15 lines with no commented-out code.
5. `DeleteProduct` validator (`Id` not empty); `RemoveCoupon` validator as decided in OQ-2.
6. Keep the four saga-step failure results, with the reason in each handler and in
   `architecture.md`.
7. Orders: use the shared `TxBehavior`, delete `Behaviours/TransactionBehavior.cs`, rename
   `Intergrations/` to `IntegrationHandlers/` (folder and namespace `Orders.API.IntegrationHandlers`,
   like every other service; amended after code review, lead decision 2026-12-06).
8. Identity.API: fitting exception types instead of `System.Exception`.
9. Mango.Web's Bootstrap 5.3.3 bundle `integrity` value, which did not match the served file
   (found while verifying SRI; appended as AC-16). The identity layouts carry the same wrong value
   and stay unchanged here (follow-up).
10. Read-only Playwright specs: `tests/e2e/tests/identity-pages.spec.ts` opens the identity
   provider's login and register pages signed out (lead, 2026-12-06); `tests/e2e/tests/mango-web.spec.ts`
   checks that Mango.Web's scripts run and its client validation blocks (after code review).
11. `architecture.md`: correct path, drop ServiceBus, add `Mango.Orchestrators.Tests`, list the
   deliberate exceptions (`ChatHistoryRepository`, `ProcessedMessageRepository`, saga-step failure
   results); `backend.md` points at that list instead of naming one exception.

### Out
- Retiring Mango.Web (REFACTOR-WEB-001) or Duende (REFACTOR-IDP-001); neither app is deleted.
- Editing `ChatHistoryRepository.cs` (lead decision: documented exception; REFACTOR-CONFIG-001 adds
  its CancellationTokens).
- Everything in REFACTOR-CONFIG-001: options validation, resource-name constants (the `"eventbus"`
  literal moves as is), CancellationTokens, a shared `MigrateDatabaseAsync`; no
  `WebApplicationExtensions.cs` is edited.
- Identity.API's quickstart CSP blocking its own CDN assets, and the missing
  `js/signin-redirect.js` in both identity apps: recorded as follow-ups, unchanged.
- The stale `IEventBus.PublishAsync` example in the add-feature-slice integration-events reference
  (only its subscription section is updated).

## Constraints & assumptions
- Runs in parallel with REFACTOR-CONFIG-001 and SPA-DEBT-001; files they own are not edited. The
  lead runs the AppHost and e2e, one branch at a time.
- **Technical impact, per service:**
  - *Products.API:* `DeleteProduct.Command.Validator`; route and handler unchanged.
  - *ShoppingCart.API:* `RemoveCoupon.Command` gains `required string UserId`, set by the
    `DELETE /api/carts/coupon` route from `ICurrentUserContext`; validator `UserId` not empty;
    the handler reads `request.UserId` instead of injecting `ICurrentUserContext`.
  - *Orders.API:* pipeline Logging → Validation → `TxBehavior` → Identified; namespace
    `Orders.API.IntegrationHandlers`. No persistence change.
  - *All seven bus services:* `AddIntegrationEvents()` registers the same subscriptions to the same
    exchanges and streams as master; no event, queue or exchange changes.
  - *Identity.API:* exception types only; the error page still handles them.
  - *Mango.Web:* `_Layout.cshtml` and `_ValidationScriptsPartial.cshtml` point at jsDelivr with
    `integrity` and `crossorigin="anonymous"`; no CSP to update.
  - No migration, no new endpoint, no new integration event, no SPA change.
- **Edge cases:** both identity providers render the same pages before and after (no vendored file
  was ever loaded); i18n, currency and timezones are untouched.

## Open questions
- [x] OQ-1: How should the vendored Bootstrap and jQuery libraries in Mango.Web, Identity.API and OpenIdentity.App be managed? — owner: lead
- [x] OQ-2: What should the `RemoveCoupon` validator check, given the command carries no data? — owner: lead

## Related
- Ticket: `.agent/tickets/REFACTOR-VSA-001/ticket.md`
- Backlog: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, sections 19 and 20, follow-up 17
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
