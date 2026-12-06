---
id: BUG-ORDER-001
kind: bug
status: awaiting_approval
priority: normal
createdUtc: 2026-12-06T15:14:21Z
updatedUtc: 2026-12-06T16:19:00Z
completedUtc: null
tags: [orders, checkout, saga, events, spa, mango-web, i18n]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# BUG-ORDER-001 — Order details show "Unknown" and $0.00 for every product line

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/order-line-products/` — the failure, the acceptance criteria for the fix and the test plan live there.

Reported by the lead on 2026-12-06 (the user asked for this bug to be fixed): on the SPA's order
details page every line shows "Unknown" and $0.00, so customers cannot see what they bought.

### Repro
1. Sign in to the SPA as the seed customer, add any product to the cart and check out.
2. Open **Orders** → **View Details** for the new order.
3. **Observed:** each line reads "Unknown", `Quantity: n` and `$0.00`; the subtotal and total
   (from the order header) are right. In Vietnamese the name still reads "Unknown".
4. **Expected:** each line shows the product's name and its line total (unit price at checkout ×
   quantity), and the labels follow the language.

Runtime evidence (the lead, 2026-12-06): in the dev database `orderdb`, all 102 rows of
`order_details` have `product_name IS NULL` and `price = 0`.

### Root cause
Product data is never written to an order line; confirmed by reading the code and its history.

- `src/Shared/Mango.Events/Orders/CartCheckedOutEvent.cs`: `CartDetailsDto` carries only `Id`,
  `CartHeaderId`, `Count` and `ProductId`.
- `src/Services/ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:42-53` loads each
  line's `Product` (the CDC read model, which has `Name` and `Price`) and computes the subtotal from
  `d.Product.Price`, but `:120-127` maps only ids and count into the event.
- `src/Services/Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs:61,64` stores the whole event
  as `ContextData` and nests it, unchanged, in `CreateOrderCommand`; `DeserializeContext` (`:554`)
  reads it back with `PropertyNameCaseInsensitive`. Nothing there drops or adds line fields, so new
  fields flow through without a saga change.
- `src/Services/Orders.API/Features/Orders/CreateOrder.cs:63-70` sets only `ProductId` and `Count`
  on `OrderDetails`.
- `src/Services/Orders.API/Features/Orders/GetOrderById.cs:42-43` returns
  `ProductName = d.ProductName ?? "Unknown"` and `Price = d.Price` (0).

**Correction to the brief's history:** the `product_name` and `price` columns came with the Orders
`Init` migration (`20260119150505_Init.cs:47-48`, first committed in #2, `24a104a`); #8 (`7042ca6`)
added the read path (`OrderItemDto`, `GetOrderById`, both UIs). `git log -S ProductName` shows no
commit ever wrote them.

### Fix
1. `CartCheckedOutEvent.CartDetailsDto` gains `ProductName` (`string?`) and `Price` (`decimal`, the
   unit price at checkout). Neither is `required`, so an older message reads as null and 0.
2. ShoppingCart's `CheckoutHandler` fills both from `d.Product`, the same price the subtotal uses.
3. The saga is unchanged; a unit test pins that the fields survive `ContextData` and the outbox's
   JSON round trip of `CreateOrderCommand`.
4. Orders' `CreateOrder` stores both on `OrderDetails` (existing columns, no migration).
5. `GetOrderById` returns the stored name or `null`; `OrderItemDto.ProductName` becomes nullable.
6. SPA: `OrderItemDto.productName: string | null`; a line without a name shows the translated
   `orders.productUnavailable` and `common.notAvailable` for its line total (OQ-1).
7. Mango.Web: `OrderItemDto.ProductName` nullable; its English-only view shows the same placeholder
   and "N/A" for such a line (OQ-1).
8. Historical rows stay as they are (OQ-2); no product image on lines (OQ-3).

Affected slices: ShoppingCart `Features/Carts/Checkout`, Orders `Features/Orders` (`CreateOrder`,
`GetOrderById`) and `Dtos`, the shared `Mango.Events`, the SPA's `OrderDetailsPage`, Mango.Web's
order details view.

### Regression test
- xUnit: `CheckoutHandlerTests` (each line's name and unit price in the event), a new saga test in
  `CheckoutSagaOrchestratorTests` (the fields survive context and command serialisation),
  `CreateOrderTests` (stored; an old-shape message still creates the order), `GetOrderByIdTests`
  (returned, or null).
- E2E (lead runs it): new `tests/e2e/tests/order-details.spec.ts`: a real checkout, then
  `GET /api/orders/{id}` and the SPA's `/orders/{id}` in EN and VI; a checkout message in the
  pre-fix shape, whose real line without a name shows the placeholder in the API, the SPA (EN and
  VI) and Mango.Web (D10).

### Risks and open questions
- **Mixed versions during deploy:** an orchestrator older than the event drops the new fields when
  it re-serialises the event, and a ShoppingCart older than the fix sends none; those orders get
  placeholder lines. Deploy Orders and the orchestrator with or before ShoppingCart. Sagas already
  past order creation are unaffected.
- **Mango.Web** reads the same API; without its change a null name would render an empty cell.
- **Outbox and saga rows** grow by a name and a price per line (no personal or card data).
- Open questions OQ-1 to OQ-3 are in `specs/order-line-products/open-questions.md`, decided under
  the brief's "decide for yourself" (see Decisions); the lead confirms at the Step 1 approval.

### PR summary
Order details showed "Unknown" and $0.00 on every line: the checkout event never carried the
product's name or price, so Orders stored none. `CartCheckedOutEvent`'s lines now carry
`ProductName` and the unit `Price` (optional, additive); ShoppingCart fills them from its catalogue
replica, the saga forwards them unchanged, and Orders stores them. `GET /api/orders/{id}` returns
`productName: null` instead of "Unknown" for older lines, which the SPA (EN/VI) and Mango.Web show as
"Product details unavailable" with N/A instead of a line total. No migration, no backfill.
**Deploy order:** Orders.API and Mango.Orchestrators with or before ShoppingCart.API; otherwise those
checkouts' lines are stored without details. Ship the SPA and Mango.Web with Orders.API: an older
client shows an old line's null name as a blank and $0.00 instead of "Unknown", but nothing fails.
**Tests:** xUnit for every hop (checkout with a coupon and a delisted product, saga round trip,
`CreateOrder` incl. an old-shape command, `GetOrderById` null); `dotnet test` 1041 passed; no new
build warnings (106, unchanged). New e2e `order-details.spec.ts` passed under OpenIddict (full suite
81/81) and Duende (order-details 4/4). Spec: `specs/order-line-products/` (AC-1 to AC-10 met).

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write `specs/order-line-products/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — approved by the lead; the user asked for this bug to be
    fixed on 2026-12-06 (D1–D9 and OQ-1 to OQ-3 as written)
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s)
  - [x] Add or update a regression test that fails before the fix and passes after
  - [x] Extend the e2e suite (`order-details.spec.ts`) and typecheck it
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing
  - [x] Zero compiler warnings (fix-warnings) — no new ones: 106 before and after, identical list
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable
  - [x] Conventional commit created
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious
  - [x] Lead e2e (AC-7 to AC-10): OpenIddict 81/81 and Duende order-details 4/4 at `0c5bb6d`
  - [ ] Merge; then spec `shipped`, ticket `completed`

