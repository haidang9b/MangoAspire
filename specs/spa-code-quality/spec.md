# SPA code quality: one API client, encoded URLs, app-wide error boundary, complete i18n, no committed `.env`

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-06

## Problem
Backlog item 22 (SPA-DEBT-001, P3, severity low) in
`docs/audits/2026-12-05-security-tech-debt-backlog.md`. Re-checked against `origin/master` `df3db7e`:

- **One axios client per hook call.** `src/hooks/useApiClient.ts:7-60` builds a new axios instance
  with its own 401 interceptor inside every `useApi()` call (`src/hooks/useApi.ts:12`), and
  `useApi()` is called from 13 components. Two 401s at the same time start two
  `userManager.signinSilent()` calls (`useApiClient.ts:41`). oidc-client-ts does not de-duplicate
  them (`UserManager.signinSilent`, oidc-client-ts 3.5.0), nor the automatic renewal timer
  (`SilentRenewService._tokenExpiring` calls the same method). With refresh-token rotation, which
  follow-up 12 of the backlog wants to turn on, every renewal after the first presents a spent
  refresh token and fails. When a renewal fails, the interceptor sends the browser to the sign-in
  page (`useApiClient.ts:51`), even from a public page and without the `url_state` that
  `AuthContext.login()` passes, so the user lands back on `/`.
- **Calls that skip the shared client.** `src/api/chat.ts:70-81` posts the chat with raw `fetch`
  and its own `userManager.getUser()`. A 401 there is never renewed, and with no user it sends
  `Authorization: Bearer undefined`. `src/api/userApi.ts:4-14` calls the identity provider's
  userinfo endpoint through the global `axios` with a token passed in by `AuthContext`.
- **Unencoded path parameters.** `src/api/couponsApi.ts:29` puts the coupon code, which a shopper
  typed, into the URL as is; `/`, `?`, `#` or `%` in it change which endpoint is called. The same
  pattern is in `cartApi.ts:6,16`, `couponsApi.ts:45,50`, `productsApi.ts:49,64` and
  `ordersApi.ts:13`, and in the client links `ProductCard.tsx:38` and `OrdersPage.tsx:94`.
- **Error boundary gap.** `App.tsx:45,138`: `Navbar` and `ChatPopup` sit outside
  `RouteErrorBoundary`, and so do the context providers. A render error there unmounts the whole
  app and leaves a blank page.
- **i18n gaps.** About 70 user-facing strings are hard-coded in English, not the 14 the audit
  counted: in `ChatPopup`, `Navbar`, `CartPage`, `CheckoutPage` (every validation message),
  `ConfirmationPage`, `OrderDetailsPage`, `OrdersPage`, `ProductsPage`, `ProductDetailsPage`,
  `ProductCard`, the admin products page and its two dialogs, `Modal`, `Pagination`, `useFetch`,
  `useProducts`, `CartContext`, the auth guards and callbacks, and every page's meta description.
  Five keys the code asks for do not exist, so the screen shows the raw key: `admin.editProduct`,
  `admin.stock`, `admin.imageUrl`, `products.description` and `common.select` (the product form).
  Three more exist only as inline English defaults, so Vietnamese shows English:
  `checkout.personalDetails`, `orders.subtitle` and the inline defaults in `CheckoutPage`. The chat
  input's placeholder uses `t('common.add')` (`ChatPopup.tsx:196`), so it reads "Add" ("Thêm").
  Several sentences are glued from fragments ("Back Products", "View Orders", "Page 1 of 3",
  "…delete this product? **Name**?"), and the product form labels the name field "Products".
- **Environment config.** `src/UI/mango-ui/.env` is tracked although the root `.gitignore:413`
  ignores `.env`. It sets `VITE_IDENTITY_URL=https://localhost:7101` (OpenIddict) while the code
  falls back to `https://localhost:8080` (Duende) in two places (`authConfig.ts:3`, `userApi.ts:4`).
  `vite.config.ts:19-21` claims the AppHost injects `GATEWAY_URL` and falls back to
  `http://localhost:5000`; the AppHost injects neither (`src/Mango.AppHost/AppHost.cs:263-272` sets
  only `PORT` and `VITE_IDENTITY_URL`), and nothing listens on 5000.

