# Test plan

## Coverage strategy
Token validation is tested in xUnit without a live identity provider. The tests build the real
`AddMangoJwtAuthentication()` registration, give JwtBearer a static signing key and issuer in place of
the provider's discovery document, mint tokens with chosen `aud` and `scope` values, and run them
through the real authentication and authorization middleware. That gives the HTTP status a client
would see (200, 401 or 403) with no extra test package.

- `Mango.Infrastructure.Tests`: the shared extension, once per API audience (AC-1 to AC-3, AC-10's
  mechanism).
- `Orders.API.Tests`: the real Orders route metadata through that pipeline (AC-8).
- Each API's test project: its `AddServices()` wires its own audience (AC-4), Coupons' lookup policy
  (AC-9).

Neither identity provider has a test project. What they issue (AC-5, AC-7, AC-10 with real tokens)
is checked on the running AppHost: by the e2e suite in `tests/e2e` (a new `token-audience.spec.ts`
reads the SPA's token) or manually. Mango.Web has no UI test, so AC-6 is Manual. The Integration
column is empty because the repo has no integration tests against a live provider.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |      x       |             |            |        |     |
| AC-2  |      x       |             |            |        |     |
| AC-3  |      x       |             |            |        |  x  |
| AC-4  |      x       |             |            |        |     |
| AC-5  |              |             |            |        |  x  |
| AC-6  |              |             |            |    x   |     |
| AC-7  |              |             |            |    x   |     |
| AC-8  |      x       |             |            |        |     |
| AC-9  |      x       |             |            |        |  x  |
| AC-10 |      x       |             |            |    x   |     |
| AC-11 |              |             |            |        |  x  |
| AC-12 |              |             |            |        |  x  |
| AC-13 |      x       |             |            |        |  x  |

## Scenarios
- Priority 1 (main flow): a token naming the API (alone or among all six) with the `mango` scope gets
  through (AC-3); the SPA's token names all six audiences under both providers (AC-5); the existing
  e2e suite passes under both providers (AC-12).
- Priority 2 (functional): each API's registration validates its own audience (AC-4); the OpenIddict
  `mango` scope is updated in an already seeded database (AC-7); forwarded user tokens still work for
  ShoppingCart → Coupons (e2e checkout with a coupon) and ChatAgent → ShoppingCart/Coupons (manual
  chat) (AC-11).
- Priority 3 (unhappy / permission): a token for another API's audience gets 401 on every API
  (AC-1); a token without `aud` gets 401 (AC-2); a client-credentials token gets 401 (AC-10); an
  Orders token without the `mango` scope gets 403, and no token gets 401 (AC-8); an anonymous coupon
  lookup gets 401 (AC-9); anonymous stock levels get 401, a customer's 403 (AC-13).
- Priority 4 (rare): a token issued before the upgrade gets 401 until the client signs in again.
  Manual, not an AC.

### Manual checks on the running stack (once per provider)
1. Sign in to the SPA, decode the access token (browser dev tools, sessionStorage `oidc.user:*`) and
   check that `aud` lists the six audiences (AC-5; the e2e spec does the same).
2. OpenIddict only: in `openidentitydb`, `SELECT "Resources" FROM "OpenIddictScopes" WHERE "Name" = 'mango'`
   returns the six audiences after a restart on an existing database (AC-7).
3. Request a client-credentials token (OpenIddict `mango-services` with `scope=mango`; Duende `client`
   with `scope=read`) and call `GET /api/orders` through the gateway: 401 (AC-10).
4. Sign in to Mango.Web: browse, add to cart, apply a coupon, check out, open orders (AC-6). Ask the
   chat agent to add a product to the cart and to check a coupon (AC-11).

## Risks
- Neither provider is covered by automated tests. A wrong resource definition shows up only as 401s
  on the running stack (AC-5, AC-12).
- The OpenIddict seeding update (AC-7) runs against the shared persistent dev database. It cannot be
  unit tested without a provider test project; TEST-INT-001 owns that.
- Tokens issued before the upgrade fail until the client signs in again or refreshes its token. Run
  e2e after its setup project has signed in again.
- Starting the AppHost for the OpenIddict run: `scripts/run-app.ps1 -IdentityType OpenIddict` starts
  Duende (the launch profile overrides it; a follow-up in the ticket). Use
  `dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj -- --IdentityType OpenIddict`, and
  check that the OpenIdentity.App process is the one running.
- The ChatAgent path (AC-11) needs a reachable model endpoint; the 2026-12-05 run could not cover it.
