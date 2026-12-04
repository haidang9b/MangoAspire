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
  notification patterns.
- Localization is i18next / react-i18next, EN + VI (`docs/frontend/i18n.md`). State management is
  Context API + custom hooks — Redux was deliberately not adopted
  (`docs/frontend/state-management.md`).
- Admin pages are `React.lazy` routes in `App.tsx` (CHECKOUT-HEALTH-001) and are left out of the
  `pages/index.ts` barrel, which would pull them back into the main chunk. Their CSS loads only
  on first visit, so a class another page relies on must not live in an admin stylesheet
  (`.text-center` / `.text-right` moved to `index.css` for that reason). Main chunk ~295 kB +
  shared `components` chunk ~196 kB after the split.
- `components/RouteErrorBoundary` wraps the routes' `Suspense` in `App.tsx`: a lazy chunk that fails
  to download (deploy, network) would otherwise unmount the whole app. It resets on navigation;
  `React.lazy` caches the failed import, so its button reloads the page.
- Docker: `Dockerfile` + `nginx.conf` for containerized serving. The module carries its own
  `ARCHITECTURE.md` and `README.md`.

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
  same-origin path (`/…`, not `//…` or `/\…`), else `/`.
- A silent-renew error calls `removeUser()`; `ProtectedRoute` / `AdminRoute` treat `user.expired`
  as signed out (an expired user may have no `userInfo`, since the IdP's userinfo returns 401, so
  `AdminRoute` checks expiry before waiting for it).
- e2e: Playwright's `storageState` holds no `sessionStorage`. `auth.setup.ts` also writes
  `.auth/<role>.session.json`, and the `test` from `tests/e2e/support/fixtures.ts` seeds it once
  per tab (marker key `e2e.session-seeded`); a spec that imports `test` from `@playwright/test`
  gets cookies only and lands on a signed-out SPA.

## Deliberate version holds (`~` ranges in `package.json`)

`pnpm update` re-resolves everything in range **and rewrites manifest floors**, so these holds are
what keep a security refresh from also shipping unrelated upgrades:

- `eslint-plugin-react-hooks ~7.0.1` — 7.1.x adds `purity` / `refs` / `set-state-in-effect`
  rules that fail lint on 6 existing sites (SEC-DEPS-001).
- `react`, `react-dom`, `@types/react`, `@types/react-dom ~19.2.x` — React 19.3 grows the JS
  bundle ~29 kB, past Vite's 500 kB chunk warning (main chunk was ~494 kB on 19.2) (SEC-DEPS-002).
  The admin-page split above may leave room now; re-measure before lifting the hold.

`pnpm add pkg@~x.y.z` saves the range with `^` (default save-prefix) — set `~` by hand, then
`pnpm install`.

## Accepted audit residual

`minimatch` 10.x (GHSA-g3hv-75wg-m249, moderate, lint-time only via typescript-eslint): fixed only
in 11.0.1, outside typescript-eslint's `^10.2.2` range. Not overridden; recheck when
typescript-eslint widens the range.