## User & outcome
Shoppers and admins using the SPA (`src/UI/mango-ui`), and developers running it.

- A session whose access token the APIs reject is renewed once, however many calls fail at the
  same time, and every failed call is retried with the new token. A renewal the identity provider
  refuses ends the session without throwing the user off a public page; a protected page signs in
  again and comes back to the same page.
- A crash in the navbar, the chat or a provider shows a message with a Reload button instead of a
  blank page.
- Every word on screen follows the language selector, in English and Vietnamese. The chat input
  says "Type your message...".
- A fresh clone runs under the AppHost with no `.env` file.

Success is observable in the browser: one refresh-token request in the network log, the fallback
page, translated screens, and a working app from a worktree without `.env`.

## Scope
### In
- **One API client** (`src/api/apiClient.ts`): a module-level axios instance with one request
  interceptor (attach the access token) and one 401 interceptor (renew once, retry once).
  `useApi()` returns module-level services built on it; `useApiClient` goes away.
- **One token getter and one renewal** (`src/auth/accessToken.ts`, `src/auth/authConfig.ts`):
  `getAccessToken()` and `renewAccessToken(rejectedToken)`. `userManager` runs at most one silent
  renewal at a time, shared by the automatic renewal timer and the 401 handler. A renewal uses the
  refresh token only, and a token a renewal brought back less than 30 s ago is not renewed again
  (no loop against an API that refuses every token). Only a grant the identity provider refuses
  removes the stored user, for the timer and the 401 handler alike, and before the renewal settles;
  the API client never starts a sign-in redirect, and sends the token only to the gateway, the
  identity provider and the SPA's own origin.
- **Chat and userinfo on the same getter**: `chat.ts` keeps `fetch` for the streamed reply but
  takes its token from `getAccessToken()` and retries once after `renewAccessToken()`;
  `userApi.ts` uses the shared client.
- **Sign-out** waits for a renewal already running before it revokes, so the refresh token that
  renewal brings back is the one revoked.
- **`encodeURIComponent`** on every path parameter in `src/api/` and in the client links built from
  data (`ProductCard`, `OrdersPage`).
- **App-wide error boundary** around `<App />` in `main.tsx`, sharing one boundary class with
  `RouteErrorBoundary`, which stays as the inner, per-route boundary.
- **i18n**: every hard-coded user-facing string, and the missing keys, in
  `src/locales/en/translation.json` and `src/locales/vi/translation.json` (the only locales), with
  real Vietnamese. What counts as user-facing: OQ-2. Fragment-built sentences become one key each:
  OQ-3. Dead `t('key') || 'English'` fallbacks go.
- **Environment**: untrack and delete `src/UI/mango-ui/.env`; add `src/UI/mango-ui/.env.example`;
  define each URL fallback once (`src/constants/urls.ts`), matching the stack: gateway
  `https://localhost:7000`, identity `https://localhost:8080` (OQ-4), chat `<gateway>/api`; type the
  three `VITE_*` variables (`src/vite-env.d.ts`); point the Vite dev proxy's fallback at the gateway
  and correct its comment.
- **e2e** (`tests/e2e`): a spec for one renewal on parallel 401s, a refused renewal, the chat
  placeholder in both languages and the app-wide fallback. The lead runs it.
- **Docs**: `src/UI/mango-ui/README.md` and `ARCHITECTURE.md`, `docs/frontend/i18n.md`,
  `tests/e2e/README.md`.

### Out
- Refresh-token rotation under Duende, and the OpenIddict refresh lifetime (backlog follow-up 12).
  This change removes the blocker; flipping the setting is backend work.
- An expired stored user on a protected page still starts a sign-in redirect (SEC-SPA-001's
  guard). It is usually renewed first now, because `AuthContext` loads userinfo through the shared
  client before the guard runs, but the guard is unchanged.
