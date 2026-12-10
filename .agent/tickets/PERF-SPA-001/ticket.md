---
id: PERF-SPA-001
kind: bug
status: awaiting_approval
priority: normal
createdUtc: 2026-12-10T13:36:33Z
updatedUtc: 2026-12-10T21:00:00Z
completedUtc: null
tags: [spa, performance, nginx, i18n, mango-web]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# PERF-SPA-001 — SPA performance fixes: debounced search, image fallback loop, caching, code splitting

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/perf-spa/` — the failure, the acceptance criteria for the fix and the test plan live there.

From a read-only frontend performance audit, handed over by the lead on 2026-12-10 with nine
findings; the lead verified 1, 2, 3 and 9. Kind `bug` because finding 2 (the image fallback loop) is
a bug; the other eight are performance fixes that change what users see, so the spec is written
either way.

### Repro
Each finding was re-checked against the code at `4cb7b1c`:

1. Search: `SearchBox.tsx:21` calls `onChange` per keystroke → `useProductsSearchParams.ts:30-31`
   writes the URL → `useProducts.ts:29` / `AdminProductsPage.tsx:31` derive a new cache key →
   `useFetch.ts:114-121` sets `isLoading` and fetches per key. Typing "pizza" = 5 requests, 5
   skeleton flashes.
2. Image loop: `ProductCard.tsx:22`, `ProductDetailsPage.tsx:75`, `AdminProductsPage.tsx:148` set
   `src = placeholder` on every `error`. With placehold.co unreachable, each image requests it
   forever (observed); expected: one attempt.
3. nginx: `nginx.conf` has no `gzip` and no `expires`/`Cache-Control`.
4. `src/index.css:1` `@import`s Google Fonts.
5. `App.tsx:10-18` imports the five shopper pages through the `@/pages` barrel; react-hook-form
   (CheckoutPage) is in the `index` chunk (`grep -c shouldUnregister` on it: 12).
6. `src/i18n.ts:5` imports `vi/translation.json` (12.6 kB) statically; `lng: 'en'`, no detector,
   no stored preference.
7. `CartContext.tsx:79` effect deps `[user, tick, api, cartService]`; `AuthContext` calls
   `setUser(u)` on every `userLoaded` (renewal); `:136-147` builds a new value object per render.
8. `ChatPopup.tsx:163-187` renders rows inline; `useFetch` refetches catalog types on every mount.
9. Mango.Web `wwwroot/images/order.PNG` 2,724,629 bytes (1446×813 photo, no transparency);
   `mango.png` 84,541 bytes (930×792), CSS height 28 px.

Baseline build at `4cb7b1c`: `index` 318.60 kB / 100.06 kB gzip, `components` 197.47 kB /
62.76 kB gzip, `index` CSS 18.38 kB, `components` CSS 13.18 kB.

### Root cause
1. No debounce between the input and the URL-driven fetch.
2. The `onError` handler has no "already fell back" guard.
3. The container config predates any performance tuning.
4. A CSS `@import` serialises the font stylesheet behind the app's CSS.
5. Only the admin pages were split (CHECKOUT-HEALTH-001).
6. Both locales passed as `resources` to `i18n.init`.
7. The effect keys on an object whose identity changes on renewal; no memoization.
8. No row memoization.
9. Unoptimised source assets committed as-is.

### Fix
1. `SearchBox`: local text state, 300 ms debounce, follows external `value` changes; it ignores the
   echo of its own update, so a key typed while the URL updates is kept.
2. Each `onError` swaps in the placeholder only if the `src` attribute is not already the
   placeholder. `loading="lazy"` + `decoding="async"` on `ProductCard` and the admin thumbnails.
3. `nginx.conf`: `gzip on` for text types (`gzip_vary`, `gzip_min_length 1024`,
   `gzip_comp_level 5`); `location /assets/` with `expires 1y` and `try_files $uri =404`;
   `expires -1` on `location /`. Only `expires`, never `add_header`, in a location.
4. `index.html`: two `preconnect` links and the stylesheet link; drop the `@import`.
5. Move the shared shopper-page rules to the end of `index.css` in today's order (spec,
   Constraints), then `React.lazy` the five pages in `App.tsx` and drop them from `pages/index.ts`.
6. `i18n.ts` bundles English and exports `loadLanguage()` (dynamic import of the VI JSON plus
   `addResourceBundle`); `LanguageSelector` awaits it, then `changeLanguage`. It shows the picked
   language while loading.
7. `CartProvider`: effect on `userId = user?.profile.sub`; `useCallback` handlers; `useMemo` value.
8. `ChatPopup`: memoized `ChatMessageRow`; `revalidateAfter` skipped (Decisions).
9. System.Drawing (Windows PowerShell 5.1): `order.PNG` → `order.jpg` (quality 72, same size;
   no pixel is transparent), `Confirmation.cshtml` updated; `mango.png` resized to 56 px high.

### Regression test
- New `tests/e2e/tests/perf-spa.spec.ts` (lead runs it): search request count and external reset,
  image fallback request count, lazy/async attributes, on-demand VI locale and shopper modules.
- Lint/Build evidence for the build's chunk list, `index.html` and image sizes.
- Manual: container headers, styles of the lazy pages, cart requests across a renewal, re-renders.

### Risks and open questions
- CSS cascade of lazy page stylesheets (mitigated by the move; AC-10 manual check).
- Language switch now waits for a download (a few ms locally); the e2e language specs use
  auto-waiting assertions, so they need no change.
- No open questions: the brief delegated the choices; see Decisions.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write `specs/perf-spa/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — Dang Phan (repo owner), 2026-12-10, in the lead session,
    relayed by the lead; one condition on finding 9 (check `order.PNG` for transparency first)
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s)
  - [x] Add or update a regression test that fails before the fix and passes after —
    `tests/e2e/tests/perf-spa.spec.ts`: all 12 tests passed in the lead's e2e run (2026-12-10,
    Duende, at `7789358`, 93 passed, 0 failed)
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — SPA lint and build pass; no .NET
    code changed, `dotnet build src/UI/Mango.Web/Mango.Web.csproj` 0 errors
  - [x] Zero compiler warnings (fix-warnings) — no new warning: Mango.Web's 18 are the existing
    nullable ones, none in the changed view
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable
  - [x] Conventional commit created — see `## Links` → Commits
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `perf/PERF-SPA-001-frontend`
- Commits: `9403b2e` (spec), `c7344d8` (image fallback), `706f674` (search debounce), `b8fdb18`
  (lazy shopper pages, on-demand VI, font links), `8fa0453` (cart, chat), `d3dab1c` (nginx),
  `52c138f` (Mango.Web images), `9ef080f` (e2e spec), `e6bfe04` (docs, memory, ticket); code
  review: `d4fb034` (checkout button), `e8e2553` (cart badge, effect event), `332f089` (alt),
  `2055cdf` (e2e checks), `7789358` (spec/ticket/docs), then the lead-evidence commit
