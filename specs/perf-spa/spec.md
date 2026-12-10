# SPA performance fixes: search, images, caching, code splitting

**Status:** in-review
**Owner:** lead (acting PO, for the repo owner)
**Last updated:** 2026-12-10

## Problem
Ticket PERF-SPA-001. A read-only audit of the React SPA (`src/UI/mango-ui`) and the legacy
Mango.Web client found nine performance problems. One is a bug: an image whose placeholder also
fails reloads forever. Each finding was checked against the code at `4cb7b1c` before this spec.

1. **One request per keystroke.** `SearchBox` calls `onChange` on every keystroke;
   `useProductsSearchParams.handleSearch` writes it to the URL; `useProducts` (and
   `AdminProductsPage`) build a new `useFetch` cache key from it, and `useFetch` sends a request and
   shows the skeletons for every new key. Typing "pizza" sends five requests and flashes the
   skeleton grid five times, on `/` and on `/admin/products`.
2. **Image fallback loop (bug).** `ProductCard`, `ProductDetailsPage` and `AdminProductsPage` set
   `img.src = placeholder` in `onError` unconditionally. When the placeholder (placehold.co) fails
   too, for example offline or blocked, setting `src` again fires another load and another error:
   **observed** an endless stream of requests per image; **expected** one fallback attempt, then a
   broken image. List images also load eagerly, even far below the fold.
3. **No compression, no long-lived cache.** The SPA container's `nginx.conf` has no `gzip` and no
   cache headers, so the ~520 kB of JS and CSS go uncompressed and browsers revalidate (or
   heuristically cache) the content-hashed files under `/assets/`.
4. **Render-blocking font chain.** `src/index.css` starts with
   `@import url('https://fonts.googleapis.com/...')`: the font stylesheet is found only after the
   app's CSS has downloaded (and, in development, after the JS has run).
5. **Shopper pages in the first-load bundle.** Cart, checkout, confirmation, orders and order
   details are imported eagerly through the `@/pages` barrel, and with them react-hook-form, while
   the admin pages already load on demand.
6. **Vietnamese bundled for everyone.** `src/i18n.ts` imports both locales statically. The
   language always starts as English (`lng: 'en'`, no detector, no stored choice), so every visitor
   downloads ~12.6 kB of Vietnamese they may never use.
7. **Cart refetched on every token renewal.** `CartProvider`'s effect depends on the `user` object,
   which oidc-client-ts replaces on every renewal (`userLoaded` → `setUser`), so the cart and its
   coupon are fetched again each time. Its context value and handlers are recreated on every
   render, so every consumer (the navbar badge, product details, cart, checkout) re-renders with it.
8. **Chat re-renders every row.** `ChatPopup` renders all message rows inline, so each streamed
   chunk and each keystroke in the chat input re-renders and re-formats every earlier message.
9. **Oversized Mango.Web images.** `wwwroot/images/order.PNG` (2.7 MB, a 1446×813 photo, shown on
   the confirmation page) and `mango.png` (84 kB, 930×792, shown 28 px high in the navbar).

**Baseline** (`pnpm --dir src/UI/mango-ui build` at `4cb7b1c`): `index` chunk 318.60 kB /
100.06 kB gzip, shared `components` chunk 197.47 kB / 62.76 kB gzip. (The audit measured 314 kB /
98.7 kB on an earlier master.)

## User & outcome
- **Shoppers** (SPA): search results update once they pause typing, without a skeleton flash per
  letter; the first visit downloads less and in compressed form; returning visits reuse the cached
  bundle; product images below the fold load as they scroll; a failing image no longer burns
  bandwidth and CPU.
- **Admins**: the product admin search behaves the same way.
- **Mango.Web users**: the confirmation page and every page's navbar load far smaller images.

Success: the ACs below, plus a smaller `index` chunk than the baseline.

## Scope
### In
- `SearchBox` debounces its `onChange` (300 ms) and keeps the typed text locally, following changes
  to its `value` that come from outside (the navbar brand link clearing the query, Back/Forward).
  Both pages that use it get the change.
- The three image `onError` handlers swap in the placeholder once. The product list cards and the
  admin product thumbnails get `loading="lazy"` and `decoding="async"`; the details page's main image
  stays eager.
- `nginx.conf`: gzip for text types; `location /assets/` with `expires 1y` and `try_files $uri =404`;
  `expires -1` (`Cache-Control: no-cache`) on `location /`, so a new deployment's `index.html` is
  picked up. No `add_header` in any location, so the server-level security headers keep applying.
- The Inter stylesheet moves from the CSS `@import` to `preconnect` + `<link rel="stylesheet">` in
  `index.html`, as Mango.Web's `_Layout.cshtml` already does.
- Cart, checkout, confirmation, orders and order details become `React.lazy` routes, out of the
  `@/pages` barrel. Before that, every class that one of them shares with another page moves to
  `index.css` in today's cascade order (see Constraints).
- Vietnamese loads on demand: `src/i18n.ts` bundles English only and exports a loader that the
  language selector awaits before it switches.
- `CartProvider` depends on the user id, not the user object, and memoizes its handlers and its
  context value.
