---
id: PERF-SPA-001
kind: bug
status: awaiting_approval
priority: normal
createdUtc: 2026-12-10T13:36:33Z
updatedUtc: 2026-12-10T14:05:00Z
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
9. System.Drawing (Windows PowerShell 5.1): `order.PNG` → `order.jpg` (quality 80, same size),
   `Confirmation.cshtml` updated; `mango.png` resized to 56 px high.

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
- [ ] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write `specs/perf-spa/` (analyze-requirement)
  - [x] Write the fix plan above
  - [ ] Fix plan approved by the user
- [ ] **Step 2 — Fix**
  - [ ] Implement the fix in the affected slice(s)
  - [ ] Add or update a regression test that fails before the fix and passes after
- [ ] **Step 3 — Verification and quality**
  - [ ] Affected `dotnet test` / `pnpm lint`+`build` passing
  - [ ] Zero compiler warnings (fix-warnings)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` with the fix, if applicable
  - [ ] Conventional commit created
  - [ ] Promote the root cause below to `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `perf/PERF-SPA-001-frontend`
- Commits:
- PRs:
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
  `src/UI/Mango.Web/Views/Shared/_Layout.cshtml` (read only), `tests/e2e/tests/*.spec.ts`
- Docs: `specs/perf-spa/`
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
- **E2e**: no existing spec types into the search box (searched `tests/e2e/tests` and `support` for
  placeholders, `search` and `textbox`), so none needs a wait. A new spec covers the browser ACs.
- **`.agent/state/current.json` left alone**: it is a derived cache, and parallel branches would
  conflict on it; recent tickets left it unchanged too.

## Gotchas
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
