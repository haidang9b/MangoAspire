# Frontend SPA — `src/UI/mango-ui`

React 19 + Vite + TypeScript. See `.agent/memory/stack.md` for versions.

## Key facts

- Package manager is **pnpm** (`pnpm-lock.yaml`). Run from the repo root with
  `--dir src/UI/mango-ui` — see `.agent/memory/ops/commands.md`.
- TypeScript **strict**, no `any`. ESLint config: `eslint.config.js`.
- Path alias `@/` is configured in `vite.config.ts` and `tsconfig`. Prefer alias imports and
  `import type` for type-only imports.
- **No unit test runner is configured.** Verify with `pnpm lint` + `pnpm build` — do not invent test
  commands. End-to-end checks live in `tests/e2e` (Playwright, needs the running stack).
- API client code lives in `src/UI/mango-ui/src/api/` and is consumed through hooks and components.
- Reuse the existing contexts before adding a global: `AuthContext`, plus the cart, theme and
  toast contexts.
- **Toasts** (CART-TOAST-001): `useToast().showToast({ message, variant?, action? })`, from
  `ToastProvider`, which sits inside `BrowserRouter` so an action can be a router `<Link>`. The
  bottom-right corner belongs to `ChatPopup` (fixed 30px/30px, `z-index: 2000`); the toast viewport
  sits bottom left above 900px (two-column pages) and above the chat button below that, at
  `z-index: 2100`. A toast takes the clicks of what it covers (BUG-TOAST-001): at the bottom right it hid
  **Add to Cart** on laptops, and at the bottom left it hides the main button of one-column pages. Check
  both when a page starts to show toasts or its breakpoint moves. Reuse it for new
  confirmations instead of inline success messages (`CartPage` also uses it for a refused remove or
  coupon change, after reloading the cart). The hover pause listens to `pointermove` from a
  mouse, never `mouseenter`: the browser fires `mouseenter` on a toast that appears under a resting
  pointer, which would pin it open over the button just clicked. Interpolate quantities as `{{quantity}}`, not
  `{{count}}`, which makes i18next look up plural keys. In e2e, measure a toast only after
  `element.getAnimations()` finish (the slide-in transform shifts `boundingBox`), and pause
  `page.clock` to test its timers. Playwright's `click()` waits for a covered button, so a lost click
  shows up as a timeout: use `page.mouse` to see what a shopper gets. Fake the product too: the first
  one in stock changes as runs buy stock, and its text length moves the button.
- Localization is i18next / react-i18next, EN + VI (`docs/frontend/i18n.md`). State management is
  Context API + custom hooks — Redux was deliberately not adopted
  (`docs/frontend/state-management.md`).
- Admin pages (CHECKOUT-HEALTH-001) and the signed-in shopper pages (cart, checkout,
  confirmation, orders, order details; PERF-SPA-001) are `React.lazy` routes in `App.tsx`, left out
  of the `pages/index.ts` barrel, which would pull them back into the main chunk. A lazy page's CSS
  loads on first visit and is appended **after** the main stylesheet, so a class another page uses
  must not live in a lazy page's stylesheet: `.text-center` / `.text-right` and the rules the
  shopper pages shared through the old global cascade (`.summary-*`, `.text-danger` /
  `.text-success`, `.back-link`, `.page-loading`) sit at the end of `index.css` in their old order.
  Two stylesheets defining one selector is the trap: lazily, the winner is whichever loaded last.
  Also, a lazy page's rule now beats an equal-specificity rule of ProductDetailsPage.css /
  ProductsPage.css on the same element, which used to come after it (`.checkout-submit-btn` vs
  `.btn-primary`: the button's 56px height never applied, so it was removed).
- react-router v7 renders navigations in a React transition: an in-app navigation keeps the old page
  until the lazy chunk arrives; the `Suspense` fallback shows only on a direct visit or reload.
- First-load JS (PERF-SPA-001): `index` ~199 kB + rolldown's shared `hooks`/`components`/`routes`
  chunks, ~458 kB / ~147 kB gzip in all (was ~517 / ~163). react-hook-form and the Vietnamese
  locale load on demand.
- Two error boundaries on one `components/ErrorBoundary` class: `RouteErrorBoundary` wraps the
  routes' `Suspense` in `App.tsx` (a lazy chunk that fails to download would otherwise unmount the
  app; resets on navigation) and `AppErrorBoundary` wraps `<App />` in `main.tsx` (navbar, chat,
  providers; outside the router, so no reset). `React.lazy` caches a failed import, so both buttons
  reload the page.
