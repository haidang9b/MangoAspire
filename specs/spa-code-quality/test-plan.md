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
  spec fakes answers with `page.route`: the gateway's `401` for the token the tab starts with, every
  call refused (the renewal-loop case), the token endpoint's refusal (`invalid_grant`), failures
  (aborted, `503`, `server_error`, `temporarily_unavailable`) and a delay that keeps the timer's
  renewal running, a `401` then a canned streamed reply for the chat, an aborted orders call, and a
  non-text `given_name` from userinfo. It counts refresh-token requests, walks the main screens in
  Vietnamese, and checks the chat placeholder. Lead e2e 2026-12-06 at `4270e62`, Duende and
  OpenIddict: 76/77 each, every case of this spec passing; the one failure is the pre-existing
  `coupon-limits` 403, fixed on `fix/e2e-coupon-limits-admin-stock`.
- **Manual** is what no fake reaches: the coupon `A/B?C` request (AC-9) and the revocation order at
  sign-out with a renewal running (AC-5).

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |              |             |     x      |        |  x  |
| AC-2  |              |             |     x      |        |  x  |
| AC-3  |              |             |     x      |        |  x  |
| AC-4  |              |             |     x      |        |  x  |
| AC-5  |              |             |     x      |   x    |  x  |
| AC-6  |              |             |     x      |        |  x  |
| AC-7  |              |             |     x      |        |     |
| AC-8  |              |             |     x      |        |  x  |
| AC-9  |              |             |     x      |   x    |     |
| AC-10 |              |             |     x      |        |  x  |
| AC-11 |              |             |     x      |        |  x  |
| AC-12 |              |             |     x      |        |     |
| AC-13 |              |             |     x      |        |     |
| AC-14 |              |             |     x      |        |  x  |
| AC-15 |              |             |     x      |        |     |
| AC-16 |              |             |            |        |  x  |
| AC-17 |              |             |     x      |        |     |
| AC-18 |              |             |     x      |        |  x  |
| AC-19 |              |             |     x      |        |  x  |
| AC-20 |              |             |     x      |        |     |
| AC-21 |              |             |     x      |        |  x  |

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
    stays on the SPA, exactly one refresh, no `oidc.user:*` key left (AC-3, AC-19); on `/orders` the
    guard signs in again through the provider's session cookie and comes back to `/orders` (AC-3).
  - The stored expiry is moved to 62 s and the gateway's `401`s are held until the timer's refresh
    request goes out, while the token endpoint is delayed 3 s: one refresh-token request (AC-2).
  - A chat message gets `401`, then a canned reply: one refresh, the retry carries the new token, the
    reply shows (AC-8).
  - Manual: apply the coupon code `A/B?C` in the cart, then reload: the cart's coupon lookup is
    `GET /api/coupons/A%2FB%3FC` (AC-9).
- Priority 3 (unhappy / edge):
  - Every gateway call answers `401`: one refresh, not a loop (AC-18).
  - The token request is aborted, or answers `503`, `server_error` or `temporarily_unavailable`:
    Logout still shown, stored user kept, one refresh even after the cart's later `401` (AC-4,
    AC-19).
  - The navbar throws (userinfo `given_name` is an object): the app-wide fallback with Reload
    (AC-10); an admin chunk that fails to download still shows the route's Retry with the navbar
    (`regressions.spec.ts`).
  - The orders call is aborted: "Could not connect to the server.", then the Vietnamese text after
    the switch (AC-21).
  - Manual: Logout, per provider, while a renewal runs: two revocation requests (refresh token
    first), end-session redirect, back on the SPA signed out (AC-5).
- Priority 4 (UI):
  - e2e, in Vietnamese: the product list and its pagination, product details, the cart, checkout
    validation (submitted empty, so no order is placed), orders, the confirmation page (reached
    in-app), the chat window, the product admin list and form (no raw keys) and the delete dialog
    (opened and cancelled) (AC-14).

## Risks
- `page.route` on cross-origin calls: the faked responses carry `access-control-allow-origin` so the
  page can read them, and Playwright 1.65 answers the CORS preflight of an intercepted request itself
  (204). If that changes in a later Playwright, the faked `401` could read as a network error; the
  spec then fails loudly rather than passing.
- Fixed waits: the renewal-loop case (AC-18) waits 2 s, and the failure cases (AC-4, AC-19) 1 s,
  for a second refresh request that must not come; each first polls for the cart request that would
  trigger it. The timer case (AC-2) delays the token endpoint 3 s on purpose and relies on
  oidc-client-ts raising accessTokenExpiring 60 s before expiry; it holds the `401`s until a refresh
  request is seen, so it fails (times out) rather than passing if the timer never fires.
- The protected-page refusal case (AC-3) needs the identity provider's session cookie from the setup
  run to sign in again silently; a provider that asked for consent or credentials would stop it on
  its page.
- Refresh tokens: OpenIddict rotates them and revokes one redeemed twice. The cases that really
  renew (AC-1, AC-2, AC-8, AC-18) sign the customer in through the login form in their own context,
  so they never redeem the token the setup run saved for every spec; the refusal and failure cases
  fake the token endpoint and redeem nothing. The protected-page refusal case (AC-3) signs in
  again with an authorization code, not a refresh token.
- The search commands in AC-12 match patterns, not meaning; a string assembled in an unusual way
  could slip through. The locale-parity check (AC-13) and the Vietnamese e2e walk (AC-14) back
  them up.
