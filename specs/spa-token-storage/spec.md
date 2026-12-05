# SPA token storage and sign-out

**Status:** in-review
**Owner:** Dang Phan
**Last updated:** 2026-12-05

> Written after implementation from the ticket's Plan, Decisions and verification evidence; the acceptance criteria record the behaviour as built.

## Problem
Backlog item 4 in `docs/audits/2026-12-05-security-tech-debt-backlog.md` (P0, severity high). The
SPA signs users in with oidc-client-ts and asks for a long-lived refresh token (`offline_access`).
Before this change:

- The OIDC user, refresh token included, was kept in `localStorage`. Any script on the origin can
  read it (an XSS, see SEC-XSS-001), and it outlived the tab.
- Logout revoked nothing, so a stolen refresh token kept working after the user signed out.
  OpenIdentity.App (OpenIddict) did not even expose a revocation endpoint, and its `mango-spa`
  client had no revocation permission.
- A failed silent renew cleared React state but left the stored user, so the stale tokens came back
  on the next reload.
- `ProtectedRoute` and `AdminRoute` never checked `user.expired`, so an expired session rendered
  protected pages whose API calls then failed.

## User & outcome
Shoppers and admins who sign in through the SPA (`src/UI/mango-ui`), under either identity
provider the AppHost can run: Duende (`Identity.API`) or OpenIddict (`OpenIdentity.App`).

- Their tokens live only in the tab that signed in and are gone when it closes. A new tab signs in
  again, normally without a password prompt through the identity provider's session cookie.
- Logout revokes the refresh token, then the access token, at the identity provider before it ends
  the session there. Other open tabs of the same browser sign out too. A refresh token copied before
  the sign-out stops working.
- A session whose access token has expired, or whose silent renew failed, shows as signed out
  instead of rendering pages that then fail.
- After signing in, the user lands back on the page that started the sign-in, but never on another
  site.

Success is observable in the browser (storage keys, revocation requests, Login button) and at the
token endpoint, which refuses a revoked refresh token.

## Scope
### In
- `src/UI/mango-ui/src/auth/`:
  - `authConfig.ts`: user and sign-in state in `sessionStorage`; `revokeTokensOnSignout` with the
    refresh token revoked first; every `oidc.*` key earlier versions left in `localStorage` removed
    on load.
  - `AuthContext.tsx`: a named silent-renew-error handler that removes the stored user; `logout`
    stops silent renew, tells other tabs over a `BroadcastChannel`, and falls back to removing the
    user and retrying the end-session redirect when sign-out fails.
  - `ProtectedRoute.tsx` / `AdminRoute.tsx`: an expired user counts as signed out; no new sign-in
    starts while a sign-out is running.
  - `AuthCallback.tsx`: return to the starting page (`url_state`) only if it is a same-origin path.
- `src/Services/OpenIdentity.App`: the `/connect/revoke` endpoint, and the revocation permission on
  `mango-spa`, added at startup to databases seeded before this change.
- Duende `Identity.API`: checked only. Revocation is on by default for `mango-spa`; no change.
- `tests/e2e`: save the SPA's `sessionStorage` at setup and restore it in signed-in specs.

### Out
- A backend-for-frontend (the backlog's longer-term option).
- Refresh-token lifetimes, and refresh-token rotation under Duende (see Open questions).
- `useApiClient` 401 handling and duplicate silent renews (SPA-DEBT-001).
- Revoking all of a user's tokens at end-session. It would also sign the user out on other
  devices.
- Making the APIs honour access-token revocation. They validate JWTs locally.
- Files owned by the parallel tickets SEC-XSS-001 and SEC-PCI-001.

## Constraints & assumptions
- **`sessionStorage`, not memory.** `InMemoryWebStorage` would sign users out on every reload. The
  trade-off: a new tab needs a sign-in round-trip. A script running in the same tab can still read
  `sessionStorage`; this change shortens how long the tokens live and stops them being shared across
  tabs, and SEC-XSS-001 removes the known XSS. A backend-for-frontend would remove the exposure.
- **`offline_access` stays.** Without a refresh token, silent renew falls back to the iframe flow,
  which third-party-cookie blocking breaks. Revocation on sign-out (both providers) and rotation
  (OpenIddict) are the mitigation.
- **The sign-in state is in `sessionStorage` too.** It holds the PKCE verifier and nonce, which only
  the tab that started the redirect needs. A popup sign-in would not see it; the SPA uses no popup
  flow.
- **Revocation order.** oidc-client-ts revokes in `revokeTokenTypes` order and stops at the first
  failure, so the long-lived refresh token goes first. `signoutRedirect()` revokes before it
  removes the user and throws if discovery has no `revocation_endpoint` or the provider rejects the
  call. `logout` then removes the user and retries the end-session redirect with the `id_token`
  read beforehand.
- **Access-token revocation does not reach the APIs.** They validate JWTs locally, so a revoked
  access token keeps working there until it expires. Only the refresh token is really revoked, plus
  OpenIddict's own userinfo endpoint.
- **Per provider:**

  | | OpenIddict (`OpenIdentity.App`) | Duende (`Identity.API`) |
  |---|---|---|
  | Revocation endpoint | `/connect/revoke`, added by this change | `/connect/revocation`, on by default |
  | Client permission | `ept:revocation` on `mango-spa`, added to existing rows at startup | none needed; CORS from `AllowedCorsOrigins` |
  | Refresh-token rotation | rolling, 30 s reuse leeway, 14-day sliding lifetime | none (`RefreshTokenUsage` defaults to `ReUse`), 30-day absolute lifetime |

- **Cross-tab sign-out** uses `BroadcastChannel('mango-auth')`. It reaches tabs of the same browser
  profile only, is skipped where `BroadcastChannel` does not exist, and a tab with no stored user
  ignores it.
- **Behaviour change:** an expired access token on a protected page now starts a sign-in redirect
  instead of a refresh-token renew on the first 401.
- **e2e:** Playwright's `storageState` keeps cookies and `localStorage`, never `sessionStorage`.
  `auth.setup.ts` saves the SPA's `sessionStorage` to `.auth/<role>.session.json`, and the shared
  `test` fixture seeds it once per tab.

## Open questions
- [ ] Refresh-token rotation under Duende: setting `"RefreshTokenUsage": "OneTimeOnly"` on
  `mango-spa` in `sd.json` is one line, but Duende has no reuse leeway and `useApiClient` starts one
  `signinSilent()` per concurrent 401, so parallel refreshes would hit `invalid_grant`. Do it with or
  after SPA-DEBT-001. — owner: Dang Phan
- [ ] Refresh-token lifetime on OpenIddict: left at the 14-day sliding default; the backlog asks for
  a short one. — owner: product owner
- [ ] No unit tests for `DbInitializer.AddMissingPermissionAsync`: OpenIdentity.App has no test
  project, and setting one up with the OpenIddict managers belongs to TEST-INT-001. — owner:
  TEST-INT-001

## Related
- Ticket: `.agent/tickets/SEC-SPA-001/ticket.md`
- Backlog: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, item 4
- Domain memory: `.agent/memory/domains/frontend-spa.md` (Auth tokens),
  `.agent/memory/domains/identity.md` (Token revocation and refresh-token rotation)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
