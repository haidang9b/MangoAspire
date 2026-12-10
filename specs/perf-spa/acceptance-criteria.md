# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"The SPA" is `src/UI/mango-ui`. "e2e" is `tests/e2e/tests/perf-spa.spec.ts`, run by the lead
against the AppHost; ACs marked **(lead e2e)** or **(manual)** stay unticked until that run.
"The container" is the SPA image built from `src/UI/mango-ui/Dockerfile` (nginx with
`nginx.conf`), which the AppHost does not run.

## Search
- [x] AC-1: Given the product list (`/`) or the product admin list (`/admin/products`), when the user types a query with less than 300 ms between keystrokes, then the SPA sends one products request, for the full query, about 300 ms after the last keystroke (not one per keystroke), the URL's `search` parameter shows the full query, and the results replace the skeletons once. (lead e2e)
  - Evidence: lead e2e 2026-12-10, Duende, worktree at `7789358`: `pnpm --dir tests/e2e test` -> 93 passed (3.3m), 0 failed, including `perf-spa.spec.ts` "typing a query sends one request, for the whole query, and shows the skeletons once" (`/`: one request for `zzq`, skeleton grid inserted once) and "on the product admin list › typing a query sends one request, for the whole query".
- [x] AC-2: Given text in the search box, when the query changes from outside the box (the navbar brand link clears it on `/`, or Back/Forward lands on a URL with another `search`), then the box shows the URL's query; and when the user restores the box's original text before the 300 ms pause, no request is sent. (lead e2e)
  - Evidence: lead e2e 2026-12-10, Duende, at `7789358`: `pnpm --dir tests/e2e test` -> 93 passed, including `perf-spa.spec.ts` "the box follows the URL: the brand link clears it, Back and Forward restore it" and "deleting what was typed before the pause sends nothing".

## Images
- [x] AC-3: Given a product whose image fails to load and whose placeholder fails too, when the product list, the product details page or the product admin list shows it, then the placeholder is requested at most once per image and the image then stays broken, with no further requests; when only the product image fails, the placeholder shows, as today. (lead e2e)
  - Evidence: lead e2e 2026-12-10, Duende, at `7789358`: `pnpm --dir tests/e2e test` -> 93 passed, including `perf-spa.spec.ts` "a failing placeholder stops being requested, on the list and on the details page", "on the product admin list › thumbnails load lazily and a failing placeholder stops being requested" (total placeholder requests unchanged over 2 s and at most one per image; URLs are not unique per image, so no per-URL count) and "a broken image shows the placeholder".
- [x] AC-4: Given the product list or the product admin list, when it renders, then each product image has `loading="lazy"` and `decoding="async"`; the product details page's main image has no `loading="lazy"`. (lead e2e)
  - Evidence: lead e2e 2026-12-10, Duende, at `7789358`: `pnpm --dir tests/e2e test` -> 93 passed, including `perf-spa.spec.ts` "list images load lazily; the details image does not" and the admin thumbnails test above.

## Container (nginx)
- [x] AC-5: Given the container, when a client that sends `Accept-Encoding: gzip` requests `index.html` or a JS or CSS file under `/assets/`, then the response has `Content-Encoding: gzip` and `Vary: Accept-Encoding`. (manual)
  - Evidence: lead 2026-12-10, `docker build` of `src/UI/mango-ui` at `7789358`, run on port 18089, `curl` with `Accept-Encoding: gzip`: `/` and `/orders` -> 200, `Content-Encoding: gzip`, `Vary: Accept-Encoding`; `/assets/index-DKK4eVjK.js` -> 200, `Content-Encoding: gzip`, `Vary: Accept-Encoding` (199,398 B raw, 62,561 B gzip). `Vary` was absent only on the 404 for `/assets/does-not-exist.js`, which has no gzip body.