- PRs: none yet (the lead opens it after the e2e run)
- Files: `src/UI/mango-ui/src/components/SearchBox/SearchBox.tsx`,
  `src/UI/mango-ui/src/hooks/useProductsSearchParams.ts`, `src/UI/mango-ui/src/hooks/useProducts.ts`,
  `src/UI/mango-ui/src/hooks/useFetch.ts`, `src/UI/mango-ui/src/pages/ProductsPage/ProductsPage.tsx`,
  `src/UI/mango-ui/src/pages/AdminProductsPage/AdminProductsPage.tsx`,
  `src/UI/mango-ui/src/components/ProductCard/ProductCard.tsx`,
  `src/UI/mango-ui/src/pages/ProductDetailsPage/ProductDetailsPage.tsx`,
  `src/UI/mango-ui/nginx.conf`, `src/UI/mango-ui/Dockerfile`, `src/UI/mango-ui/index.html`,
  `src/UI/mango-ui/src/index.css`, `src/UI/mango-ui/src/App.tsx`, `src/UI/mango-ui/src/pages/index.ts`,
  the CSS of `CartPage`, `CheckoutPage`, `OrdersPage`, `OrderDetailsPage`, `ProductDetailsPage`,
  `src/UI/mango-ui/src/i18n.ts`, `src/UI/mango-ui/src/components/Navbar/LanguageSelector.tsx`,
  `src/UI/mango-ui/src/context/CartContext.tsx`, `src/UI/mango-ui/src/auth/AuthContext.tsx` (read only),
  `src/UI/mango-ui/src/components/ChatPopup/ChatPopup.tsx`,
  `src/UI/Mango.Web/wwwroot/images/`, `src/UI/Mango.Web/Views/Cart/Confirmation.cshtml`,
  `src/UI/Mango.Web/Views/Shared/_Layout.cshtml` (read only), `tests/e2e/tests/*.spec.ts`,
  `tests/e2e/tests/perf-spa.spec.ts` (new)
