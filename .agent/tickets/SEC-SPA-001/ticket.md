---
id: SEC-SPA-001
kind: security
status: completed
priority: high
createdUtc: 2026-12-04T17:23:00Z
updatedUtc: 2026-12-05T00:23:46Z
completedUtc: 2026-12-05T00:11:00Z
tags: [spa, oidc, tokens, openiddict, duende]
---

# SEC-SPA-001 — Harden SPA token storage and logout

## Plan
*Approved by the user before Step 2 starts.*

### Threat / goal
Backlog item 4 (`docs/audits/2026-12-05-security-tech-debt-backlog.md`, P0, severity high):

- The SPA keeps its OIDC user, including a long-lived refresh token (`offline_access`), in
  `localStorage`. Any script on the origin can read it (see SEC-XSS-001) and it outlives the tab.
- Sign-out revokes nothing, so a stolen refresh token keeps working after the user signs out.
- A failed silent renew clears React state but leaves the stored user, so stale tokens come back on
  reload; the silent-renew-error handler is anonymous and never removed.
- `ProtectedRoute` / `AdminRoute` never check `user.expired`.
- The OpenIddict `mango-spa` client has no revocation permission, and the OpenIddict server does
  not expose a revocation endpoint at all.

### Scope
In:
- `src/UI/mango-ui/src/auth/` — `authConfig.ts`, `AuthContext.tsx`, `ProtectedRoute.tsx`,
  `AdminRoute.tsx`.
- `src/Services/OpenIdentity.App` — revocation endpoint (`WebApplicationBuilderExtensions.cs`) and
  the `mango-spa` revocation permission, including databases seeded before this change
  (`Data/DbInitializer.cs`).
- Duende `Identity.API` — check only; change only if revocation does not work for `mango-spa`.
- `tests/e2e` support code that reads the SPA's stored session (it read `localStorage`).
- Memory (`.agent/memory/domains/frontend-spa.md`, `identity.md`).

Out:
- A backend-for-frontend (the backlog's longer-term option).
- Refresh-token lifetimes, and rotation under Duende (see Open Questions).
- `useApiClient` 401 handling and duplicate silent renews (SPA-DEBT-001).
- Files owned by the parallel tickets SEC-XSS-001 and SEC-PCI-001.

### Steps
1. `authConfig.ts`: `userStore` and `stateStore` → `sessionStorage`; `revokeTokensOnSignout: true`,
   refresh token revoked first; one-time removal of `oidc.*` entries earlier versions left in
   `localStorage`.
2. `AuthContext.tsx`: named silent-renew-error handler that calls `userManager.removeUser()`,
   removed in the effect cleanup; `logout` removes the stored user when sign-out fails.
3. `ProtectedRoute.tsx` / `AdminRoute.tsx`: `!user || user.expired` means signed out.
4. `OpenIdentity.App`: `SetRevocationEndpointUris("/connect/revoke")`; add
   `Permissions.Endpoints.Revocation` to `mango-spa`, and add it to an existing `mango-spa` row.
5. Duende: confirm `mango-spa` exists in `sd.json` and that revocation works for it.
6. `tests/e2e`: save and restore the SPA's `sessionStorage` (Playwright's storage state only keeps
   cookies and `localStorage`).
7. Docs and memory.

### Verification
`pnpm install --dir src/UI/mango-ui --frozen-lockfile`, `pnpm --dir src/UI/mango-ui lint`,
`pnpm --dir src/UI/mango-ui build`, `pnpm --dir tests/e2e typecheck`, `dotnet build MangoAspire.sln`
(per-project warnings not above the 108 baseline), `dotnet test MangoAspire.sln`,
`dotnet format --verify-no-changes MangoAspire.sln --include <changed .cs>`. The AppHost and the
Playwright suite are not run in this session (parallel agents share ports and containers); the
manual and e2e checks below are for the reviewer.

#### Manual test steps (run once against each provider: `IdentityType=OpenIddict`, then `Duende`)
1. **Sign in.** DevTools → Application: `sessionStorage` for `http://localhost:5173` holds
   `oidc.user:<authority>:mango-spa`; `localStorage` holds no `oidc.*` key (only `mango-theme` /
   i18n keys).
