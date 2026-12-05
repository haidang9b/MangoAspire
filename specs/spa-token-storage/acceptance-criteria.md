# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"Manual step n" below is step n of the ticket's manual test steps
(`.agent/tickets/SEC-SPA-001/ticket.md`, Plan → Verification), run once per identity provider.

## Token storage

- [x] AC-1: Given a shopper or admin under either identity provider, when they sign in through the
  SPA, then the OIDC user with its tokens is stored in that tab's `sessionStorage` under
  `oidc.user:<authority>:mango-spa`, and its access token is accepted by the gateway.
  - Evidence: `pnpm --dir tests/e2e test` -> "22 passed" with `--IdentityType OpenIddict` and "22 passed" with
    `--IdentityType Duende`. Setup "log in as admin" and "log in as customer" save the SPA's `sessionStorage`;
    every gateway call made as a role takes its bearer token from the `oidc.user:` entry there (`oidcUser()`
    throws "No OIDC session" without one), e.g. "returns the counts to an admin" and "forbids a customer with 403".
- [x] AC-2: Given a signed-in shopper or admin, when the SPA's storage is inspected, then
  `localStorage` for the SPA origin holds no `oidc.*` key (only app keys such as `mango-theme`).
  - Evidence: `node -e` listing the key names in `tests/e2e/.auth/<role>.json` and `<role>.session.json`, saved by
    the setup project of the last `pnpm --dir tests/e2e test` run (Duende; the OpenIddict run's files were
    overwritten) -> admin and customer each: "localStorage http://localhost:5173 keys: ["mango-theme"]",
    "sessionStorage keys: ["oidc.user:https://localhost:8080:mango-spa"]".
- [ ] AC-3: Given `localStorage` holds an `oidc.*` entry left by an earlier SPA version, when the SPA
  loads, then that entry is removed and other keys are kept.
  - Not yet verified: manual step 2 (set `localStorage['oidc.user:x:mango-spa'] = '{}'`, reload, the key is gone).
- [ ] AC-4: Given a signed-in user closes the tab, when they open the SPA in a new tab, then neither
  storage holds an `oidc.*` key, the navbar shows Login, and Login signs them in without a password
  prompt while the identity provider's session cookie lasts.
  - Not yet verified: manual step 6.

## Sign-out

- [ ] AC-5: Given a signed-in user, when they click Logout, then the SPA posts the refresh token and
  then the access token to the provider's revocation endpoint (OpenIddict `/connect/revoke`, Duende
  `/connect/revocation`, each advertised as `revocation_endpoint` in discovery), both return 200,
  the stored user is removed, and the browser goes to the end-session endpoint.
  - Not yet verified: manual steps 3 and 4 under each provider (discovery document, Network tab).
- [ ] AC-6: Given an OpenIddict database seeded before this change, when OpenIdentity.App starts,
  then the existing `mango-spa` row gains the `ept:revocation` permission and AC-5 holds without
  dropping the database.
  - Not yet verified: manual step 5 (`OpenIddictApplications.Permissions` of `mango-spa` contains `ept:revocation`).
- [ ] AC-7: Given the revocation call fails, when the user clicks Logout, then the console logs
  `Sign-out failed:`, the stored user is still removed and the browser still goes to the
  end-session endpoint with `id_token_hint`; if that redirect fails too, the console logs
  `Sign-out retry failed:` and there is no unhandled rejection.
  - Not yet verified: manual step 9 (block `*/connect/revoke*` or `*/connect/revocation*`, then the end-session endpoint too).
- [ ] AC-8: Given a user on a protected page such as `/orders`, when they log out, then the SPA
  starts no new sign-in (`/connect/authorize`) before the end-session redirect, and a later Login
  shows the identity provider's login page.
  - Not yet verified: manual step 12.
- [ ] AC-9: Given the same user is signed in in two tabs of one browser, when they log out in one
  tab, then the other tab revokes its own tokens, removes its stored user and shows Login (a
  protected page there moves to `/`), and a refresh token copied from it is refused; other devices
  stay signed in.
  - Not yet verified: manual step 10.

## Expired and failed sessions

- [ ] AC-10: Given a stored user whose access token has expired, when they open a protected route
  (`/orders`) or an admin route (`/admin/products`), then the SPA redirects to sign-in instead of
  rendering the page, and `AdminRoute` does not hang on "Loading…".
  - Not yet verified: manual step 8 (set the stored user's `expires_at` to a past epoch).
- [ ] AC-11: Given a signed-in user whose automatic silent renew fails, when the renew error is
  raised, then the `oidc.user:*` key is removed from `sessionStorage`, the navbar shows Login, and a
  reload stays signed out.
  - Not yet verified: manual step 7 (block `*/connect/token` and wait for the renew).

## Return after sign-in

- [ ] AC-12: Given a signed-out user opens `/orders?x=1#top`, when sign-in completes, then the SPA
  lands on `/orders?x=1#top`.
  - Not yet verified: manual step 11, first half.
- [ ] AC-13: Given the `state` on `/callback` carries a return path that is not a same-origin path
  (ending in `;//example.com` or `;/\example.com`), when sign-in completes, then the SPA lands on
  `/` (or the sign-in fails on the state id), never on another site.
  - Not yet verified: manual step 11, second half.

## Signed-in flows still work

- [x] AC-14: Given the stack runs under either identity provider, when the Playwright suite runs,
  then signing in through the provider's login form leaves the SPA signed in, an admin's admin
  pages load, and a customer who opens an admin page is sent home still signed in.
  - Evidence: `pnpm --dir tests/e2e test` -> "22 passed" with `--IdentityType OpenIddict` and "22 passed" with
    `--IdentityType Duende`, including "log in as admin", "log in as customer" (Logout visible after sign-in),
    "the products admin page still loads on demand", "shows the same counts as the API, with a tooltip per bar
    and no console errors", "creates, edits, deactivates and reactivates a coupon, with no console errors" and,
    in both the checkout-health and coupons specs, "is not linked, and opening it sends the customer home".

## Non-functional
- [x] Security: the change adds no package or dependency.
  - Evidence: `git diff --name-only 194aba7...45ff838 | grep -cE 'package\.json$|pnpm-lock\.yaml$|Directory\.Packages\.props$|\.csproj$'`
    -> "0". `pnpm install --dir src/UI/mango-ui --frozen-lockfile` -> "Done in 2.5s" (ticket, Step 3).
- [ ] Security: a refresh token copied before sign-out is refused by the token endpoint afterwards
  (`400 {"error":"invalid_grant", …}`), under both providers.
  - Not yet verified: manual step 4 (`curl -k -X POST <identity>/connect/token -d grant_type=refresh_token -d client_id=mango-spa -d refresh_token=<copied>`).

## Out of scope (reminder)
- A backend-for-frontend; scripts in the same tab can still read `sessionStorage` (SEC-XSS-001
  removes the known XSS).
- Refresh-token lifetimes, and rotation under Duende.
- Access-token revocation at the APIs: they validate JWTs locally, so a revoked access token works
  there until it expires.
- `useApiClient` 401 handling and duplicate silent renews (SPA-DEBT-001).
- Signing the user out on other devices.
