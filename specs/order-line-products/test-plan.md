# Test plan

## Coverage strategy
Each backend hop gets xUnit + Moq + Shouldly tests in `tests/Services/`:

- ShoppingCart's `CheckoutHandler` publishes the snapshot.
- The saga keeps it through `ContextData` and the JSON round trip of `CreateOrderCommand`.
- Orders' `CreateOrder` stores it.
- `GetOrderById` returns it, or `null`.

The SPA has no test runner, so its ACs map to Lint/Build (`pnpm --dir src/UI/mango-ui lint` and
`build`) and to the Playwright suite in `tests/e2e`, listed as Integration. That suite needs the
running stack, so the lead runs it; here it is only typechecked (`pnpm --dir tests/e2e typecheck`).
Mango.Web's Razor view is compiled by `dotnet build`, and its rendering is checked by hand.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |             |            |        |
| AC-7  |              |      x      |            |        |
| AC-8  |              |      x      |      x     |        |
| AC-9  |              |      x      |      x     |        |
| AC-10 |              |             |      x     |    x   |

## Scenarios
- **Priority 1 (main flow):**
  - A cart with two products at different prices and counts is checked out. Each event line
    carries its own product's name and unit price, and the lines' price × count equals the subtotal
    (`CheckoutHandlerTests`).
  - Orders stores those values (`CreateOrderTests`), and `GetOrderById` returns them
    (`GetOrderByIdTests`).
  - E2E, `tests/e2e/tests/order-details.spec.ts`: a real checkout of 2 units through the cart. Its
    new order is found through `GET /api/orders`, then `GET /api/orders/{id}` is checked. The test
    waits for the saga to finish, so later counter-based specs see no stray checkout. Then
    `/orders/{id}` is opened in the SPA, in English and in Vietnamese.
- **Priority 2 (functional):**
  - The saga's `CreateOrderCommand` and its `ContextData` keep the name and price, after
    serialising the command by its runtime type, as the outbox does, and reading it back with the
    event bus's options (`CheckoutSagaOrchestratorTests`).
- **Priority 3 (unhappy and edge cases):**
  - A pre-fix message, the JSON of a `CreateOrderCommand` whose lines have no `ProductName` or
    `Price`, deserialises, passes `CreateOrder.Validator` and creates the order with a null name
    and a price of 0.
  - `GetOrderById` returns `null` for a line without a name, never "Unknown".
  - E2E: a faked `GET /api/orders/{id}` with one named line and one line without a name. The
    unnamed line shows the placeholder and "N/A" in English, then the Vietnamese text after a
    language switch, and no raw `orders.` key appears.
- **Priority 4 (UI, rare):**
  - Mango.Web's order details view with a line without a name shows "Product details unavailable"
    and "N/A". Check it by hand on an order placed before the fix. `dotnet build` compiles the view.

## Risks
- **Mixed versions during a deploy.** The xUnit tests cover an old message reaching new code, but
  not an old orchestrator or ShoppingCart talking to new services. The deploy-order note in
  `docs/CHECKOUT_SAGA.md` covers that.
- **The e2e checkout** places a real order (stock −2) and moves the checkout-health counters.
  Playwright runs one worker and the test waits for the saga to finish, so the counter-based specs
  are not disturbed.
- **The faked-response e2e** proves the rendering, but not that a real historical row reaches the
  page; `GetOrderByIdTests` covers the API half.
- **Mango.Web** has no automated check of the placeholder.