2. **Legacy cleanup.** Before step 1, add `localStorage['oidc.user:x:mango-spa'] = '{}'` and reload:
   the key is gone.
3. **Discovery.** `GET <identity>/.well-known/openid-configuration` has `revocation_endpoint`
   (`…/connect/revoke` on OpenIddict, `…/connect/revocation` on Duende).
4. **Sign out revokes.** Copy `refresh_token` from the stored user, click Logout. Network tab: two
   `POST` to the revocation endpoint (`token_type_hint=refresh_token`, then `access_token`), both
   200, then the end-session redirect. Then
   `curl -k -X POST <identity>/connect/token -d grant_type=refresh_token -d client_id=mango-spa -d refresh_token=<copied>`
   returns `400 {"error":"invalid_grant", …}`.
5. **Existing OpenIddict database.** Start OpenIdentity.App against a database seeded before this
   change: the `mango-spa` row in `OpenIddictApplications.Permissions` now contains
   `ept:revocation`, and step 4 passes without dropping the database.
6. **Tab close.** Sign in, close the tab, open a new tab on the SPA: no `oidc.*` key in either
   storage; the Login button shows, and clicking it signs in without a password prompt (IdP cookie).
7. **Silent-renew failure.** Signed in, block the token endpoint (DevTools → Network request
   blocking `*/connect/token`) and wait for automatic renew (~60 s before `expires_at`, or shorten
   the access-token lifetime): the `oidc.user:*` key disappears from `sessionStorage`, the navbar
   shows Login, and a reload stays signed out.
8. **Expired user.** Edit the stored user's `expires_at` to a past epoch and open `/orders` and
   `/admin/products`: both redirect to sign-in instead of rendering (`AdminRoute` no longer hangs on
   "Loading…").
9. **Revocation failure fallback.** Block `*/connect/revoke*` (or `*/connect/revocation*`) and click
   Logout: console shows `Sign-out failed:`, the stored user is removed, and the browser still goes
   to the end-session endpoint with `id_token_hint` in the query. Block the end-session endpoint as
   well: console shows `Sign-out retry failed:` and no unhandled rejection.
10. **Other tabs (review fix 1).** Sign in in tab A, open tab B and sign in there (silent). Copy B's
    `refresh_token`, then log out in A: B's `oidc.user:*` key disappears, B shows Login (on a
    protected page it moves to `/`), B's network shows its own revocation calls, and the copied
    refresh token gets `invalid_grant` from the token endpoint. Other devices stay signed in.
11. **Return path (review fix 2).** In a new tab open `/orders?x=1#top` signed out: after sign-in
    the tab lands on `/orders?x=1#top`, not `/`. Tamper the `state` query on `/callback` to end in
    `;//example.com` or `;/\example.com`: sign-in still lands on `/` (or fails on the state id),
    never on another site.
12. **No sign-back-in (review fix 5).** Log out from `/orders`: Network shows no
    `/connect/authorize` request between the revocation calls and the end-session request, and the
    IdP login page (not the SPA signed in) is what a later Login shows.

#### E2E for the lead (run one branch at a time)
Run the whole suite, setup project first: `pnpm --dir tests/e2e test`. The setup must write
`tests/e2e/.auth/admin.session.json` and `customer.session.json`. Check in particular
`regressions.spec.ts` (admin pages load signed in), the customer redirects in
`checkout-health.spec.ts` / `coupons.spec.ts` (Logout button visible), and the API tests that take
the bearer token from `oidcUser()`. The setup's Login click now passes `url_state` `/`, so it still
lands on Home.

### Risks and open questions
- A new tab now needs a sign-in round-trip (usually silent through the IdP session cookie).
- An expired access token on a protected page now triggers a sign-in redirect instead of a
  refresh-token renew on the first 401.