- Docs: `specs/perf-spa/`, `docs/frontend/i18n.md`, `docs/frontend/components.md`
- Memory: `.agent/memory/domains/frontend-spa.md`

## Decisions
- **Kind `bug`**: finding 2 is a bug, and the spec is required anyway because users see the changes.
- **Debounce in `SearchBox`, 300 ms**, so both search pages get it and the URL stays the source of
  truth. The box keeps local text; an outside change to `value` replaces it unless it is the echo of
  the box's own last update (otherwise a key typed between the timer firing and the URL render would
  be lost). The skeleton still shows once per settled query; keeping old results on screen is a
  separate UX change (out of scope).
- **Image guard compares `getAttribute('src')` with the placeholder**, not `img.src` (resolved URL)
  and not a data flag: the attribute is exactly the string set, and React resets it when the product
  changes, so no stale flag survives on the reused details-page `<img>`. Inline at the three sites;
  no helper for a one-line check.
- **nginx**: `expires` instead of `add_header` in locations (keeps the server-level security
  headers); `expires 1y` gives `max-age=31536000` without `immutable`, which would need
  `add_header`. `try_files $uri =404` under `/assets/` so a stale chunk name 404s instead of
  returning `index.html` as JavaScript. `expires -1` (`no-cache`) on `location /` because a cached
  `index.html` is what would point at removed chunks. On-the-fly gzip only, level 5; no
  precompression step in the `Dockerfile` (it could not be verified here without Docker), so the
  `Dockerfile` is unchanged.
- **Fonts**: plain `preconnect` + stylesheet links like Mango.Web; the `media="print" onload` trick
  is out because `script-src 'self'` blocks inline handlers. The CSP is defined only in `nginx.conf`
  (no `<meta>`), with no `style-src`/`font-src`/`default-src`.
- **Lazy shopper routes**: shared rules move to `index.css` (precedent: `.text-center` /
  `.text-right`), in today's cascade order, rather than to a shared stylesheet imported by the lazy
  pages, whose insertion order would depend on navigation. Product list and product details stay
  eager (landing pages).
- **Vietnamese on demand**: safe because the language always starts as English. The loader lives in
  `i18n.ts` (explicit dynamic import + `addResourceBundle`) rather than an i18next backend: with a
  backend, `useTranslation` would suspend the navbar, which sits outside every `Suspense`. A failed
  download leaves the language on English and logs the error; no new text.
- **CartProvider** keys on `user?.profile.sub`; `loadUserInfo` untouched.
- **Finding 8**: `ChatPopup` rows memoized (local change; saves re-formatting every row per streamed
  chunk and per keystroke). `revalidateAfter` for `useFetch` skipped: the catalog-types request is
  tiny and already served from cache with a silent background refresh; a third freshness knob on the
  shared hook adds API surface for one small request per visit.
- **Finding 9**: System.Drawing ships with Windows PowerShell 5.1, so no tool is installed. The photo
  becomes a JPEG (no transparency to keep), same pixel size (shown at 80% of the container, so up to
  ~1050 px); the logo keeps PNG (transparent) at 2× its 28 px height.
- **Finding 9, the lead's transparency condition (2026-12-10)**: `order.PNG` is stored as 32-bit
  ARGB, but a scan of its alpha channel (System.Drawing `LockBits`, every pixel) found
  `transparent=0 semi-transparent=0 opaque=1175598` = all 1446×813 pixels opaque, so JPEG loses
  nothing; it is drawn onto an opaque 24-bit canvas before encoding. The same scan of `mango.png`
  found 378,570 transparent and 10,485 semi-transparent pixels, so the logo stays PNG (32-bit ARGB,
  resized with high-quality bicubic and edge clamping). JPEG quality 72 rather than the planned 80:
  the granite background is noisy, and q80 came to 346,753 bytes, over AC-15's 300 kB; q72 gives
  287,354 bytes with no visible loss at display size (checked by eye). WebP not needed.