- Docker: `Dockerfile` + `nginx.conf` for containerized serving. The module carries its own
  `ARCHITECTURE.md` and `README.md`.
- `nginx.conf` sends the security headers at server level with `always` (SEC-XSS-001). nginx
  drops every server-level `add_header` in a location that has its own, so such a location must
  repeat them all. The CSP sets only `script-src`/`object-src`/`base-uri`/`frame-ancestors`:
  gateway/identity/chat URLs are baked in at build time from `VITE_*` (the image builds without a
  `.env`, so it uses the fallbacks in `constants/urls.ts`), and `index.html` links Google Fonts
  (preconnect + stylesheet, PERF-SPA-001; no CSS `@import`), so
  `default-src`/`connect-src`/`frame-src` would differ per deployment. Framing stays `'self'`:
  oidc-client-ts loads `/silent-callback` in a same-origin iframe. The Vite dev server (AppHost)
  sends none of these headers. Inline `onload` handlers are blocked by `script-src 'self'`.
- `nginx.conf` caching (PERF-SPA-001): gzip; `/assets/` `expires 1y` + `try_files $uri =404`;
  `/` `expires -1` (`no-cache` for `index.html`). `expires` keeps the server-level `add_header`s
  inherited, unlike `add_header`. Neither the AppHost nor e2e runs nginx.
- Product descriptions are plain text (SEC-XSS-001): rendered as `{product.description}`, and
  Products.API rejects markup. Legacy markup is stripped with `DOMParser`, whose documents are
  inert; `innerHTML` on a detached element still loads `<img>` and fires `onerror`.
  `eslint.config.js` fails lint on any `dangerouslySetInnerHTML` (core `no-restricted-syntax`).
- `eslint.config.js` also bans zero-delay `setTimeout`, importing axios outside `api/`, and effects in
  `pages/` (CI-GATE-001). In flat config a later block replaces a rule's whole option list, so the
  `pages/` block repeats the axios ban.

## Auth tokens (SEC-SPA-001)

- `auth/authConfig.ts`: oidc-client-ts keeps the user **and** the sign-in state in
  `sessionStorage`, so tokens die with the tab and a new tab signs in again (silent through the IdP
  cookie). `offline_access` stays: without a refresh token, silent renew falls back to the iframe
  flow, which third-party-cookie blocking breaks. On load it deletes every `oidc.*` key earlier
  versions left in `localStorage`.
- `revokeTokensOnSignout` (refresh token first): `signoutRedirect()` throws **before** it removes
  the user or redirects if discovery has no `revocation_endpoint` or the IdP rejects the call.
  `logout` therefore falls back to `removeUser()` plus a second redirect (same `id_token_hint`),
  which skips revocation. It calls `stopSilentRenew()` first: a renewal mid-revocation would
  rotate the refresh token and leave the new one unrevoked.
- Every tab has its own refresh token, so `logout` broadcasts on the `mango-auth`
  `BroadcastChannel`; other signed-in tabs revoke and remove their own tokens.
- `isSigningOut` (context state): while set, the guards navigate to `/` instead of calling
  `login()`, because a sign-in redirect can cancel the end-session redirect and the IdP cookie signs
  the user straight back in.
- `login()` passes the current path as `url_state`; `AuthCallback` returns to it only if it is a
  same-origin path (`/…`, not `//…` or `/\…`), else `/`. It navigates with `replace` (BUGHUNT-001):
  Back would reach `/callback` again, whose sign-in state is used up.
- A failed renewal removes the user only on a refused grant (changed by SPA-DEBT-001, see below;
  SEC-SPA-001 removed it on any timer error); `ProtectedRoute` / `AdminRoute` treat `user.expired`
  as signed out (an expired user may have no `userInfo`, since the IdP's userinfo returns 401, so
  `AdminRoute` checks expiry before waiting for it).
