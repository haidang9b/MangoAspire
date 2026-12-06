# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a cart whose lines reference products in ShoppingCart's replicated catalogue, when the customer checks out, then every line of the published `CartCheckedOutEvent` carries that product's `ProductName` and its unit `Price`, the same price the subtotal is computed from.
  - Evidence: `dotnet test MangoAspire.sln` -> ShoppingCart.API.Tests Passed: 76, Failed: 0. xUnit `HandleAsync_When_CheckoutSucceeds_Then_PublishesEachLinesProductNameAndUnitPrice` (failed before the fix; includes a delisted `IsDeleted` product) and `HandleAsync_When_CartHoldsCoupon_Then_LinesCarryUndiscountedUnitPrices` (a 2.00 coupon: lines keep the undiscounted unit price and add up to `OrderTotal + DiscountTotal`).
- [x] AC-2: Given a `CartCheckedOutEvent` whose lines carry a product name and price, when the saga starts, then the `CreateOrderCommand` it enqueues and its stored `ContextData` keep both values on every line, including after the JSON round trip the outbox and the event bus perform.
  - Evidence: `dotnet test MangoAspire.sln` -> Mango.Orchestrators.Tests Passed: 178, Failed: 0. xUnit `StartAsync_When_LinesCarryProductNameAndPrice_Then_CreateOrderCommandAndContextKeepThem` (passes without a saga change: it pins the pass-through).
- [x] AC-3: Given a `CreateOrderCommand` whose lines carry a product name and price, when Orders.API creates the order, then each order line stores that name and price.
  - Evidence: `dotnet test MangoAspire.sln` -> Orders.API.Tests Passed: 47, Failed: 0. xUnit `HandleAsync_When_LinesCarryProductNameAndPrice_Then_StoresThemOnEachOrderLine` (failed before the fix).
- [x] AC-4: Given a `CreateOrderCommand` in the shape sent before this fix (lines without `ProductName` and `Price`), when Orders.API handles it, then the order is still created and passes validation, and each line has a null name and a price of 0.
  - Evidence: `dotnet test MangoAspire.sln` -> Orders.API.Tests Passed: 47, Failed: 0. xUnit `HandleAsync_When_MessagePredatesProductNameAndPrice_Then_CreatesOrderWithNullNameAndZeroPrice` deserialises an old-shape `CreateOrderCommand` with the event bus's options; only this unit test covers that shape. The lead's e2e covers a related path: an old-shape `CartCheckedOutEvent` through the new orchestrator, which forwards `"ProductName":null,"Price":0` explicitly.
- [x] AC-5: Given an order line with a stored name and price, when the order's owner calls `GET /api/orders/{id}`, then the item returns that `productName` and `price`.
  - Evidence: `dotnet test MangoAspire.sln` -> Orders.API.Tests Passed: 47, Failed: 0. xUnit `HandleAsync_When_LineHasProductNameAndPrice_Then_ReturnsThem`.
- [x] AC-6: Given an order line stored without a name, when the order's owner calls `GET /api/orders/{id}`, then the item's `productName` is `null` rather than the hard-coded "Unknown", and its `price` is 0. (OQ-1)
  - Evidence: `dotnet test MangoAspire.sln` -> Orders.API.Tests Passed: 47, Failed: 0. xUnit `HandleAsync_When_LineWasStoredWithoutProductName_Then_ReturnsNullNameAndZeroPrice` (failed before the fix, which returned "Unknown").
- [x] AC-7: Given a checkout placed through the gateway, when the customer calls `GET /api/orders/{id}` for the order it created, then each line has the product's real name and unit price, and the lines' price × count add up to the order total plus its discount.
  - Evidence: lead e2e 2026-12-06, AppHost from this branch at `0c5bb6d`. `pnpm --dir tests/e2e test` under OpenIddict (authority `https://localhost:7101`): 81/81 passed, including `order-details.spec.ts:66` "an order placed through the cart › the API and the order page show each product with its name and line total, in English and Vietnamese". Under Duende (authority `https://localhost:8080`), the order-details rerun (`--grep` on both describes) passed 4/4: setup ×2, `:66` and `:100`.
