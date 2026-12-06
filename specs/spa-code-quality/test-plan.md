# Test plan

## Coverage strategy
Everything here is SPA code. The SPA has no unit-test runner, so there is no Unit (xUnit) or
Integration coverage.

- **Lint/Build** is `pnpm --dir src/UI/mango-ui lint` and `build`, plus `pnpm --dir tests/e2e
  typecheck` for the new spec. Where an AC is about the shape of the source (one axios instance,
  encoded parameters, fallbacks defined once, no hard-coded strings, locale parity), the evidence is
  also a search command over `src/UI/mango-ui/src` with its output line, and `file:line`.
- **e2e** is `tests/e2e/tests/spa-code-quality.spec.ts`, new in this ticket, plus the existing suite,
  run by the lead against the AppHost from this branch's worktree **with no `.env`** (AC-16). The new
  spec fakes the gateway's `401` with `page.route` for the token the tab starts with, counts
  refresh-token requests, fakes a refused renewal (`400 invalid_grant`), fakes an API that refuses
  every token (the renewal-loop case, AC-18), opens the chat in both languages, walks the main
  screens in Vietnamese, and makes the navbar throw by returning a non-text `given_name` from
  userinfo.
- **Manual** is a browser with DevTools open on the running stack, once per identity provider where
  the provider matters (AC-3, AC-5, AC-16).

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |              |             |     x      |        |  x  |
| AC-2  |              |             |     x      |   x    |     |
| AC-3  |              |             |     x      |   x    |  x  |
| AC-4  |              |             |     x      |   x    |     |
| AC-5  |              |             |     x      |   x    |  x  |
| AC-6  |              |             |     x      |   x    |  x  |
| AC-7  |              |             |     x      |        |     |
| AC-8  |              |             |     x      |   x    |     |
| AC-9  |              |             |     x      |   x    |     |
| AC-10 |              |             |     x      |        |  x  |
| AC-11 |              |             |     x      |        |  x  |
| AC-12 |              |             |     x      |        |     |
| AC-13 |              |             |     x      |        |     |
| AC-14 |              |             |     x      |   x    |  x  |
| AC-15 |              |             |     x      |        |     |
| AC-16 |              |             |            |        |  x  |
| AC-17 |              |             |     x      |        |     |
| AC-18 |              |             |     x      |        |  x  |
| AC-19 |              |             |     x      |   x    |  x  |
| AC-20 |              |             |     x      |        |     |
| AC-21 |              |             |     x      |   x    |     |

AC-5's e2e is the existing `auth-logout.spec.ts`; AC-6's is the signed-in specs that seed
`sessionStorage` (`support/fixtures.ts`); AC-16 is the whole suite passing from a worktree without
`.env`.

## Scenarios
- Priority 1 (main flow):
  - Signed in on `/`, the gateway answers `401` to the tab's starting token: the products and
    categories calls both get `401`, one refresh-token request goes out, both retry and the grid
    renders (AC-1).
  - The chat placeholder in English, then Vietnamese (AC-11).
  - The whole suite from a worktree without `.env`, Duende and OpenIddict (AC-16).
- Priority 2 (functional):
  - The refresh-token endpoint answers `400 invalid_grant`: on `/` the navbar shows Login, the URL
    stays on the SPA, and no `oidc.user:*` key is left in `sessionStorage` (AC-3, e2e). Manual: the
    same on `/orders` starts a sign-in and returns to `/orders` (AC-3).
  - Manual: in DevTools set the stored user's `expires_at` to about 62 s from now and corrupt its
    `access_token`, reload: the automatic renewal and the `401`s share one refresh-token request
    (AC-2).
  - Manual: send a chat message after corrupting the stored `access_token`: one refresh-token
    request, then the message streams (AC-8).
  - Manual: apply the coupon code `A/B?C` in the cart, then reload: the cart's coupon lookup is
    `GET /api/coupons/A%2FB%3FC` (AC-9).
- Priority 3 (unhappy / edge):
  - The navbar throws (userinfo `given_name` is an object): the app-wide fallback with Reload
    (AC-10, e2e); an admin chunk that fails to download still shows the route's Retry with the navbar
    (`regressions.spec.ts`).
  - Manual: block the identity provider in DevTools (network offline for its host) and trigger a
    `401`: the session stays, the call fails (AC-4).
  - Manual: Logout, per provider: two revocation requests (refresh token first), end-session
    redirect, back on the SPA signed out; the userinfo `401` during sign-out starts no renewal
    (AC-4, AC-5).
- Priority 4 (UI):
  - e2e, in Vietnamese: the product list and its pagination, product details, the cart, checkout
    validation (submitted empty, so no order is placed), orders, the product admin list and form
    (no raw keys) and the chat window (AC-14).
  - Manual, in Vietnamese: the confirmation page (needs a placed order) and the delete dialog
    (AC-14).

## Risks
- `page.route` on cross-origin calls: the faked responses carry `access-control-allow-origin` so the
  page can read them, and Playwright 1.65 answers the CORS preflight of an intercepted request itself
  (204). If that changes in a later Playwright, the faked `401` could read as a network error; the
  spec then fails loudly rather than passing.
- The renewal-loop case (AC-18) waits a fixed 2 s for a second refresh request that must not come;
  a slow machine could in theory send it later. The cart re-fetch it polls for is the request that
  would trigger it, so the window covers the real risk.
- The refused-renewal spec redeems nothing, but the parallel-401 spec redeems the setup run's
  refresh token once. Duende reuses refresh tokens; OpenIddict rotates them, which does not affect
  the other specs, as they use the saved access token.
- The search commands in AC-12 match patterns, not meaning; a string assembled in an unusual way
  could slip through. The locale-parity check (AC-13) and the Vietnamese manual pass (AC-14) back
  them up.
