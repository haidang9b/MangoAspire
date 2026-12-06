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
Mango.Web's Razor view is compiled by `dotnet build`. It calls the API server-side, so a route fake
in the browser cannot reach it; the e2e instead publishes a checkout message in the pre-fix shape,
which stores a real line without details, and opens that order in Mango.Web as the customer.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |      x      |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |      x      |            |        |
| AC-7  |              |      x      |            |        |
| AC-8  |              |      x      |      x     |        |
| AC-9  |              |      x      |      x     |        |
| AC-10 |              |      x      |      x     |        |

## Scenarios
- **Priority 1 (main flow):**
  - A cart with three products at different prices and counts, one of them delisted, is checked
    out. Each event line carries its own product's name and unit price, and the lines' price × count
    equals the subtotal. With a 2.00 coupon, the lines keep their undiscounted unit prices and add
    up to the order total plus the discount (`CheckoutHandlerTests`).
  - Orders stores those values (`CreateOrderTests`), and `GetOrderById` returns them
    (`GetOrderByIdTests`).
  - E2E, `tests/e2e/tests/order-details.spec.ts`: a real checkout of 2 units through the cart. Its
    new order is found through `GET /api/orders`, then `GET /api/orders/{id}` is checked once the
    saga is Completed (payment succeeded rises by one), so counter-based specs see no stray
    checkout. Then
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
  - E2E, same spec: a `CartCheckedOutEvent` published to the broker in the pre-fix shape (no name
    or price on its line) still creates and completes its order. The new orchestrator forwards it
    with an explicit null and 0, so an old-shape `CreateOrderCommand` is covered only by the unit
    test above. The API returns
    `productName: null` and a price of 0. The SPA shows the placeholder and "N/A" in English, then
    the Vietnamese text after a language switch, and no raw `orders.` or `common.` key appears.
- **Priority 4 (UI, rare):**
  - E2E, same test: Mango.Web, signed in as the customer in its own empty browser context, shows
    "Product details unavailable" and "N/A" for the unit price and the line subtotal of that order.
    `dotnet build` compiles the view.

## Risks
- **Deploy order.** Deploy Orders.API and Mango.Orchestrators with or before ShoppingCart.API. An
  orchestrator older than this change re-serialises the event without the new fields, and an older
  ShoppingCart sends none; either way that order's lines are stored without details and show the
  placeholder. Ship the SPA and Mango.Web with Orders.API: a client built before the change shows an
  older line's null name as a blank and $0.00 instead of "Unknown", but nothing fails. Sagas
  already past order creation are unaffected. The xUnit tests and the e2e cover
  an old message reaching new code, not an old service between new ones; `docs/CHECKOUT_SAGA.md`
  carries the note.
- **The e2e places two real orders** (stock −3) and moves the checkout-health counters. Playwright
  runs one worker, and each test waits until its saga is Completed (checkout health's payment
  succeeded rises by one), so the counter-based specs are not disturbed in any order.
- **Mango.Web's sign-in** in the e2e goes through the identity provider's form, as
  `mango-web.spec.ts` does for the admin; a change to that form breaks both.