- How the chat shows its errors: it keeps one generic, now translated, message, including for the
  `429` rate limit (SEC-CHAT-001 left the SPA unchanged).
- Server-provided text: API error messages (`errorMessage`, English only), order status values,
  product and category names.
- Number, currency and date formats (`$`, `toFixed(2)`), symbols and emoji, the `EN` / `VI`
  language codes in the selector, the static `<title>` in `index.html`, and `<html lang>`.
- New ARIA labels on icon-only buttons that have none today (🗑️, −, +, 🛒, ✕ in the chat).
- `src/UI/mango-ui/.vite/deps/` is also tracked build output; noted as a follow-up, not touched.
- The AppHost (.NET) is not changed: the SPA works with what it injects today.

## Constraints & assumptions
- **Frontend only**: React 19 + Vite 8 + TypeScript strict, no `any`, pnpm. No new dependency.
  axios, oidc-client-ts 3.5.0, i18next and react-i18next are already there.
- **No frontend test runner**: lint and build, plus the Playwright suite the lead runs against the
  AppHost. Nothing here adds a runner.
- **SEC-SPA-001 stays**: tokens and sign-in state in `sessionStorage`, old `oidc.*` keys cleared
  from `localStorage`, `revokeTokensOnSignout` (refresh token first), the `mango-auth`
  `BroadcastChannel`, `isSigningOut`, `url_state` return path, a failed automatic renewal removing
  the user, and both guards treating an expired user as signed out.
- **Renewal**: `UserManager.signinSilent` is the one place every renewal goes through (the
  automatic timer calls it too), so overriding it in a subclass serialises them all. Callers that
  join a running renewal get its result; nothing in the app passes arguments to it. Only an
  `ErrorResponse` whose `error` is `invalid_grant` (or `login_required`, `interaction_required` or
  `consent_required` on the iframe path) ends the session; a network error, a timeout,
  `server_error`, `temporarily_unavailable` or another 5xx keeps it. This also applies to the
  automatic timer, whose error handler removed the user on any error under SEC-SPA-001: the lead
  changed that in review (2026-12-06), because the APIs still refuse an expired access token and
  the next renewal retries. oidc-client-ts is held at `~3.5.0`, since the override relies on its
  timer calling the public `signinSilent()`.
- **Vite env**: Vite merges `process.env` `VITE_*` variables over `.env` files (`loadEnv`,
  vite 8.3.8 `dist/node/chunks/node.js`), so under the AppHost the injected `VITE_IDENTITY_URL`
  always won over the committed `.env`. The gateway and chat values in that `.env` equal the code's
  fallbacks, so deleting it changes nothing under the AppHost.
- **Edge cases**: both identity providers (Duende 8080 and OpenIddict 7101, chosen by
  `IdentityType`); Vietnamese has one plural form (`_other`), English two; sign-out revokes the
  tokens and stores the user without a refresh token before it removes it, and `AuthContext` then
  reloads userinfo, which answers `401` (SEC-SPA-001 Gotchas): that `401` must not start a renewal.

## Open questions
- [x] OQ-1: When a renewal after a 401 fails, should the SPA send the user to sign in at once, or end the session and leave the decision to the route guards? — owner: Dang Phan (product owner)
- [x] OQ-2: Which strings count as user-facing and move to the translation files? — owner: Dang Phan (product owner)
- [x] OQ-3: Where today's English is glued from fragments or uses the wrong key, keep the visible wording or fix it? — owner: Dang Phan (product owner)
- [x] OQ-4: Which identity provider URL should the code fall back to when `VITE_IDENTITY_URL` is not set? — owner: Dang Phan (product owner)

## Related
- Ticket: `.agent/tickets/SPA-DEBT-001/ticket.md`
- Backlog: `docs/audits/2026-12-05-security-tech-debt-backlog.md` item 22 and follow-up 12
- Prior work: `specs/spa-token-storage/` (SEC-SPA-001)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md),
  [.agent/memory/domains/frontend-spa.md](../../.agent/memory/domains/frontend-spa.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
