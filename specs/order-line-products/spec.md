# Order lines show the products that were bought

**Status:** approved
**Owner:** lead (acting PO, for the repo owner)
**Last updated:** 2026-12-06

## Problem
Bug BUG-ORDER-001. A customer who opens an order cannot see what they bought.

**Repro:** sign in to the SPA as a customer, check out a cart, then open **Orders** → **View
Details** for that order.

- **Observed:** every line reads "Unknown", its quantity, and a line total of $0.00. The subtotal
  and total, which come from the order header, are right. In Vietnamese the name still reads
  "Unknown": the API sends that English word itself.
- **Expected:** each line shows the product's name and its line total, the unit price at checkout ×
  the quantity, and every label follows the selected language.

**Evidence.** In the dev database `orderdb`, all 102 `order_details` rows have
`product_name IS NULL` and `price = 0` (the lead, 2026-12-06). The name and price exist only in
ShoppingCart's replicated catalogue at checkout and are never passed on:

- `CartCheckedOutEvent.CartDetailsDto` carries `Id`, `CartHeaderId`, `Count` and `ProductId` only.
- ShoppingCart's `CheckoutHandler` prices the subtotal from each line's replicated product but maps
  only ids and the count into the event.
- The checkout saga stores the event as its `ContextData` and nests it, unchanged, in
  `CreateOrderCommand`.
- Orders' `CreateOrder` sets only `ProductId` and `Count` on each `OrderDetails`.
- `GetOrderById` returns `ProductName = d.ProductName ?? "Unknown"` and `Price = d.Price`.

The columns have existed since the Orders `Init` migration (#2); #8 added the screens that read
them; no commit has ever written them.

## User & outcome
- **Customers** (SPA): the order details page lists each product by name with its line total, in
  English and Vietnamese. Orders placed before the fix show a translated placeholder instead of a
  wrong name or a $0.00 total.
- **Mango.Web users** (the legacy MVC client of the same API): the same, in English.

Success: after a checkout, `GET /api/orders/{id}` returns each line's product name and unit price,
and the order details page shows them.

## Scope
### In
- `CartCheckedOutEvent.CartDetailsDto` gains `ProductName` and `Price`, the unit price at checkout.
  The change is additive: neither field is `required`.
- ShoppingCart's `CheckoutHandler` fills both from the line's replicated product, using the same
  price the subtotal is computed from.
- Orders' `CreateOrder` stores both on `OrderDetails`, in the existing `product_name` and `price`
  columns.
- `GetOrderById` returns the stored name, or `null` when the line has none; `OrderItemDto.ProductName`
  becomes nullable (OQ-1).
- SPA order details: a line without a name shows a translated placeholder and no line total (OQ-1).
- Mango.Web order details: the same in English (OQ-1).
- Tests: xUnit for each hop, and an e2e spec for the API and the page (run by the lead).

### Out
- Backfilling the 102 existing lines (OQ-2).
- A product image on order lines (OQ-3).
- The orders list page, which shows no lines.
- Price history in Products, or Orders re-checking prices: the event stays authoritative.
- Localising Mango.Web, which is English-only.

## Constraints & assumptions
- **Service boundaries:** Orders cannot read `productdb`, and no migration may reach another
  service's database. The snapshot therefore has to travel in the event.
- **No migration:** `order_details.product_name` (`text NULL`) and `price` (`numeric NOT NULL`)
  already exist.
- **Additive contract:** an older message has no `ProductName` or `Price` and reads as `null` and
  0; a consumer built before the change ignores the extra properties (System.Text.Json's default;
  no `UnmappedMemberHandling` is configured). `CreateOrder` gets no new validation rule, because a
  validation failure dead-letters `CreateOrderCommand` and strands the saga.
- **Deploy order:** an orchestrator older than this change re-serialises the event without the new
  fields, and a ShoppingCart older than it sends none; either way that order's lines get the
  placeholder. Deploy Orders and the orchestrator with or before ShoppingCart, and ship the SPA and
  Mango.Web with Orders: an older client shows a null name as a blank and $0.00 rather than
  "Unknown", without failing. Orders created before the deploy keep their empty lines.
- **A snapshot, not a link:** a later rename or price change in Products does not change a past
  order. That is what an order history should show.
- **Payload size:** the saga's `ContextData` and the outbox rows grow by one name and one price per
  line. Neither is personal or card data.
- **Technical impact, per service:**
  - `Mango.Events`: two properties on `CartCheckedOutEvent.CartDetailsDto`.
  - ShoppingCart.API, `Features/Carts/Checkout/CheckoutHandler`: map `d.Product.Name` and
    `d.Product.Price`. No new query; `Product` is already included.
  - Mango.Orchestrators: none. A unit test pins that the fields survive `ContextData` and the
    outbox's JSON round trip of `CreateOrderCommand`.
  - Orders.API, `Features/Orders/CreateOrder`: set `ProductName` and `Price`.
    `Features/Orders/GetOrderById` and `Dtos/OrderDtos.cs`: a nullable `ProductName`, no fallback
    text. The route, its auth (`ApiScope`) and its owner filter are unchanged.
  - SPA: `types/order.ts`, `pages/OrderDetailsPage/OrderDetailsPage.tsx`, and one new key in
    `locales/en` and `locales/vi`. No new API call, context or hook.
  - Mango.Web: `Models/OrderDto.cs` and `Views/Order/Details.cshtml`.
- **Edge cases:**
  - i18n: the placeholder in EN and VI; product names are server data and not translated.
  - Currency formatting is unchanged: `$` and `toFixed(2)` in the SPA, `{0:c}` in Mango.Web.
  - A delisted product (an `IsDeleted` replica row) still has a name and a price, and checkout
    still prices it, so its line is filled too.
  - Auth is unchanged under both identity providers.

## Open questions
- [x] OQ-1: What should an order line stored without product details show, in the API and in both clients? — owner: lead (acting PO)
- [x] OQ-2: Should the order lines already stored without product details be backfilled? — owner: lead (acting PO)
- [x] OQ-3: Should an order line also carry the product's image? — owner: lead (acting PO)

## Related
- Ticket: `.agent/tickets/BUG-ORDER-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
- Saga: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md)
