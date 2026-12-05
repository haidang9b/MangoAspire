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
- `nginx.conf` sends the security headers at server level with `always` (SEC-XSS-001). nginx
  drops every server-level `add_header` in a location that has its own, so such a location must
  repeat them all. The CSP sets only `script-src`/`object-src`/`base-uri`/`frame-ancestors`:
  gateway/identity/chat URLs are baked in at build time from `VITE_*` (`.env` is
  `.dockerignore`d, so the image uses the code fallbacks), and index.css pulls Google Fonts, so
  `default-src`/`connect-src`/`frame-src` would differ per deployment. Framing stays `'self'`:
  oidc-client-ts loads `/silent-callback` in a same-origin iframe. The Vite dev server (AppHost)
  sends none of these headers.
- Product descriptions are plain text (SEC-XSS-001): rendered as `{product.description}`, and
  Products.API rejects markup. Legacy markup is stripped with `DOMParser`, whose documents are
  inert; `innerHTML` on a detached element still loads `<img>` and fires `onerror`.
  `eslint.config.js` fails lint on any `dangerouslySetInnerHTML` (core `no-restricted-syntax`).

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