- e2e: Playwright's `storageState` holds no `sessionStorage`. `auth.setup.ts` also writes
  `.auth/<role>.session.json`, and the `test` from `tests/e2e/support/fixtures.ts` seeds it once
  per tab (marker key `e2e.session-seeded`); a spec that imports `test` from `@playwright/test`
  gets cookies only and lands on a signed-out SPA.

## API client and renewal (SPA-DEBT-001)

- One module-level axios instance, `api/apiClient.ts`; `useApi()` returns module-level services
  (stable identity). userinfo goes through it too (absolute identity URL). The streamed chat keeps
  `fetch` but uses `auth/accessToken.ts` (`getAccessToken`, `renewAccessToken`).
- oidc-client-ts does **not** de-duplicate `signinSilent`, and its automatic timer
  (`SilentRenewService`) calls `userManager.signinSilent()` itself. So `authConfig.ts` subclasses
  `UserManager` and overrides `signinSilent` to return the renewal in flight: timer and parallel
  401s share one refresh-token request (prerequisite for refresh-token rotation, backlog
  follow-up 12). The overridden `stopSilentRenew()` also refuses new renewals; sign-out (and the
  cross-tab sign-out) awaits `pendingRenewal` before revoking.
- The 401 path renews only with a refresh token, only if the rejected token is still the stored one
  (else it retries with the stored one), retries once, and never renews a token the last renewal
  ended with < 30 s ago (`lastRenewalEndedWith`): the token it brought back (every renewal raises
  `userLoaded` → `setUser` → fresh requests, so an API refusing every token would loop forever) or
  the one a non-refusal failure left in place (no hammering a down IdP). It never
  redirects to sign-in: the guards do, with `url_state`. During sign-out the stored user keeps its
  revoked access token but no refresh token, and `AuthContext` reloads userinfo (401): that must not
  renew.
- Session end, for timer and 401 alike, lives in the subclass chain: only an `ErrorResponse` with
  `invalid_grant` / `login_required` / `interaction_required` / `consent_required` removes the user,
  **before** the shared promise settles (else waiting requests resume first and resend the refused
  token). Network errors, timeouts, `server_error`, other 5xx keep it; `onSilentRenewError` only
  logs (lead decision, SPA-DEBT-001 review).
- `apiClient` sends the token only to the gateway, identity and SPA origins, and deletes a stale
  `Authorization` header when there is no token.
- Deadlock trap: oidc-client-ts awaits each `userLoaded` handler before the renewal resolves, and
  requests wait for the renewal, so a `userLoaded` handler must never `await` an `apiClient` call
  (`AuthContext` fires `fetchUserInfo()` without awaiting it).
- Env: Vite merges `process.env` `VITE_*` over `.env` files; the AppHost injects only `PORT` and
  `VITE_IDENTITY_URL`, the rest falls back (`constants/urls.ts`), so no `.env` is needed
  (untracked; see `.env.example`). Only the root `.gitignore` ignores `.env`.
  `src/UI/mango-ui/.vite/deps/` is still tracked build output (follow-up).
- i18n: only English is bundled; `LanguageSelector` awaits `loadLanguage(lng)`
  (`src/UI/mango-ui/src/i18n.ts`) before `changeLanguage` (PERF-SPA-001). Fine while every visit starts in English; a remembered
  language would have to load before the first render. `CartProvider` loads on
  `user.profile.sub`, not the `user` object (new on every renewal), so a failed cart load no longer
  retries on the next renewal. So the cart loads once per sign-in: `CartPage` and `CheckoutPage`
  call `refresh()` on mount (the server charges the current cart), and `CheckoutPage` again after
  an order (BUGHUNT-001).
- Checkout pick-up time: `datetime-local` holds local wall time with no offset. The default is local
  time + 75 min (`toISOString()` alone gave UTC wall time, which failed the 1-hour minimum east of
  UTC), and the request sends `new Date(value).toISOString()`, a UTC instant.