## Links
- Branch: `fix/BUG-ORDER-001-order-line-products`
- Commits: `2fa1729` (spec), `31a2d14` (event and write path), `0f99de5` (read path and clients),
  `b2b9b01` (e2e), `cfcbfdc` (docs), and the ticket/memory commit after it
- PRs:
- Files:
  - `src/Shared/Mango.Events/Orders/CartCheckedOutEvent.cs`
  - `src/Services/ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs`
  - `src/Services/Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs` (read only: pass-through verified)
  - `src/Services/Orders.API/Features/Orders/CreateOrder.cs`, `GetOrderById.cs`, `Dtos/OrderDtos.cs`
  - `src/UI/mango-ui/src/pages/OrderDetailsPage/OrderDetailsPage.tsx`, `src/types/order.ts`,
    `src/locales/{en,vi}/translation.json`
  - `src/UI/Mango.Web/Models/OrderDto.cs`, `Views/Order/Details.cshtml`
  - Tests: `tests/Services/{ShoppingCart.API,Mango.Orchestrators,Orders.API}.Tests/…`,
    `tests/e2e/tests/order-details.spec.ts`, `tests/e2e/support/api.ts`
- Docs:
  - Spec: `specs/order-line-products/`
  - `docs/CHECKOUT_SAGA.md` (Order Lines, with the deploy order), `docs/api/endpoints.md`
    (Orders.API), `docs/infrastructure/database-schema.md` (`orderdb`), `tests/e2e/README.md`
- Memory: `.agent/memory/domains/checkout-saga.md` (Order lines), `.agent/memory/index.md`

## Decisions
- **D1 — Field names `ProductName` and `Price` on `CartDetailsDto`.** They match `OrderDetails`
  and `OrderItemDto`, so the value keeps one name from event to screen; the XML doc says `Price` is
  the unit price. Neither is `required`: C# `required` makes System.Text.Json reject a message
  without the property, which would dead-letter checkouts queued before the deploy.
