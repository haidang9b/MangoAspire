# End-to-end checks (`tests/e2e`)

Playwright tests that drive the **running** stack: the SPA in a real browser, the gateway, the
identity provider's login page, RabbitMQ and the checkout saga. They don't start anything
themselves.

## Run

1. Start the stack and wait until the SPA (`http://localhost:5173`) and the gateway
   (`https://localhost:7000`) answer:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-app.ps1
   ```

   Either identity provider works: both create the same seed accounts and login form.
2. From the repo root, in a second terminal:

   ```powershell
   pnpm install --dir tests/e2e
   pnpm --dir tests/e2e test          # run everything
   pnpm --dir tests/e2e typecheck     # strict TypeScript, no browser needed
   pnpm --dir tests/e2e report        # open the last HTML report
   ```

The browser is the installed Microsoft Edge (`channel: msedge`), so nothing is downloaded. To use
Playwright's Chromium instead, run `pnpm --dir tests/e2e exec playwright install chromium` once
and set `E2E_BROWSER_CHANNEL=chromium`.

## What runs

| File | Covers |
|---|---|
| `tests/auth.setup.ts` | Logs in as the seed admin and customer; saves each role's cookies and the SPA's sessionStorage (its OIDC user) to `.auth/` (git-ignored). Playwright's storage state leaves sessionStorage out, so specs that open signed-in pages import `test` from `support/fixtures.ts`, which restores it. |
| `tests/auth-logout.spec.ts` | SEC-DEPS-003: signs in as the seed customer in its own empty browser context (the saved `.auth/` sessions are untouched), signs out from the SPA and lands back on it signed out; signing in again asks for credentials. On Duende it also checks that the valid `id_token_hint` skips the "Would you like to logout?" prompt and that the signed-out page links back to the SPA's post-logout URI; on OpenIddict it confirms that provider's own sign-out prompt. |
| `tests/identity-pages.spec.ts` | REFACTOR-VSA-001: signed out, in its own empty browser context, opens the identity provider's login page through the SPA's Login button and its register page through "Create an account"; checks each form's fields and that no request to the provider's own origin failed (4xx, 5xx or a network failure). Other origins are ignored (Identity.API's CSP blocks its CDN Bootstrap and fonts, a known separate issue). Submits nothing, so no account is created; the test names the provider it ran against in an annotation. |
| `tests/language.spec.ts` | SEC-DEPS-003: signed out, the navbar language selector switches the SPA from English to Vietnamese and back (the Login button and the selector's own label follow each switch). |
| `tests/checkout-health.spec.ts` | CHECKOUT-HEALTH-001: 401 / 403 / 200 on `/api/checkout-health`, a real checkout through the cart reaching *payment succeeded*, an over-stock checkout recorded as failed at stock reservation that gives the customer the cart back (REL-SAGA-002), the admin dashboard matching the API (including the timed-out bucket), the customer redirect. |
| `tests/coupons.spec.ts` | COUPON-ADMIN-001: 401 / 403 on the admin coupon endpoints, and a lookup by code that refuses anonymous callers (401) and answers a signed-in shopper (SEC-AUTH-002); create, duplicate and malformed codes, discount and status changes through the API; a coupon deactivated after it was applied is refused at checkout and on re-apply; the `/admin/coupons` page (create, edit, deactivate, reactivate; malformed codes, extra decimals and duplicate codes caught in the form without a request, in English and Vietnamese) and the customer redirect. |
| `tests/coupon-limits.spec.ts` | BUG-COUPON-001: a coupon worth the whole cart is refused at checkout and the cart is kept; a zero-total payment is declined and the saga gives the stock back; a once-per-customer coupon works once; two shoppers racing for the last use, where exactly one wins; a checkout whose saga fails gives the use back; an expired coupon is unknown to the lookup and refused by the cart. Also the limits through the admin API and the `/admin/coupons` form, the "Expired" status in English and Vietnamese, and that the gateway doesn't route the redemption endpoint. |
| `tests/order-details.spec.ts` | BUG-ORDER-001: after a real checkout of 2 units through the cart, `GET /api/orders/{id}` returns the line with the product's name and unit price (adding up to the order total), and the SPA's `/orders/{id}` shows the name and line total in English and Vietnamese. A `CartCheckedOutEvent` in the shape sent before the fix (no name or price on its line) still creates its order; the API returns `productName: null` and a price of 0, the SPA shows "Product details unavailable" / "Không có thông tin sản phẩm" and N/A instead of a line total, and Mango.Web, signed in as the customer in its own empty browser context, shows the English placeholder and N/A. |
| `tests/regressions.spec.ts` | The lazy-loaded admin products page, the error boundary when an admin chunk fails to download, `.text-center` on the order-details error state, Mango.Web's Refit clients. |
| `tests/mango-web.spec.ts` | REFACTOR-VSA-001: signs in to Mango.Web (`E2E_WEB_URL`) as the seed admin in its own empty browser context; the home page, product list and product create form load with no uncaught exception, console error (a missed image is left to the request checks) or failed script request, and jQuery 3.7.1, site.js's datetimepicker plugin, the Bootstrap bundle and jquery-validation with unobtrusive are defined. Submitting the empty create form shows a validation message and sends no POST. No view uses the datetimepicker itself (checkout has a native `datetime-local`). |
| `tests/token-audience.spec.ts` | SEC-AUTH-002: the SPA's access token names all six API audiences (run once per identity provider), and Orders accepts it through the gateway. |
| `tests/product-sync.spec.ts` | REFACTOR-CDC-001: an admin price change reaches the shopper's cart within 15 s through the outbox and a sync event; `POST /api/products/snapshots` answers 200 to an admin, 403 to a customer and 401 to an anonymous caller; the old CDC snapshot route is gone. |
| `tests/chat-switch.spec.ts` | CHAT-SWITCH-001: `/api/chat/status` (401 anonymous, 200 signed in); an admin turning chat off hides the bubble and makes `POST /api/chat` answer 503 `chat_disabled`, and turning it on brings the bubble back; a message sent from a window that was already open shows "Chat is currently turned off"; the switch's label on `/admin/settings` in English and Vietnamese. |
| `tests/low-stock.spec.ts` | LOW-STOCK-001: `/api/settings` through the gateway (401 anonymous, 403 customer, admin only) and the admin-only `/api/products/stock-levels` (401 anonymous, 403 customer since SEC-AUTH-002; whole catalogue, lowest first, strictly-below flag, 400 on invalid values), the inventory chart against the API (bars, threshold line, summary, "Low stock" icon and text on exactly the low rows), a direct visit styled, 375 px, Vietnamese labels, saving the threshold and seeing it on Inventory at once, the inline rule in EN and VI, a non-400 save failure, and the customer redirect. |
| `tests/cart-toast.spec.ts` | CART-TOAST-001 and BUG-TOAST-001: Add to Cart on the product page shows a toast. Success with quantity, name and a View cart link that opens `/cart`; a refused add and a 503 give the error toast; the close button; the 3 s / 5 s timers on a paused `page.clock`; hover and focus pause them, but a toast that appears under a resting pointer still closes; three toasts at most, newest at the bottom, each on its own timer; placement in the bottom-left corner above 900 px and above the chat button below that, over the open chat window; Vietnamese; an odd product name shown as text; navigation keeps the toast; signed out, the click starts sign-in with no toast. In four laptop windows, one to three toasts leave **Add to Cart** and the cart page's **Proceed to Checkout** free, and four quick mouse clicks send four adds; at 481-900 px a click on the middle of either button reaches it. Fakes the product and `POST /api/carts` with `page.route`, so stock doesn't matter; one test adds to the real cart and empties the customer's cart before and after. |
| `tests/perf-spa.spec.ts` | PERF-SPA-001: a product search sends one request after a pause in typing and the box follows the URL; list images load lazily, and a broken image shows a placeholder that is not requested for ever; the Vietnamese texts and the shopper pages download only when needed, with a styled loading fallback. |
| `tests/spa-code-quality.spec.ts` | SPA-DEBT-001, faking gateway and identity-provider answers with `page.route`: parallel 401s cost one refresh-token request and all retry; the automatic renewal timer and in-flight 401s share one refresh; a refused refresh token (`invalid_grant`) signs the tab out in place on a public page, and on a protected page signs in again through the provider's session cookie and comes back; an API that refuses every token gets one renewal, not a loop; an unreachable token endpoint, a 503, `server_error` and `temporarily_unavailable` keep the session with one refresh attempt; a chat message refused with 401 is sent once more after one renewal (canned reply, no language model); a page's load error follows the language switch; opening the chat loads its history once, and opening the cart page reloads the cart (CI-GATE-001); the chat placeholder in English and Vietnamese; the catalogue, product, cart, checkout validation (no order is placed), orders, confirmation, chat and the product admin list, form and delete dialog (cancelled) in Vietnamese, with no raw keys; a render error in the navbar shows the app-wide Reload page. Adds one product to the customer's cart and empties the cart afterwards. |

The saga tests compare the counters before and after, so they run one at a time and expect nobody
else to check out meanwhile.

## Side effects on the local dev data

The tests use the seed **customer** account and change real data:

- each run empties that customer's cart, then places one order for 1 unit of the first product in
  stock (stock goes down by 1);
- the over-stock case publishes a `CartCheckedOutEvent` straight to the `carts.events` exchange
  (the cart rejects more than the stock up front), which creates a cancelled order; the failed
  checkout restores that product into the customer's cart (capped at 100), and the test empties the
  cart again afterwards;
- the order-details tests place two more completed orders: 2 units through the cart, and 1 unit
  from a `CartCheckedOutEvent` published without product names or prices (stock goes down by 3 in
  all). Each waits until its saga is Completed (payment succeeded goes up by one);
- the checkout-health counters for checkouts, payment succeeded and each failure bucket only ever
  grow; "order created" and "stock reserved" can go down when the saga timeout sweeper moves a
  running saga to `TimedOut` (it then counts as checked out only), so the saga tests allow one less
  per timeout that happened during the test;
- coupons cannot be deleted, so each run adds a few `E2E…` coupons. Every test leaves the ones it
  made inactive, so they can't be applied to a cart. The cart test also empties the customer's cart;
- the coupon-limit tests place two more completed orders of 1 unit, one of them possibly as the seed
  **admin**, whose cart they also empty. Two more checkouts fail on purpose and leave a cancelled
  order each; one of these sets a product's stock to 0 first and puts it back;
- the product-sync tests change one product's price and put it back, and publish a full catalogue
  snapshot;
- the chat-switch tests turn chat off for the whole store and always turn it back on;
- the SPA-DEBT-001 Vietnamese walk adds one product to the customer's cart and empties the cart
  afterwards; its tests that really renew a session (parallel 401s, the timer, the loop, the chat)
  sign the customer in on their own, so they never redeem the refresh token the setup run saved
  for every spec (OpenIddict rotates refresh tokens and revokes one that is redeemed twice);
- the low-stock tests change the store-wide reorder threshold (`inventory.reorder_threshold`) to
  make some products low, and put back the value they found after each test.

Payment failures are not covered here: they need `PaymentOptions:PaymentSucceeded=false` in
Payments.API. The xUnit tests in `tests/Services/Mango.Orchestrators.Tests` cover that path.

Saga timeouts are not covered either: the default timeout is 15 minutes. To check one by hand, start
the orchestrator with `SagaTimeout__Timeout=00:00:30` and get a saga stuck (see
`docs/CHECKOUT_SAGA.md`, Timeouts); `tests/Services/Mango.Orchestrators.Tests` covers each stuck state.

## Settings

The accounts and the RabbitMQ password default to the committed local-dev values, read from
`src/Services/OpenIdentity.App/appsettings.json` (`SeedUsers`, which Identity.API shares; the
passwords are in its `appsettings.Development.json`) and `src/Mango.AppHost/appsettings.json`
(`Parameters`), so they can't drift.

Every URL must point at this machine. The suite places real orders, so it refuses any other host
unless `E2E_ALLOW_REMOTE=1` is set.

| Variable | Default |
|---|---|
| `E2E_SPA_URL` | `http://localhost:5173` |
| `E2E_GATEWAY_URL` | `https://localhost:7000` |
| `E2E_WEB_URL` | `https://localhost:7188` (Mango.Web) |
| `E2E_RABBITMQ_URL` | `http://localhost:15672` (management API) |
| `E2E_RABBITMQ_USER` / `E2E_RABBITMQ_PASSWORD` | `guest` / the AppHost's `rabbitmq-password` parameter |
| `E2E_ALLOW_REMOTE` | unset: only localhost targets are allowed |
| `E2E_ADMIN_USER` / `E2E_ADMIN_PASSWORD` | the `SeedUsers:Admin` account |
| `E2E_CUSTOMER_USER` / `E2E_CUSTOMER_PASSWORD` | the `SeedUsers:Customer` account |
| `E2E_BROWSER_CHANNEL` | `msedge` |