- **E2e**: no existing spec types into the search box (searched `tests/e2e/tests` and `support` for
  placeholders, `search` and `textbox`), so none needs a wait. A new spec covers the browser ACs.
- **`.agent/state/current.json` left alone**: it is a derived cache, and parallel branches would
  conflict on it; recent tickets left it unchanged too.
- **Language selector** shows the picked language while it downloads and ignores a slow download
  overtaken by a later pick (`latest` ref), so a fast EN after VI is not undone.
- **Cart behaviour change, accepted**: a failed cart load used to be retried by the next token
  renewal (a new `user` object re-ran the effect); now the cart page's own retry or the next cart
  action reloads it.
- **nginx verification**: Docker is not running here, and running a downloaded portable nginx was
  refused by the permission classifier, so it was deleted unrun. AC-5/AC-6 stay for the lead
  (`docker build` + `curl -I`); the config was checked against the nginx documentation only.
- **AC-9 / AC-17 (code review, 2026-12-10)**: my in-place rewrite of the approved AC-9 is reverted;
  AC-9 keeps its approved text, stays unticked, and carries a note that it is not achievable as
  approved (see Gotchas). AC-17 was added after approval, at the lead's code review, and the repo
  owner approved it on 2026-12-10 ("3 Approve"). The e2e spec covers AC-9's download part and
  AC-17.
- **Code review fixes (2026-12-10)**: `.checkout-submit-btn` loses `height`/`font-size` (W1, see
  Gotchas); the navbar's cart link moves into a memoized `CartBadge` that reads only `useCart()`,
  because `Navbar` reads `useAuth()`, whose value is rebuilt on every auth render (W5, AC-13);
  `SearchBox` reports through `useEffectEvent` (React 19.2), so a parent re-render no longer
  restarts the 300 ms timer (S1); the e2e spec counts total placeholder requests (URLs are not
  unique per image) and holds the orders module until the fallback checks are done; Mango.Web's
  confirmation image gets `alt="Thank you"`.

## Gotchas
- **react-router v7 navigations run in a transition** (`BrowserRouter` wraps its state update in
  `React.startTransition`), so an in-app navigation to a lazy page keeps the current page until the
  chunk arrives; the `Suspense` fallback appears only on a direct visit or reload. AC-9 promised the
  fallback on any open, which cannot happen this way; AC-17 (approved 2026-12-10) states what does.
- **Lazy CSS also flips rules against the eager stylesheets that used to come after it** (found at
  code review): on master CheckoutPage.css sat before ProductDetailsPage.css, so `.btn-primary`'s
  `height: 50px; font-size: 1rem` beat `.checkout-submit-btn`'s `56px` / `1.1rem` on the submit
  button. Lazily, the page's rule would win. The two dead declarations are removed. A search of
  every lazy page's `className` lists for a class from ProductDetailsPage.css or ProductsPage.css
  found this element as the only one that also carries a class from its own lazy stylesheet.
- **Rolldown re-chunked the shared code** once more modules were shared by several lazy chunks: the
  old `components` chunk split into `routes`, `hooks`, `components` and `PageMetadata`, all
  modulepreloaded. So "`index` chunk smaller" alone overstates the win; compare the first-load total.
- **The shopper pages' CSS trap was wider than `.page-loading`**: Checkout used `.text-danger` and
  `.summary-row--discount` from CartPage.css, and `.summary-*` / `.back-link` were merged across
  three or four page stylesheets.
## Open Questions
None.

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-10
- Branch from `origin/master` (`4cb7b1c`); baseline build recorded above.
- Re-verified all nine findings; mapped the CSS shared between the shopper pages (the trap behind
  finding 5 is wider than `.page-loading`: summary, text colour and back-link rules too).