- **D2 — The price is the one the subtotal used** (`d.Product.Price` from ShoppingCart's replica),
  so the lines' price × count add up to the order total plus the discount.
- **D3 — No saga change.** It stores and forwards the whole event; a test pins the round trip.
- **D4 — No new validation in `CreateOrder`.** A rule on name or price would turn an older message
  into a validation failure, which dead-letters `CreateOrderCommand` and leaves the saga to time out.
- **D5 — No migration.** The columns exist since `Init`; this also keeps clear of BUG-TRACE-001's
  new Orders migration.
- **D6 — OQ-1: the API returns `null`, the clients show a placeholder** (option C): the SPA
  translates it (`orders.productUnavailable`, EN + VI) and shows `common.notAvailable` instead of a
  misleading $0.00 line total; Mango.Web, which is English-only, shows the English text and "N/A".
  A line has no name exactly when it was stored without the snapshot, so the name stands for both.
- **D7 — OQ-2: no backfill** (option A). Orders cannot read `productdb`, the saga's `ContextData`
  holds no names either, and today's catalogue price is not the price paid. Dev data only.
- **D8 — OQ-3: no product image on order lines** (option A). Neither details page has an image
  slot; it would need an event field, a column and a migration for no reported need.
- **D9 — The e2e `publishCartCheckedOut` helper sends the snapshot too**, so the event it fakes
  matches what ShoppingCart publishes; `withProductDetails: false` gives the pre-fix shape.
- **D10 — AC-9 and AC-10 run against a real line without details, in `order-details.spec.ts`, not
  `mango-web.spec.ts`.** Mango.Web calls the API server-side, so a browser `page.route` fake cannot
  reach it. The test publishes a pre-fix `CartCheckedOutEvent` (1 unit, so the saga completes and
  no cart is restored), then checks the API, the SPA in EN and VI, and Mango.Web signed in as the
  customer in its own empty context. This replaces the faked `GET` planned in Step 1: it costs one
  more real order but proves the whole old-message path.

## Gotchas
- `dotnet format --verify-no-changes` flagged CHARSET on `Orders.API/Dtos/OrderDtos.cs`: the file
  had no UTF-8 BOM on master. Touching it means fixing it (`dotnet format --include <file>`).
- Two DTOs answer one API: Mango.Web has its own copy of `OrderItemDto` (`Models/OrderDto.cs`).
  System.Text.Json writes JSON `null` into a non-nullable `string` property, so a server-side
  nullability change must be mirrored there.
- In Playwright Test, `browser.newContext()` inside a test inherits the test's `use` options,
  `storageState` included. Under `test.use({ storageState })` a context meant to be empty needs
  `storageState: { cookies: [], origins: [] }`, or it carries the identity provider's session.
## Open Questions
See `specs/order-line-products/open-questions.md` (OQ-1 to OQ-3, decided as D6 to D8).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-06
- Branch `fix/BUG-ORDER-001-order-line-products` from `origin/master` (`f66ba14`). Root cause
  re-verified in code and history (columns since `Init`, never written). Spec written; stopped for
  the lead's approval.
- Approved by the lead; the user asked for this bug to be fixed on 2026-12-06. D1–D9 and OQ-1 to
  OQ-3 approved as written. Lead's notes: cover AC-10 in `mango-web.spec.ts` only if cheap (else a
  build check plus a clearly worded manual check); put the deploy-order note in the spec's Risks and
  the PR summary; stay out of the outbox, event-bus and migration files (BUG-TRACE-001).
- Steps 2–4. Baseline `origin/master` build: 106 warnings. Regression tests first: the checkout,
  `CreateOrder` and null-name tests failed before the fix; the saga test passed (pass-through pin).
  After: `dotnet build` 106 warnings (identical list), 0 errors; `dotnet test` 1040 passed,
  0 failed; `dotnet format --verify-no-changes` clean on the 10 changed C# files; SPA `lint` and
  `build` pass; `pnpm --dir tests/e2e typecheck` passes; `-Check` OK. AC-1 to AC-6 and the three
  non-functional items ticked; AC-7 to AC-10 wait for the lead's e2e. No outbox, event-bus or
  migration file touched.
- Code review (lead): approve; six follow-ups fixed. (1) e2e waits until each saga is Completed
  (checkout health's payment succeeded +1), not only until the order leaves Processing. (2) Unit
  test with a 2.00 coupon: lines keep undiscounted unit prices, sum = total + discount. (3) A
  delisted (`IsDeleted`) product in the checkout test keeps its name and price. (4) AC-4 evidence
  reworded: the new orchestrator forwards an explicit null/0, so only the unit test covers an
  old-shape `CreateOrderCommand`. (5) SPA: one `hasDetails` (`!= null`) for name and line total.
  (6) Deploy order now says the SPA and Mango.Web ship with Orders.API (docs, spec, test plan, PR
  summary, memory). Re-verified: build 106 warnings (identical list); `dotnet test` 1041 passed,
  0 failed; format clean; SPA lint and build; e2e typecheck; `-Check` OK.
- Lead e2e at `eaac92d`, Duende: 80/81. The Mango.Web half of the placeholder test timed out: its
  "empty" `browser.newContext()` inherited the customer `storageState`, so the provider signed in
  silently and no login form showed (a test bug; see Gotchas). Fixed with an explicitly empty
  `storageState`; no other spec calls `browser.newContext()`. Typecheck passes.
- Lead e2e at `0c5bb6d`, AppHost from this worktree: OpenIddict full suite 81/81 (authority
  `https://localhost:7101`), including `order-details.spec.ts:66` and `:100`; Duende order-details
  rerun 4/4 (setup ×2, `:66`, `:100`; authority `https://localhost:8080`). AC-7 to AC-10 ticked
  with that evidence; every AC is now met. PR summary updated. Status stays `awaiting_approval`
  until merge.
