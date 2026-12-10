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
- [ ] AC-1: Given the product list (`/`) or the product admin list (`/admin/products`), when the user types a query with less than 300 ms between keystrokes, then the SPA sends one products request, for the full query, about 300 ms after the last keystroke (not one per keystroke), the URL's `search` parameter shows the full query, and the results replace the skeletons once. (lead e2e)
- [ ] AC-2: Given text in the search box, when the query changes from outside the box (the navbar brand link clears it on `/`, or Back/Forward lands on a URL with another `search`), then the box shows the URL's query; and when the user restores the box's original text before the 300 ms pause, no request is sent. (lead e2e)

## Images
- [ ] AC-3: Given a product whose image fails to load and whose placeholder fails too, when the product list, the product details page or the product admin list shows it, then the placeholder is requested at most once per image and the image then stays broken, with no further requests; when only the product image fails, the placeholder shows, as today. (lead e2e)
- [ ] AC-4: Given the product list or the product admin list, when it renders, then each product image has `loading="lazy"` and `decoding="async"`; the product details page's main image has no `loading="lazy"`. (lead e2e)

## Container (nginx)
- [ ] AC-5: Given the container, when a client that sends `Accept-Encoding: gzip` requests `index.html` or a JS or CSS file under `/assets/`, then the response has `Content-Encoding: gzip` and `Vary: Accept-Encoding`. (manual)
- [ ] AC-6: Given the container, when a file under `/assets/` is requested, then the response has `Cache-Control: max-age=31536000` and all five security headers (`Content-Security-Policy`, `X-Frame-Options`, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`); a missing file under `/assets/` answers 404, not `index.html`; and `index.html`, also when served for a client route such as `/orders`, has `Cache-Control: no-cache` and the same five headers. (manual)

## Fonts
- [ ] AC-7: Given the SPA's `index.html`, when it is built, then its head holds `preconnect` hints for `https://fonts.googleapis.com` and `https://fonts.gstatic.com` (the latter `crossorigin`) and a `<link rel="stylesheet">` for the Inter stylesheet, and no stylesheet of the SPA `@import`s Google Fonts; the container's CSP sets no `style-src`, `font-src` or `default-src` that would block it.

## Code splitting
- [ ] AC-8: Given the production build, when it is listed, then the cart, checkout, confirmation, orders and order details pages are separate chunks loaded on demand, and the `index` chunk contains neither their code nor react-hook-form.
- [ ] AC-9: Given a visitor on the product list, when the app first loads, then no cart, checkout, confirmation, orders or order details code is downloaded; when a signed-in shopper then opens one of those pages, its chunk downloads and the translated "Loading..." text shows until the page renders. (lead e2e)
- [ ] AC-10: Given a direct visit or a reload of the cart, checkout, orders, order details or confirmation page, and the product details page before and after visiting order details, when each renders, then it is styled as before this change: the summary card and its rows, the red total and green discount, the back link and the loading text look the same whatever page was visited first. (manual)

## Languages
- [ ] AC-11: Given a first visit (English, the default), when the app loads, then the Vietnamese translations are not downloaded; when the user picks VI in the language selector, they download once and the page switches to Vietnamese; switching to EN and back to VI downloads nothing more. (lead e2e)

## Cart
- [ ] AC-12: Given a signed-in shopper, when the access token is renewed (by the automatic timer or after a `401`), then the SPA does not request the cart or its coupon again; the cart is still loaded on sign-in, cleared on sign-out and reloaded after the shopper changes it. (manual)
- [ ] AC-13: Given `CartProvider`, when it re-renders without a change to the cart state or the language (for example when the auth context loads userinfo), then the context value and its handlers keep their identity, so the navbar's cart badge and the cart pages do not re-render for it. (manual)

## Chat
- [ ] AC-14: Given an open chat with earlier messages, when a reply streams in or the user types in the chat input, then the earlier message rows do not re-render; the rows, their timestamps (English and Vietnamese) and the typing indicator look as before. (manual)

## Mango.Web
- [ ] AC-15: Given Mango.Web, when the confirmation page and the navbar render, then the thank-you image is `images/order.jpg`, 1446×813 like before and at most 300 kB (from 2.7 MB), and the navbar logo `images/mango.png` is at most 10 kB at twice its 28 px display height (from 84 kB); both still show.

## Bundle size
- [ ] AC-16: Given `pnpm --dir src/UI/mango-ui build`, when compared with the baseline at `4cb7b1c` (`index` 318.60 kB / 100.06 kB gzip), then the `index` chunk is smaller, and the ticket records the before and after sizes of every first-load chunk.

## Non-functional
- [ ] Performance: AC-1, AC-8, AC-11 and AC-16 (fewer requests, a smaller first load).
- [ ] Security: the CSP and the other four security headers are unchanged and reach every location of `nginx.conf` (AC-6); no new third-party origin (Google Fonts was already loaded).
- [ ] Accessibility: images keep their `alt` text; the loading fallback is translated text.

## Out of scope (reminder)
- Keeping the previous results on screen while a new search loads; aborting superseded requests.
- A `revalidateAfter` option for `useFetch`.
- Precompressed or Brotli assets; a self-hosted font; a stricter CSP.
- Lazy-loading the product list or product details pages; remembering the language.
- The logo copies in Identity.API and OpenIdentity.App.