- [x] AC-6: Given the container, when a file under `/assets/` is requested, then the response has `Cache-Control: max-age=31536000` and all five security headers (`Content-Security-Policy`, `X-Frame-Options`, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`); a missing file under `/assets/` answers 404, not `index.html`; and `index.html`, also when served for a client route such as `/orders`, has `Cache-Control: no-cache` and the same five headers. (manual)
  - Evidence: lead 2026-12-10, same container and `curl` run: `/assets/index-DKK4eVjK.js` -> `Cache-Control: max-age=31536000`; `/` and `/orders` -> `Cache-Control: no-cache`; `/assets/does-not-exist.js` -> 404, not `index.html`; all five security headers present on every one of these responses, the 404 included.

## Fonts
- [x] AC-7: Given the SPA's `index.html`, when it is built, then its head holds `preconnect` hints for `https://fonts.googleapis.com` and `https://fonts.gstatic.com` (the latter `crossorigin`) and a `<link rel="stylesheet">` for the Inter stylesheet, and no stylesheet of the SPA `@import`s Google Fonts; the container's CSP sets no `style-src`, `font-src` or `default-src` that would block it.
  - Evidence: `pnpm --dir src/UI/mango-ui build` -> "built in 371ms"; `grep -n "fonts.g" src/UI/mango-ui/dist/index.html` -> lines 8-10: `<link rel="preconnect" href="https://fonts.googleapis.com" />`, `<link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />`, `<link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700;800&display=swap" />`. `grep -rn "@import" src/UI/mango-ui/src` -> no output. `grep -n "Content-Security-Policy" src/UI/mango-ui/nginx.conf` -> line 14, `script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'self'` only; `grep -n "http-equiv" src/UI/mango-ui/index.html` -> no output (no `<meta>` CSP).

## Code splitting
- [x] AC-8: Given the production build, when it is listed, then the cart, checkout, confirmation, orders and order details pages are separate chunks loaded on demand, and the `index` chunk contains neither their code nor react-hook-form.
  - Evidence: re-run after the code-review fixes: `pnpm --dir src/UI/mango-ui build` lists `CartPage-C8IqlU5D.js` 3.69 kB, `CheckoutPage-DndfQOwr.js` 5.58 kB, `ConfirmationPage-CoRJX4tW.js` 0.69 kB, `OrdersPage-DoHl7agb.js` 3.35 kB, `OrderDetailsPage-BIUgYhGz.js` 3.86 kB, and `index.esm-C28fPtG4.js` 34.69 kB (react-hook-form). `grep -c shouldUnregister dist/assets/index-DKK4eVjK.js` -> `0`; `grep -l shouldUnregister dist/assets/*.js` -> `index.esm-C28fPtG4.js` only; `grep -l` for `cart-page__title`, `checkout-submit-btn`, `orders-grid`, `order-details-page`, `confirmation-page` -> each only in its own page chunk. `dist/index.html` modulepreloads only `rolldown-runtime`, `routes`, `hooks`, `PageMetadata`, `components`; `index.esm` appears in the index chunk only in Vite's preload map for the lazy chunks, not as an `import`.
- [ ] AC-9: Given a visitor on the product list, when the app first loads, then no cart, checkout, confirmation, orders or order details code is downloaded; when a signed-in shopper then opens one of those pages, its chunk downloads and the translated "Loading..." text shows until the page renders. (lead e2e)
  - Not achievable as approved: react-router v7 runs in-app navigation in a transition, so the old page stays until the chunk arrives; superseded by AC-17.
  - Download part passed (stays unticked as a whole): lead e2e 2026-12-10, Duende, at `7789358`, `perf-spa.spec.ts` "the catalogue loads without the shopper pages; the cart downloads its page when opened" passed (no shopper page module or react-hook-form on `/`; the cart page's module requested only when opened).
- [ ] AC-10: Given a direct visit or a reload of the cart, checkout, orders, order details or confirmation page, and the product details page before and after visiting order details, when each renders, then it is styled as before this change: the summary card and its rows, the red total and green discount, the back link and the loading text look the same whatever page was visited first. (manual)
  - Partly proven, rest manual: lead e2e 2026-12-10, Duende, at `7789358`, `perf-spa.spec.ts` "the product details back link is styled without visiting an order" (`font-weight` 500, `display` inline-block) and "a direct visit shows the styled, translated loading fallback until the page has downloaded" (`min-height` 400px) passed. Still to check by eye: the summary card and rows, the red total and green discount, and the checkout button on direct visits.

## Languages
- [x] AC-11: Given a first visit (English, the default), when the app loads, then the Vietnamese translations are not downloaded; when the user picks VI in the language selector, they download once and the page switches to Vietnamese; switching to EN and back to VI downloads nothing more. (lead e2e)
  - Evidence: lead e2e 2026-12-10, Duende, at `7789358`: `pnpm --dir tests/e2e test` -> 93 passed, including `perf-spa.spec.ts` "a first visit downloads no Vietnamese; picking VI downloads it once"; the existing language specs (`language.spec.ts` and the Vietnamese cases in other specs) passed too.

## Cart
- [ ] AC-12: Given a signed-in shopper, when the access token is renewed (by the automatic timer or after a `401`), then the SPA does not request the cart or its coupon again; the cart is still loaded on sign-in, cleared on sign-out and reloaded after the shopper changes it. (manual)
- [ ] AC-13: Given `CartProvider`, when it re-renders without a change to the cart state or the language (for example when the auth context loads userinfo), then the context value and its handlers keep their identity, so the navbar's cart badge and the cart pages do not re-render for it. (manual)

## Chat
- [ ] AC-14: Given an open chat with earlier messages, when a reply streams in or the user types in the chat input, then the earlier message rows do not re-render; the rows, their timestamps (English and Vietnamese) and the typing indicator look as before. (manual)

## Mango.Web
- [ ] AC-15: Given Mango.Web, when the confirmation page and the navbar render, then the thank-you image is `images/order.jpg`, 1446×813 like before and at most 300 kB (from 2.7 MB), and the navbar logo `images/mango.png` is at most 10 kB at twice its 28 px display height (from 84 kB); both still show.
  - Files proven, display still open (manual): System.Drawing reads `order.jpg` as `1446x813 Format24bppRgb 287354 bytes` (was `order.PNG`, 2,724,629 bytes) and `mango.png` as `66x56 Format32bppArgb 3211 bytes` (was 84,541 bytes); `Views/Cart/Confirmation.cshtml` references `/images/order.jpg`; `dotnet build src/UI/Mango.Web/Mango.Web.csproj --no-incremental` -> 0 errors, no warning in `Confirmation.cshtml`.

## Bundle size
- [x] AC-16: Given `pnpm --dir src/UI/mango-ui build`, when compared with the baseline at `4cb7b1c` (`index` 318.60 kB / 100.06 kB gzip), then the `index` chunk is smaller, and the ticket records the before and after sizes of every first-load chunk.
  - Evidence: re-run after the code-review fixes: `pnpm --dir src/UI/mango-ui build` -> `dist/assets/index-DKK4eVjK.js 199.39 kB │ gzip: 62.71 kB` (baseline 318.60 / 100.06). First-load JS (the entry plus its modulepreloads in `dist/index.html`): 458.05 kB / 146.52 kB gzip, from 516.79 kB / 163.24 kB; first-load CSS 22.46 kB / 5.81 kB gzip, from 31.56 kB / 7.37 kB. Every chunk is listed in the ticket's Session Log.

## Added after approval (pending the owner's approval)
- [ ] AC-17: Given a shopper does a direct visit or reload of a lazy shopper page, when its chunk is still downloading, then the translated 'Loading...' fallback shows, styled, until the page renders; on in-app navigation the chunk downloads on open and the current page stays until it arrives. (lead e2e)
  - Added at code review on 2026-12-10 to supersede AC-9's second half; **PENDING** the repo owner's approval (the lead is asking), so it stays unticked.
  - Passed, to tick once approved: lead e2e 2026-12-10, Duende, at `7789358`, `perf-spa.spec.ts` "a direct visit shows the styled, translated loading fallback until the page has downloaded" (orders module held: "Loading..." with `min-height` 400px and no "Your Orders" heading, then the heading after release) and "the catalogue loads without the shopper pages; the cart downloads its page when opened" passed.

## Non-functional
- [x] Performance: AC-1, AC-8, AC-11 and AC-16 (fewer requests, a smaller first load).
  - Evidence: AC-1 and AC-11 by lead e2e (`pnpm --dir tests/e2e test` -> 93 passed at `7789358`), AC-8 and AC-16 by `pnpm --dir src/UI/mango-ui build` (first-load JS 458.05 kB / 146.52 kB gzip, from 516.79 / 163.24).
- [x] Security: the CSP and the other four security headers are unchanged and reach every location of `nginx.conf` (AC-6); no new third-party origin (Google Fonts was already loaded).
  - Evidence: lead `docker build` + `curl` 2026-12-10 at `7789358`: all five headers on `/`, `/orders`, `/assets/index-DKK4eVjK.js` and the `/assets/does-not-exist.js` 404. `git diff 4cb7b1c -- src/UI/mango-ui/nginx.conf` adds no `add_header` and leaves the CSP line unchanged; Google Fonts moved from `index.css` to `index.html`, same origins.
- [ ] Accessibility: images keep their `alt` text; the loading fallback is translated text.
  - Not ticked: `alt` is kept (`grep -n "alt=" ProductCard.tsx ProductDetailsPage.tsx AdminProductsPage.tsx Confirmation.cshtml` -> `alt={product.name}`, `alt={product.name}`, `alt={p.name}`, `alt="Thank you"`), and e2e saw "Loading..." from `common.loading`; the Vietnamese fallback text was not checked.

## Out of scope (reminder)
- Keeping the previous results on screen while a new search loads; aborting superseded requests.
- A `revalidateAfter` option for `useFetch`.
- Precompressed or Brotli assets; a self-hosted font; a stricter CSP.
- Lazy-loading the product list or product details pages; remembering the language.
- The logo copies in Identity.API and OpenIdentity.App.