- The e2e suite needs the session file written by `auth.setup.ts`; rerun the setup project once.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user — the user asked for the ticket to be implemented directly
        (via the lead's brief, 2026-12-05); no approval pause
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — `authConfig.ts`, `AuthContext.tsx`, `ProtectedRoute.tsx`,
        `AdminRoute.tsx`; `WebApplicationBuilderExtensions.cs` (`SetRevocationEndpointUris`),
        `DbInitializer.cs` (permission on create + `AddMissingPermissionAsync` for an existing
        row); `tests/e2e` session save/restore; Duende checked, no change (see Decisions)
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing —
        `pnpm install --dir src/UI/mango-ui --frozen-lockfile`: `Done in 2.5s` (exit 0);
        `pnpm --dir src/UI/mango-ui lint`: `LINT EXIT 0`, no findings;
        `pnpm --dir src/UI/mango-ui build`: `✓ built in 260ms`, `BUILD EXIT 0`
        (main chunk `index-*.js 297.86 kB`);
        `pnpm --dir tests/e2e typecheck` (`tsc --noEmit`): `TYPECHECK EXIT 0`;
        `dotnet test MangoAspire.sln`: 312 passed, 0 failed, 8 projects
        (`Passed! - Failed: 0, Passed: 217 … ChatAgent.App.Tests.dll` … `Passed: 3 … EventBus.RabbitMQ.Tests.dll`)
  - [x] Security check clean (scan/audit shows no new findings) — no new dependencies (frozen
        lockfiles); runtime checks are the manual steps 1–9 above (AppHost not run in this session)
  - [x] Zero compiler warnings (fix-warnings), if code changed —
        `dotnet build MangoAspire.sln --no-incremental`: `108 Warning(s)`, `0 Error(s)`; per project
        Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2, ShoppingCart.API 1,
        ShoppingCart.API.Tests 1, Orders.API.Tests 1, OpenIdentity.App 0 — identical to baseline;
        `dotnet format --verify-no-changes MangoAspire.sln --include src/Services/OpenIdentity.App/Data/DbInitializer.cs src/Services/OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs`:
        `FORMAT EXIT 0`
  - [x] Review fixes 1–7 (code review, 2026-12-05) — see Decisions → Review fixes. Re-verified:
        `pnpm --dir src/UI/mango-ui lint`: `LINT EXIT 0`, no findings;
        `pnpm --dir src/UI/mango-ui build`: `✓ built in 288ms`, `BUILD EXIT 0`
        (`index-Bo8Utz5b.js 297.86 kB`); `pnpm --dir tests/e2e typecheck`: `TYPECHECK EXIT 0`;
        `dotnet build MangoAspire.sln --no-incremental`: `108 Warning(s)`, `0 Error(s)`, per project
        unchanged (Identity.API 82, Mango.Web 16, Products.API.Tests 5, Products.API 2,
        ShoppingCart.API 1, ShoppingCart.API.Tests 1, Orders.API.Tests 1); `dotnet format` not
        re-run — no `.cs` file changed in the review fixes; `sync-agent-harness.ps1 -Check`:
        `harness check: OK`
  - [x] ~~Unit tests for `DbInitializer.AddMissingPermissionAsync`~~ — skipped: OpenIdentity.App
        has no test project, and setting one up (with the OpenIddict managers) belongs to
        TEST-INT-001 (reviewer's call)
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — no `/docs` page says where tokens are stored
        (`docs/frontend/state-management.md` only names `AuthProvider`); `tests/e2e/README.md`
        updated for the session file
  - [x] Conventional commit created — `c471645`, `1852f7c`, `f7a6d19`, `a4e8d9c`, plus the
        review-fix commit (see Links)
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` —
        `frontend-spa.md` (Auth tokens), `identity.md` (revocation and rotation per provider);
        `sync-agent-harness.ps1 -Check`: `harness check: OK`
  - [x] PR review and merge (lead) — PR #56, squash-merged as `17d9973`

## Links
- Branch: `fix/SEC-SPA-001-spa-token-storage` (from `origin/master` at `194aba7`)
- Commits: `c471645` fix(mango-ui): keep tokens in sessionStorage and revoke them on sign-out;
  `1852f7c` fix(openidentity): expose token revocation to the SPA client;
  `f7a6d19` test(e2e): restore the SPA's sessionStorage session in signed-in specs;
  `a4e8d9c` docs(memory): record SPA token storage and revocation per provider;
  fix(mango-ui): address SEC-SPA-001 review findings (all `(SEC-SPA-001)`)
- PRs: #56 (squash-merged as `17d9973`); spec added after merge in a docs-only follow-up PR
- Files: `src/UI/mango-ui/src/auth/{authConfig.ts,AuthContext.tsx,AuthContextObject.ts,AuthCallback.tsx,ProtectedRoute.tsx,AdminRoute.tsx}`,
  `src/Services/OpenIdentity.App/Data/DbInitializer.cs`,
  `src/Services/OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs`,
  `tests/e2e/support/{api.ts,env.ts,fixtures.ts}`, `tests/e2e/tests/{auth.setup.ts,regressions.spec.ts}`;
  checked, unchanged: `src/Services/Identity.API/sd.json`, `Extensions/IdentityServerExtensions.cs`
- Docs: `tests/e2e/README.md`; spec `specs/spa-token-storage/` (added after implementation)
- Memory: `.agent/memory/domains/frontend-spa.md`, `.agent/memory/domains/identity.md`,
  `.agent/memory/index.md`; `scripts/harness/facts-allowlist.txt` (two option names memory
  records as absent)

## Decisions
- **User and state in `sessionStorage`** (given): not `localStorage` (readable by any script and
  outlives the tab) and not memory-only (`InMemoryWebStorage` signs users out on every reload).
  Trade-off: a new tab needs a sign-in round-trip, normally silent through the IdP cookie.
- **`stateStore` also `sessionStorage`** (the oidc-client-ts default is `localStorage`). It holds the
  PKCE verifier and nonce of a redirect in flight, which only the tab that started it needs; the
  callback and the silent-renew iframe both run in that tab's browsing context. Abandoned sign-ins
  and the end-session state (no `/signout-callback` route reads it back) no longer pile up in
  `localStorage`, and every `oidc.*` key left there is legacy, so the cleanup can drop them all.
  Rejected: keep the default (leaves OIDC data in `localStorage`). Only cost: a popup sign-in would
  not see the state, and the SPA uses no popup flow.
- **Cleanup on every load, no "done" flag.** Removing `oidc.*` keys from `localStorage` is
  idempotent and cheap; a flag would be one more `localStorage` key. Runs at module load in
  `authConfig.ts`, before `userManager` exists.
- **Keep `offline_access`** (given): without a refresh token, silent renew uses the iframe flow,
  which third-party-cookie blocking breaks. Mitigated by revocation on sign-out and rotation on
  OpenIddict.
- **`revokeTokenTypes: ['refresh_token', 'access_token']`** instead of the default order (access
  first). oidc-client-ts revokes in array order and stops at the first failure; the refresh token is
  the long-lived one, and an access-token revocation can fail (e.g. a provider that rejects a JWT
  access token). Rejected: refresh token only (OpenIddict does honour access-token revocation at
  its own userinfo endpoint).
- **`logout` fallback:** on any failure, `removeUser()` then a second `signoutRedirect()`. With no
  stored user the retry skips revocation and sends `client_id` instead of `id_token_hint`, so the
  IdP session still ends. Rejected: only `removeUser()` (leaves the IdP cookie, so the next Login
  signs straight back in on a shared machine).
- **Silent-renew error:** `removeUser()` in `try`, React state cleared in `finally`, so a storage
  error can't keep the UI signed in.
- **`AdminRoute`** computes `signedOut` before the `userInfo` wait: an expired user gets no
  `userInfo` (the IdP's userinfo returns 401), so checking it afterwards would hang on "Loading…".
- **OpenIddict existing databases:** `DbInitializer` only creates missing clients, so a small
  `AddMissingPermissionAsync` (`HasPermissionAsync` → `PopulateAsync` → `UpdateAsync`) adds the
  revocation permission to an existing `mango-spa` row. Rejected: a general client re-sync (would
  also overwrite URIs changed through the admin `/api/clients` endpoints), and telling developers to
  drop the database.
- **OpenIddict rotation:** rolling refresh tokens are on — `DisableRollingRefreshTokens()` is not
  called; OpenIddict 7.6 defaults: 30 s reuse leeway, 14-day refresh-token lifetime with sliding
  expiration. Lifetimes left as is (out of scope).
- **Duende, no change:** `mango-spa` exists in `Identity.API/sd.json` (public,
  `RequireClientSecret: false`, `AllowOfflineAccess: true`, `AllowedCorsOrigins` 5173). Duende 7.4.7
  enables the revocation endpoint by default (`EndpointsOptions.EnableTokenRevocationEndpoint`,
  `connect/revocation`, in discovery) and nothing in `IdentityServerExtensions.cs` disables it, so
  revocation works for the public client with CORS from `AllowedCorsOrigins`.
- **e2e harness changed although not in the brief:** `support/api.ts` read the OIDC user from the
  `localStorage` part of Playwright's storage state, and signed-in specs relied on it. Without the
  change every signed-in spec would land on a signed-out SPA. `auth.setup.ts` writes
  `.auth/<role>.session.json`; the shared `test` fixture seeds it with `addInitScript` (only keys
  not already present, so a renewed user in the same tab is kept); `regressions.spec.ts` now
  imports that `test`.
- **No spec under `specs/`** (reversed): implement-ticket Step 1 asks non-feature tickets for a spec
  when they change user-facing behaviour, and this one does. `specs/spa-token-storage/` was added
  after implementation (see Session Log).

### Review fixes (code review, 2026-12-05)
1. **Sign-out reaches the other tabs** (medium). `logout` posts `signed-out` on a
   `BroadcastChannel('mango-auth')` (feature-detected; closed in the effect cleanup). A receiving
   tab that holds a user sets `isSigningOut`, calls `stopSilentRenew()`, `revokeTokens()` (failure
   logged and ignored), `removeUser()`, then clears React state. Additions to the brief:
   `stopSilentRenew()` in the receiver too (same rotation race as fix 3), and tabs without a stored
   user ignore the message, so a signed-out tab's protected links are not bounced to `/`.
   Rejected: revoking all of the user's tokens server-side at end-session — it would also sign the
   user out on other devices.
2. **Return to the starting page** (medium). `login()` passes
   `url_state: pathname + search + hash` (from `window.location`: `AuthProvider` sits outside
   `BrowserRouter`). `AuthCallback` navigates to `user.url_state` only if it starts with `/` but
   not `//` or `/\`, else `/`. oidc-client-ts carries `url_state` in the `state` query parameter, so
   it is attacker-editable on `/callback`; the check stops an open redirect.
3. **`stopSilentRenew()` first in `logout`** (low), so no renewal rotates the refresh token while it
   is being revoked. No restart is needed: sign-in is a full-page redirect that rebuilds the
   `UserManager`.
4. **Fallback keeps `id_token_hint`; no escaping rejection** (low). The `id_token` is read before
   the first `signoutRedirect()` (which may already have removed the user when it fails), passed to
   the retry, and the retry's error is caught and logged (`Sign-out retry failed:`), resetting
   `isSigningOut`.
5. **Guards don't sign back in during sign-out** (low). Deviation from the brief: `isSigningOut` is
   React **state** in the context, not a ref. It is set synchronously at the start of `logout`,
   long before `removeUser()` clears the user, so every render with `user = null` sees it; reading a
   ref during render is what the React `refs` lint rule flags (react-hooks 7.1.x, held at 7.0.1 —
   `frontend-spa.md`), which would add a site when the hold is lifted. While it is set, the guards
   return `<Navigate to="/" replace />` rather than nothing or "Loading…": in a tab signed out by
   another tab, a blank or loading page would never resolve; `/` is public and shows Login. In the
   signing-out tab the client-side navigation does not cancel the end-session redirect.
6. **e2e seeds once per tab** (low): the init script sets a `sessionStorage` marker
   (`e2e.session-seeded`) on the tab's first SPA load and skips later loads, so a future logout
   spec sees a real sign-out.
7. **Memory note** (nit): `identity.md` now says access-token revocation does not reach the APIs
   (local JWT validation); only the refresh token and OpenIddict's userinfo honour it.
- **Skipped:** unit tests for `AddMissingPermissionAsync` — OpenIdentity.App has no test project;
  that setup belongs to TEST-INT-001.

## Gotchas
- With `revokeTokensOnSignout`, `signoutRedirect()` revokes **before** it removes the user, and
  throws if discovery lacks `revocation_endpoint` or the IdP rejects the call — so without the
  fallback, Logout would silently do nothing and keep the tokens.
- oidc-client-ts raises `userLoaded` after revoking (it stores the user without the refresh token),
  so `AuthContext` refetches userinfo with the revoked access token during sign-out; the 401 logs
  `Failed to fetch user info` just before the redirect. Harmless.
- Playwright's `storageState` persists cookies and `localStorage` (and optionally IndexedDB), never
  `sessionStorage`.
- Duende 7's `RefreshTokenUsage` defaults to `ReUse` (its XML docs: "Defaults to reusable tokens"),
  not `OneTimeOnly`.

## Open Questions
- **Refresh-token rotation under Duende.** `mango-spa` refresh tokens are not rotated there
  (`ReUse` default, 30-day absolute lifetime). Setting `"RefreshTokenUsage": "OneTimeOnly"` on the
  client in `sd.json` is a one-line change, but Duende has no reuse leeway, and `useApiClient`
  starts one `signinSilent()` per concurrent 401 (SPA-DEBT-001), so parallel refreshes would hit
  `invalid_grant` and fall back to a full redirect. Suggest doing it with or after SPA-DEBT-001.
- **Short refresh-token lifetime on OpenIddict** (backlog item 2 says "short lifetime"): left at the
  14-day sliding default; pick a value with the product owner.

## Blockers

## Session Log
### 2026-12-05
- Branched from `origin/master` (`194aba7`). The user asked for this ticket to be implemented
  directly, so the plan was written and work proceeded without pausing for approval.
- Found that the OpenIddict server registered no revocation endpoint at all (not only the missing
  client permission), and that the e2e harness read the OIDC user from `localStorage`.
- Lead instructions mid-task: decide without asking and record decisions here; do not start the
  AppHost or run Playwright (parallel agents). `tests/e2e` was only type-checked.
- First `dotnet build` was aborted and re-run, which left some projects up to date (105 warnings);
  a `--no-incremental` build gave the comparable 108.
- Verification green (see Step 3). Three code commits, then memory + ticket. Status
  `awaiting_approval` for PR review; not pushed.
- Code review: merge after fixes. Applied fixes 1–7 (cross-tab sign-out over `BroadcastChannel`,
  return path through `url_state` with a same-origin check, `stopSilentRenew()` before revoking,
  `id_token_hint` and a caught retry in the fallback, `isSigningOut` guard state, e2e seeding once
  per tab, access-token revocation note). Skipped the `AddMissingPermissionAsync` tests
  (TEST-INT-001). `isSigningOut` is state rather than the suggested ref (see Decisions). Lint,
  build, e2e typecheck, solution build (108 warnings, unchanged) and harness check green; no `.cs`
  changed. AppHost and Playwright still not run.
- Spec added after implementation: `specs/spa-token-storage/` (spec, acceptance criteria, test plan),
  written from the Plan, Decisions and verification evidence. AC-1, AC-2, AC-14 and the
  no-new-dependency check are ticked with evidence (the lead's Playwright runs, 22 passed under
  OpenIddict and under Duende, and the storage the setup project saved); AC-3 to AC-13 and the
  revoked-refresh-token check wait for the manual steps.
- 2026-12-05: PR #56 merged into master as `17d9973`. Spec status set to `shipped`, ticket `completed`.