- [x] AC-8: Given that order, when the customer opens `/orders/{id}` in the SPA, then each line shows the product's name and its line total (unit price × quantity), in English and again after switching to Vietnamese.
  - Evidence: lead e2e 2026-12-06 at `0c5bb6d`, `order-details.spec.ts:66` (same test as AC-7), passed under OpenIddict (full suite, 81/81) and Duende (order-details rerun, 4/4). Lint and build: `pnpm --dir src/UI/mango-ui lint` exit 0; `pnpm --dir src/UI/mango-ui build` "built in 219ms".
- [x] AC-9: Given an order line whose `productName` is `null`, when the SPA shows the order's details, then the line shows "Product details unavailable" in English and "Không có thông tin sản phẩm" in Vietnamese instead of a name, and "N/A" / "Không có" instead of a line total, and no raw translation key appears. (OQ-1)
  - Evidence: lead e2e 2026-12-06 at `0c5bb6d`, `order-details.spec.ts:100` "an order line stored without product details › a checkout message from before the fix still creates its order, and the API and both clients show a placeholder", passed under OpenIddict (full suite, 81/81) and Duende (order-details rerun, 4/4). The SPA half also passed in the Duende full run at `eaac92d`. Lint and build as for AC-8.
- [x] AC-10: Given an order line whose `ProductName` is null, when Mango.Web renders the order's details view, then the line shows "Product details unavailable" instead of an empty name, and "N/A" instead of its unit price and line subtotal. (OQ-1)
  - Evidence: lead e2e 2026-12-06 at `0c5bb6d`, `order-details.spec.ts:100` (same test as AC-9): it signs in to Mango.Web as the customer and checks `/Order/Details/{id}`. Passed under OpenIddict (81/81) and Duende (order-details rerun, 4/4). Under Duende at `eaac92d` this step failed: the test's browser context had inherited the customer's sign-in, a test bug fixed in `0c5bb6d`. `dotnet build MangoAspire.sln` compiles the view: 0 errors.

## Non-functional
- [x] Security: no new endpoint or route. `GET /api/orders/{id}` still returns only the caller's own order, and events, `ContextData` and outbox rows still hold no card data (the existing card-data tests stay green).
  - Evidence: `git diff origin/master -- src/Services/Orders.API/Routes` is empty, and `GetOrderById.cs:22` keeps `x.UserId == request.UserId`. `dotnet test MangoAspire.sln` -> 1041 passed, 0 failed, including xUnit `HandleAsync_When_CheckoutSucceeds_Then_OutboxRowHoldsNoCardData` and `StartAsync_When_CartCheckedOut_Then_StoresContextWithTokenAndNoCardData`.
- [x] Compatibility: the event change is additive. A message without the new fields deserialises and creates its order (AC-4), and the build adds no compiler warnings over the `origin/master` baseline (106).
  - Evidence: xUnit `HandleAsync_When_MessagePredatesProductNameAndPrice_Then_CreatesOrderWithNullNameAndZeroPrice`. `dotnet build MangoAspire.sln` -> "106 Warning(s)", "0 Error(s)", and the sorted warning list is identical to the `origin/master` baseline (`diff` reports no difference).
- [x] Performance: no new query or join. Checkout already loads each line's product, and `GetOrderById` keeps its single projection.
  - Evidence: `git diff origin/master -- src/Services/ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs src/Services/Orders.API/Features/Orders/GetOrderById.cs` changes only the projected fields: two property assignments from the already included `d.Product`, and the `?? "Unknown"` fallback removed.

## Out of scope (reminder)
- Backfilling the 102 lines already stored without a name or price (OQ-2): they show the placeholder.
- A product image on order lines (OQ-3).
- The orders list page, and translating Mango.Web.
