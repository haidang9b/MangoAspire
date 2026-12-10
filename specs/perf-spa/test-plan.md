# Test plan

## Coverage strategy
Everything except AC-15 is SPA code or its container; AC-15 is two Mango.Web image files and one
Razor view. There is no Unit (xUnit) or Integration coverage: the SPA has no test runner, and no
backend changes.

- **Lint/Build** is `pnpm --dir src/UI/mango-ui lint` and `build`, plus a search or listing over the
  build output or the source where an AC is about its shape: the chunks the build emits (AC-8,
  AC-16), the built `index.html` and the CSS (AC-7), the image files' size and dimensions (AC-15).
  `pnpm --dir tests/e2e typecheck` compiles the new spec. `dotnet build
  src/UI/Mango.Web/Mango.Web.csproj` compiles the changed view (AC-15).
- **Manual** covers everything that needs a browser or the container. Where the box below is
  marked, the lead's run decides the AC:
  - ACs marked **(lead e2e)** in `acceptance-criteria.md` are automated in
    `tests/e2e/tests/perf-spa.spec.ts`, new in this ticket, which the lead runs against the AppHost
    (Vite dev server). The spec counts requests with `page.on('request')` and fakes image failures
    with `page.route`.
  - The container ACs (AC-5, AC-6) need the image built and run (`docker build` then `curl -I`
    with and without `Accept-Encoding: gzip` on `/`, `/orders`, an `/assets/` file and a missing
    `/assets/` file). Docker is not running on this machine and running a downloaded portable
    nginx was not permitted, so the agent only checked the configuration against the nginx
    documentation; the lead's run decides AC-5 and AC-6.
  - **Lead run 2026-12-10 at `7789358`:** e2e under Duende, 93 passed, 0 failed, all 12
    `perf-spa.spec.ts` tests included; the container built and checked with `docker build` and
    `curl` (port 18089). Only a Duende e2e run was reported.
  - AC-10, AC-12, AC-13 and AC-14 need eyes or React DevTools (styles, re-renders, the requests
    after a silent renewal). The e2e spec pins two of AC-10's cases: the product details back link's
    `font-weight`/`display` without visiting an order, and the styled loading fallback on a direct
    visit to `/orders`.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |              |             |     x      |   x    |
| AC-2  |              |             |     x      |   x    |
| AC-3  |              |             |     x      |   x    |
| AC-4  |              |             |     x      |   x    |
| AC-5  |              |             |            |   x    |
| AC-6  |              |             |            |   x    |
| AC-7  |              |             |     x      |        |
| AC-8  |              |             |     x      |        |
| AC-9  |              |             |     x      |   x    |
| AC-10 |              |             |     x      |   x    |
| AC-11 |              |             |     x      |   x    |
| AC-12 |              |             |     x      |   x    |
| AC-13 |              |             |     x      |   x    |
| AC-14 |              |             |     x      |   x    |
| AC-15 |              |             |     x      |   x    |
| AC-16 |              |             |     x      |        |
| AC-17 |              |             |     x      |   x    |

## Scenarios
- **Priority 1 (main flow):**
  - e2e: on `/`, type "zzq" one key every 50 ms: exactly one products request carries `search=`,
    for `zzq`, the skeleton grid is inserted once, and the URL reads `?search=zzq` (AC-1). The same
    request count on `/admin/products` as the admin (AC-1).
  - e2e: a first visit to `/` downloads no Vietnamese locale (dev module or production
    `translation-*.js` chunk) and no cart, checkout, confirmation, orders or order details module;
    switching to VI downloads the locale once, shows "Đăng nhập", and EN → VI again downloads
    nothing (AC-9 download part, AC-11).
  - e2e, as the customer: from `/`, open the cart through the navbar: its module downloads then and
    the cart page renders (AC-9 download part, AC-17). A direct visit to `/orders` with its module
    request held until the checks are done shows the Suspense fallback "Loading..." with
    `min-height: 400px` (OrdersPage's own loading state cannot stand in for it, since the page's
    module has not arrived); then the module is released and "Your Orders" shows (AC-17, AC-10).
  - Build: the chunk list shows one chunk per lazy shopper page; `grep -c shouldUnregister` on the
    `index` chunk is 0 (AC-8); the `index` chunk is smaller than 318.60 kB (AC-16).
- **Priority 2 (functional):**
  - e2e: open `/?search=zzq`, click the navbar brand: the box is empty and the URL has no
    `search`; Back shows `zzq` again in the same mounted page, Forward clears it (AC-2). Type a
    letter and delete it within 300 ms: no products request (AC-2).
  - e2e: the first product card's image and the admin thumbnails have `loading="lazy"` and
    `decoding="async"`; the product details image has no `loading` attribute (AC-4).
  - Built `dist/index.html` holds the preconnect and stylesheet links; `grep -r "@import"` over
    `src/UI/mango-ui/src` finds no Google Fonts import (AC-7).
  - Manual, container: the headers listed under AC-5 and AC-6.
  - Manual: sign in, open DevTools' network tab, wait for a silent renewal (or force one with a
    `401`): no `GET /api/cart` follows; add a product: the cart reloads; sign out: the badge clears
    (AC-12).
- **Priority 3 (unhappy / edge):**
  - e2e: product images and placehold.co both answer 404: on `/`, on a product's details page and
    on `/admin/products`, the total of placeholder requests stops growing (unchanged over 2 s after
    a 1 s settle) and is at most the number of images on the page. Placeholder URLs are not unique
    per image (the admin one uses the name's first letter), so no per-URL count (AC-3).
  - Manual: Vietnamese chunk blocked in DevTools: picking VI leaves the page and the selector in
    English, with an error in the console.
- **Priority 4 (UI):**
  - Manual: reload each of `/cart`, `/checkout`, `/orders`, `/orders/{id}`, `/confirmation`, and
    open a product's details page before and after visiting an order's details: same look as on
    `master` (AC-10).
  - Manual, React DevTools Profiler with "highlight updates": a streamed chat reply and typing in
    the chat input re-render only the last row (AC-14); a userinfo load does not re-render the
    navbar badge (AC-13).
  - Manual, Mango.Web: the confirmation page's image and the navbar logo still show, sharp at their
    display size (AC-15).

## Risks
- The e2e request counts run against the Vite dev server, which serves each module as its own file
  (`/src/pages/CartPage/CartPage.tsx`, `/src/locales/vi/translation.json`); the production build
  names chunks differently. The spec matches the dev URLs; AC-8 and AC-16 check the production
  chunks from the build output.
- The debounce test types with a fixed 50 ms gap and waits 1 s after the last key; a heavily loaded
  machine that stalls the page for 300 ms between keys would send a second request and fail the
  test rather than pass it wrongly.
- The container ACs depend on a manual run: the AppHost serves the SPA through Vite, not nginx.
- AC-10 is a visual comparison. The CSS move is mechanical (same rules, same relative order), and
  the reasoning is in `spec.md`; a selector missed by the search would show as an unstyled element
  on a direct visit.