- Wrote `specs/perf-spa/`; set `awaiting_approval` for the lead's review.
- Approved by Dang Phan (repo owner) in the lead session, relayed by the lead, with the
  transparency condition on finding 9; spec `approved`, ticket `in_progress`.
- Implemented all nine findings except the skipped `revalidateAfter`. `pnpm --dir src/UI/mango-ui
  lint` exit 0; `build` "built in 371ms"; `pnpm --dir tests/e2e typecheck` exit 0;
  `dotnet build src/UI/Mango.Web/Mango.Web.csproj` 0 errors; harness `-Check` OK.
- Build after (JS, raw / gzip kB): first load: `index` 199.39 / 62.72, `hooks` 134.12 / 40.96,
  `components` 70.99 / 23.06, `routes` 52.33 / 19.06, `rolldown-runtime` 0.72 / 0.42,
  `PageMetadata` 0.41 / 0.28 = 457.96 / 146.50 (before: `index` 318.60 / 100.06, `components`
  197.47 / 62.76, runtime 0.72 / 0.42 = 516.79 / 163.24). On demand: `index.esm` (react-hook-form)
  34.69 / 12.35, `translation` (VI) 10.27 / 3.86, `CheckoutPage` 5.58 / 1.70, `OrderDetailsPage`
  3.86 / 1.16, `CartPage` 3.69 / 1.21, `OrdersPage` 3.35 / 1.26, `ConfirmationPage` 0.69 / 0.34;
  admin chunks unchanged in size (±0.2). First-load CSS: `index` 9.28 / 2.44 + `components`
  13.18 / 3.37 (before 18.38 / 4.00 + 13.18 / 3.37).
- Ticked AC-7, AC-8, AC-16 with evidence; AC-15's files are proven, its display check is open. The
  rest wait for the lead's e2e run (AC-1–4, AC-9–11) or a manual check (AC-5, AC-6, AC-10, AC-12–15).
- Committed and pushed `perf/PERF-SPA-001-frontend`; status `awaiting_approval` until the lead's
  e2e and manual checks and the PR (spec stays `approved`, not `shipped`).
- Code review (lead, approved, no Critical): fixed W1–W5 and S1–S4 plus the Mango.Web `alt`
  (Decisions); S5 (prefetch) skipped as asked. AC-9 restored, AC-17 appended (pending approval) and
  mapped in the test plan; the regression-test task unticked until the lead's run. Build after the
  fixes: `index` 199.39 / 62.71, `components` 71.08 / 23.09 (`CartBadge`), the rest unchanged;
  first-load JS 458.05 / 146.52 kB; `CheckoutPage` CSS 1.74 / 0.62 (was 1.76 / 0.63).
- Lead checks at `7789358` (relayed): e2e under Duende, `pnpm --dir tests/e2e test` 93 passed
  (3.3m), 0 failed, all 12 `perf-spa.spec.ts` tests included; RabbitMQ DLX counts unchanged
  (carts 10, chatagent 10, orders 1, pre-existing). nginx container (`docker build`, port 18089,
  `curl` with `Accept-Encoding: gzip`): `/` and `/orders` 200, gzip, `no-cache`;
  `/assets/index-DKK4eVjK.js` 200, gzip, `max-age=31536000` (199,398 B raw, 62,561 B gzip);
  `/assets/does-not-exist.js` 404; all five security headers on each, the 404 included.
- Ticked AC-1–6, AC-11 and the Performance and Security items with that evidence. AC-5's `Vary`
  header was not in the reported output (`gzip_vary on` sets it). Unticked: AC-9 (as approved,
  not achievable; its download part passed), AC-10 (back link and loading fallback proven by e2e;
  summary, totals and checkout button by eye), AC-12–14 and AC-15's on-screen check (manual),
  AC-17 (passed, but PENDING the owner's approval), Accessibility (Vietnamese fallback unchecked).
  Ticket stays `awaiting_approval`.
- Correction (lead): the curl output did show `Vary: Accept-Encoding` on `/`, `/orders` and the
  `/assets/` file (absent only on the 404); AC-5's evidence now cites it.
- Owner approved AC-17 on 2026-12-10 ("3 Approve"); ticked with the lead's e2e evidence at
  `7789358`. AC-9 stays unticked as superseded.
