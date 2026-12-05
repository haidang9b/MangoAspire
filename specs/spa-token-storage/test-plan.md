# Test plan

## Coverage strategy
Most of this change is SPA behaviour at runtime: what lands in browser storage, the requests sign-out
sends, and how the route guards react to an expired or vanished session. The SPA has no unit-test
runner, and OpenIdentity.App has no test project (TEST-INT-001), so there is no Unit (xUnit) or
Integration coverage.

- **Lint/Build** (`pnpm --dir src/UI/mango-ui lint` and `build`, `pnpm --dir tests/e2e typecheck`,
  `dotnet build MangoAspire.sln`) only shows the changed code compiles and passes lint. It proves
  none of the behaviours below.
- **e2e** is the Playwright suite in `tests/e2e` (`pnpm --dir tests/e2e test`), run against the
  live AppHost once with `IdentityType=OpenIddict` and once with `Duende`. It signs in through the
  real login form and drives signed-in pages and gateway calls; it has no sign-out, expiry or
  multi-tab spec.
- **Manual** is the ticket's manual test steps 1–12 (Plan → Verification), run once per provider.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |              |             |     x      |   x    |  x  |
| AC-2  |              |             |     x      |   x    |  x  |
| AC-3  |              |             |     x      |   x    |     |
| AC-4  |              |             |     x      |   x    |     |
| AC-5  |              |             |     x      |   x    |     |
| AC-6  |              |             |     x      |   x    |     |
| AC-7  |              |             |     x      |   x    |     |
| AC-8  |              |             |     x      |   x    |     |
| AC-9  |              |             |     x      |   x    |     |
| AC-10 |              |             |     x      |   x    |     |
| AC-11 |              |             |     x      |   x    |     |
| AC-12 |              |             |     x      |   x    |     |
| AC-13 |              |             |     x      |   x    |     |
| AC-14 |              |             |     x      |        |  x  |

AC-6 is the only backend AC (OpenIdentity.App), so its Lint/Build is `dotnet build`; every other
Lint/Build mark is the SPA's lint and build (AC-14 also the e2e typecheck).

## Scenarios
- Priority 1 (main flow), per provider: sign in, the user is in `sessionStorage` and no `oidc.*` key
  is in `localStorage` (AC-1, AC-2); Logout sends both revocation requests, then the end-session
  redirect, and the copied refresh token gets `invalid_grant` (AC-5, Security); the full e2e suite
  passes (AC-14).
- Priority 2 (functional): legacy `oidc.*` keys removed on load (AC-3); an OpenIddict database seeded
  before the change gains `ept:revocation` (AC-6); return to the starting page after sign-in
  (AC-12); a new tab signs in again without a password (AC-4).
- Priority 3 (unhappy / edge): revocation blocked, then end-session blocked too (AC-7); expired user
  on `/orders` and `/admin/products` (AC-10); silent renew blocked (AC-11); tampered `state` with
  `//` or `/\` (AC-13).
- Priority 4 (rare): logout from a protected page starts no sign-in (AC-8); sign-out in one tab
  reaches a second tab, while a signed-out tab ignores the broadcast (AC-9).

## Risks
- Eleven of the fourteen ACs (AC-3 to AC-13), and the revoked-token security check, rest on manual
  steps that nobody has run yet: the AppHost was not started while the ticket was implemented.
  Until they run, revocation, cross-tab sign-out, expiry handling and the return path are
  unverified at runtime.
- A Playwright logout spec could automate AC-5, AC-8, AC-9 and the revoked-token check: the e2e
  fixture already seeds `sessionStorage` once per tab, so a spec sees a real sign-out.
- AC-2's evidence comes from the Duende run only; the OpenIddict run's saved storage was
  overwritten. The storage keys come from SPA config, which does not change with the provider.
- No unit tests cover `DbInitializer.AddMissingPermissionAsync` (TEST-INT-001), so AC-6 depends on
  manual step 5.
- The e2e suite needs `.auth/<role>.session.json` from `auth.setup.ts`; run the setup project first.