- `ChatPopup` renders each message through a memoized row component.
- Mango.Web: `order.PNG` becomes `order.jpg` at the same pixel size; `mango.png` is resized to 2× its
  display height. Re-encoded with System.Drawing (part of Windows PowerShell 5.1 on this machine);
  no tool is installed.
- A new Playwright spec, `tests/e2e/tests/perf-spa.spec.ts`, for the browser-visible ACs. The lead
  runs it; this ticket only typechecks it.

### Out
- Showing the previous results while a new search loads: the skeleton still shows once per settled
  query.
- Aborting superseded requests in `useFetch`.
- A `revalidateAfter` option for `useFetch` (finding 8, optional; decided against, see the ticket).
- Precompressed (`gzip_static`) or Brotli assets; Brotli needs a module the `nginx:alpine` image does
  not ship.
- Self-hosting the font; changing the CSP.
- Lazy-loading the product list or product details pages, which are the landing pages.
- Remembering the chosen language across reloads.
- The `mango.png` copies of Identity.API and OpenIdentity.App (backend services, out of this
  ticket's area).
- Lifting the React 19.2 hold (`.agent/memory/domains/frontend-spa.md`).

## Constraints & assumptions
- **No new dependencies.** Debounce, lazy routes and on-demand locales use React, Vite and i18next
  as they are.
- **Cascade of lazy stylesheets** (frontend-spa memory: a lazy page's CSS loads on first visit and is
  appended after the main stylesheet). Today every shopper page's CSS sits in the main stylesheet in
  barrel order (Cart, Checkout, Confirmation, OrderDetails, Orders, ProductDetails, Products), and
  several classes are shared through that global cascade:
  - `.page-loading` (OrdersPage.css) is used by the routes' `Suspense` fallback and OrderDetailsPage.
  - `.text-danger` and `.summary-row--discount` (CartPage.css) are used by CheckoutPage.
  - `.summary-card`, `.summary-card h3`, `.summary-row`, `.summary-row--total` are defined in
    CartPage.css and partly redefined in CheckoutPage.css and OrderDetailsPage.css; each of the three
    pages renders with the merged result.
  - `.back-link` is defined in OrderDetailsPage.css and ProductDetailsPage.css; both pages' back links
    get the merged result (ProductDetailsPage.css wins where both set a property).
  These rules move, unchanged and in today's relative order, to the end of `index.css`, which loads
  before every page stylesheet. Each page then renders as today whatever was visited first. No
  remaining rule of the same specificity targets those elements, so moving them earlier changes no
  outcome. `.text-success` (identical in ProductCard.css) moves with them.
- **nginx header inheritance:** `expires` is not `add_header`, so a location that sets only
  `expires` still inherits the server-level security headers (nginx comment at the top of the file).
- **CSP:** nginx sets only `script-src`, `object-src`, `base-uri` and `frame-ancestors`; there is no
  `<meta>` CSP and the Vite dev server sends none. A cross-origin stylesheet `<link>` and its fonts
  are not restricted by those directives.
- **Initial language:** always English (`lng: 'en'`, no detector, no stored choice), so no visitor
  starts in Vietnamese and nothing has to load before the first render. If the Vietnamese chunk fails
  to download, the language stays English and the selector shows EN.
- **Auth:** `loadUserInfo` in `auth/authConfig.ts` is unchanged (CheckoutPage reads profile names).
  `user.profile.sub` stays the same across renewals and changes only on sign-in and sign-out.
- **Technical impact** (SPA only for 1–8; Mango.Web for 9; no backend change):
  - Components: `components/SearchBox/SearchBox.tsx`, `components/ProductCard/ProductCard.tsx`,
    `components/Navbar/LanguageSelector.tsx`, `components/ChatPopup/ChatPopup.tsx`.
  - Pages: `pages/ProductDetailsPage/ProductDetailsPage.tsx`,
    `pages/AdminProductsPage/AdminProductsPage.tsx`, `pages/index.ts`, and the CSS of CartPage,
    CheckoutPage, OrdersPage and OrderDetailsPage.
  - App shell: `App.tsx`, `i18n.ts`, `index.css`, `index.html`, `context/CartContext.tsx`.
  - Container: `nginx.conf` (the `Dockerfile` needs no change).
  - Mango.Web: `wwwroot/images/order.jpg` (new), `order.PNG` (removed), `mango.png`,
    `Views/Cart/Confirmation.cshtml`.
  - No API call, route, context or translation key is added; the loading fallback reuses
    `common.loading`.
- **Edge cases:**
  - i18n: no new text. The selector keeps showing the chosen language while Vietnamese downloads.
  - Search: clearing the box sends one request for the unfiltered list; restoring the original text
    before the pause sends none; text typed while the URL updates is kept.
  - Auth under Duende and OpenIddict: unchanged; the cart effect reacts to sign-in and sign-out
    through the user id.
  - Deployments: hashed asset names change with their content, so a year-long cache is safe;
    `index.html` revalidates on every load; a stale page asking for a removed chunk gets a 404, which
    `RouteErrorBoundary` already turns into a Retry.

## Open questions
None. The brief delegated every choice to this ticket; each is recorded under the ticket's
`## Decisions`.

## Related
- Ticket: `.agent/tickets/PERF-SPA-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md),
  [frontend-spa](../../.agent/memory/domains/frontend-spa.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