- `useProductsSearchParams` clamps `?size=` to 1–100 (`MAX_PAGE_SIZE`), like the API's
  `Paginate`, so the page count matches the rows returned.
- i18n: i18next returns the key for a missing key, so `t('k') || 'English'` never falls back.
  Vietnamese plurals have only `_other`. Text kept in state goes stale on a language switch, so
  `useFetch` keeps the thrown value and translates at render (`LocalizedError` / `fetchFailure`;
  axios errors → translated generic/connection text; a plain `Error` is the server's message),
  components keep a `UiMessage` (`text || t(key)`), `CartContext` a flag.
- e2e faking gateway/IdP responses with `page.route`: fulfilled responses carry
  `access-control-allow-origin: <SPA origin>`; Playwright 1.65 answers intercepted preflights itself
  (204), so handlers never see `OPTIONS`. A spec that really redeems a refresh token signs in on its
  own: OpenIddict revokes the setup run's shared refresh token if it is redeemed twice. Navigation
  waits reject on an aborted navigation, and a guard's sign-in redirect aborts the page load (twice
  in dev: StrictMode calls `login()` twice), so wait on the `/callback` request.

## Deliberate version holds (`~` ranges in `package.json`)

`pnpm update` re-resolves everything in range **and rewrites manifest floors**, so these holds are
what keep a security refresh from also shipping unrelated upgrades:

- `eslint-plugin-react-hooks ~7.0.1` — 7.1.x adds `purity` / `refs` / `set-state-in-effect`
  rules that fail lint on 6 existing sites (SEC-DEPS-001).
- `react`, `react-dom`, `@types/react`, `@types/react-dom ~19.2.x` — React 19.3 grows the JS
  bundle ~29 kB, past Vite's 500 kB chunk warning (main chunk was ~494 kB on 19.2) (SEC-DEPS-002).
  The admin and shopper page splits leave room now (`index` 199 kB after PERF-SPA-001);
  re-measure before lifting the hold.
- `oidc-client-ts ~3.5.0` — `auth/authConfig.ts` overrides `signinSilent` and relies on
  `SilentRenewService` calling the public `userManager.signinSilent()` (and on nothing internal
  calling `stopSilentRenew`). Re-check both in the new version's `dist/esm` before lifting the hold
  (SPA-DEBT-001).

`pnpm add pkg@~x.y.z` saves the range with `^` (default save-prefix) — set `~` by hand, then
`pnpm install`.

## Accepted audit residual

None since SEC-DEPS-003. The `minimatch` 10.x residual (GHSA-g3hv-75wg-m249, then also
GHSA-c859-jr93-m5j4) cleared without an override: typescript-eslint 8.73.0 widened to
`minimatch ^11.0.1`, and the `typescript-eslint ^8.74.0` floor keeps it on 11.x; the lockfile
pins 11.0.10 (11.0.1–11.0.7 still carry GHSA-c859). eslint 9 itself still pulls `minimatch` 3.1.5,
outside both advisories' ranges.

## Shared admin styles and data freshness (LOW-STOCK-001)

- The admin layout, button, skeleton and error styles (`admin-page`, `skeleton-row`,
  `admin-error`, `.admin-page .btn-*`) live in `src/UI/mango-ui/src/pages/admin-shared.css`.
  `AdminProductsPage`, `AdminCouponsPage`, `AdminInventoryPage` and `AdminSettingsPage` each import
  it before their own stylesheet. The coupons page also imports `AdminProductsPage.css` for the
  `admin-table` / `action-btn` rules. Because the pages are lazy, a page that relied on another page to load it would
  render unstyled on a direct visit. A new admin page that uses those classes imports it too.
- A page that uses `.form-control` / `.error-msg` without the `TextBox` component imports
  `@/components/CommonUI.css` itself.
- `useFetch` caches per key for 60 s and serves stale data first. Admin pages that must be current
  (stock levels, settings) pass `{ ttl: 0 }`.
- Server business errors arrive as HTTP 400 with a `ResultModel<string>` body
  (`errorMessage`), not ProblemDetails, and axios throws on them. Handle that in `api/` (see
  `updateSetting` in `src/UI/mango-ui/src/api/settingsApi.ts`), not in components.
