# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks.

The six business APIs are Products.API, Coupons.API, ShoppingCart.API, Orders.API, ChatAgent.App and
Mango.Orchestrators. Their audiences are `products-api`, `coupons-api`, `shoppingcart-api`,
`orders-api`, `chatagent-api` and `orchestrators-api`.

- [x] AC-1: Given a token signed by the identity provider whose `aud` names other Mango APIs but not
  the receiving one, when it calls a protected route of any of the six APIs, then the API answers 401.
  - Evidence: `dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj` -> Passed: 71. xUnit `AddMangoJwtAuthentication_When_TokenNamesOnlyOtherApis_Then_Returns401` (one case per audience, six) through the real auth middleware; Orders route: `MapOrdersApi_When_TokenIsForAnotherApi_Then_Returns401`. Every API uses that extension with its own audience (AC-4). With `ValidateAudience = false` the six cases fail (red check, 2026-12-05).
- [x] AC-2: Given a token signed by the identity provider with no `aud` claim, when it calls a
  protected route of any of the six APIs, then the API answers 401.
  - Evidence: xUnit `AddMangoJwtAuthentication_When_TokenHasNoAudience_Then_Returns401` and `AddMangoJwtAuthentication_When_TokenNamesOnlyTheProviderStaticAudience_Then_Returns401` (six cases each), in `dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj` -> Passed: 71.
- [x] AC-3: Given a token signed by the identity provider whose `aud` includes the receiving API's
  audience (alone, or among the other APIs' audiences) and that carries the `mango` scope, when it
  calls an `ApiScope` route, then the API lets it through (neither 401 nor 403).
  - Evidence: xUnit `AddMangoJwtAuthentication_When_TokenNamesOnlyThisApi_Then_LetsItThrough`, `AddMangoJwtAuthentication_When_TokenNamesEveryApi_Then_LetsItThrough` (six cases each), `MapOrdersApi_When_UserTokenHasMangoScope_Then_LetsItThrough`.
  - Evidence: lead e2e, 2026-12-05, branch at `e48b2ae`: `pnpm --dir tests/e2e test` -> "50 passed (1.2m)" under Duende and "50 passed (46.9s)" under OpenIddict (`--IdentityType OpenIddict`): the SPA's real tokens reach every API through the gateway.
- [x] AC-4: Given any of the six APIs, when its services are registered, then its JWT bearer options
  validate the audience and accept only that API's own audience.
  - Evidence: `dotnet test MangoAspire.sln` -> 634 passed, 0 failed, including `AddServices_When_Registered_Then_AcceptsOnlyTheProductsAudience`, `AddServices_When_Registered_Then_AcceptsOnlyTheCouponsAudience`, `AddServices_When_Registered_Then_AcceptsOnlyTheShoppingCartAudience`, `AddServices_When_Registered_Then_AcceptsOnlyTheOrdersAudience`, `AddServices_When_Registered_Then_AcceptsOnlyTheChatAgentAudience`, `AddServices_When_Registered_Then_AcceptsOnlyTheOrchestratorsAudience`; `AddMangoJwtAuthentication_When_Registered_Then_ValidatesTheGivenAudienceOnly`.
- [x] AC-5: Given a user signed in to the SPA (`mango-spa`) under Duende, and again under OpenIddict,
  when the SPA's access token is read, then its `aud` contains all six API audiences.
  - Evidence: lead e2e, 2026-12-05, branch at `e48b2ae`: `pnpm --dir tests/e2e test` -> "50 passed (1.2m)" under Duende and "50 passed (46.9s)" under OpenIddict (`--IdentityType OpenIddict`), both including `token-audience.spec.ts` "names every API audience for the admin" and "names every API audience for the customer". On OpenIddict 7.6 this shows the token resources become `aud`.
- [x] AC-6: Given a user signed in to Mango.Web (`mango`) under either provider, when Mango.Web lists
  products, opens the cart, applies a coupon, checks out and lists orders, then no call fails with 401.
  - Evidence: lead 2026-12-05 on `3061cb0`, Duende: a scripted Playwright browse of Mango.Web (`https://localhost:7188`) as the seed customer signed in through Identity.API, added a product from `/Home/Details`, applied `10OFF` on `/Cart/Index`, checked out to `/Cart/Confirmation` and opened `/Order/Index` (10 rows) -> `1 passed (20.9s)`, "Mango.Web 4xx/5xx responses: none". OpenIddict: Mango.Web requests the `mango` scope (`src/UI/Mango.Web/appsettings.json` `Scopes: ["mango"]`), which is what grants the six audiences after the review fix, and `regressions.spec.ts` "the Mango.Web home page renders" passed in the lead's real OpenIddict run ("50 passed"); the full browse ran on Duende only.
- [x] AC-7: Given an OpenIddict database seeded before this change (the `mango` scope's resources are
  `mango`), when OpenIdentity.App starts, then the `mango` scope's resources are exactly the six API
  audiences.
  - Evidence: lead check, 2026-12-05, on the existing shared dev volume: `SELECT "Resources" FROM "OpenIddictScopes" WHERE "Name" = 'mango'` in `openidentitydb` -> `["products-api","coupons-api","shoppingcart-api","orders-api","chatagent-api","orchestrators-api"]`, which was `["mango"]` before the OpenIddict run.
- [x] AC-8: Given a token for Orders' audience without the `mango` scope, when it calls
  `GET /api/orders` or `GET /api/orders/{id}`, then Orders answers 403; with no token, it answers 401.
  - Evidence: `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> Passed: 33. xUnit `MapOrdersApi_When_TokenForOrdersLacksMangoScope_Then_Returns403`, `MapOrdersApi_When_NoToken_Then_Returns401`, `MapOrdersApi_When_Mapped_Then_RouteRequiresApiScope` (both routes). The 403 and metadata cases fail against the old default policy (red check, 2026-12-05).
- [x] AC-9: Given an anonymous caller, when it calls `GET /api/coupons/{code}`, then Coupons answers
  401. A signed-in customer gets 200, with the coupon or a null payload for an unknown or inactive
  code. (OQ-1)
  - Evidence: xUnit `MapCouponEndpoints_When_GettingCouponByCode_Then_RequiresApiScope` (the lookup carries `ApiScope`), `AddMangoJwtAuthentication_When_NoToken_Then_Returns401` and `AddMangoJwtAuthentication_When_TokenNamesOnlyThisApi_Then_LetsItThrough` (an `ApiScope` endpoint: 401 without a token, through with one), `HandleAsync_When_CouponIsInactive_Then_ReturnsNullData` (null payload).
  - Evidence: lead e2e, 2026-12-05, branch at `e48b2ae`: `pnpm --dir tests/e2e test` -> "50 passed (1.2m)" under Duende and "50 passed (46.9s)" under OpenIddict (`--IdentityType OpenIddict`), including `coupons.spec.ts` "refuse an anonymous lookup by code with 401, and answer a signed-in shopper".
- [x] AC-10: Given a client-credentials token (OpenIddict `mango-services` with the `mango` scope, or
  Duende `client`), when it calls any of the six APIs, then the API answers 401, because the token
  names no API audience. (OQ-2)
  - Evidence: lead manual check with real tokens through the gateway (`https://localhost:7000`), 2026-12-05:
    - Duende `client` token (`scope=read`, `aud` = `https://localhost:8080/resources` only): `GET /api/orders`, `GET /api/carts/x` and `GET /api/coupons/ABC` -> 401.
    - OpenIddict `mango-services` token (`scope=mango`, a JWT with no `aud`): the same three, plus `GET /api/products/stock-levels` -> 401.
  - Evidence: mechanism unit-tested: `AddMangoJwtAuthentication_When_TokenHasNoAudience_Then_Returns401` (OpenIddict client credentials get no resources) and `AddMangoJwtAuthentication_When_TokenNamesOnlyTheProviderStaticAudience_Then_Returns401` (Duende `client`).
- [ ] AC-11: Given a signed-in user's request, when ShoppingCart looks a coupon up in Coupons (apply
  coupon, checkout), or ChatAgent calls ShoppingCart and Coupons, then the receiving API accepts the
  forwarded user token. (OQ-2)
  - Evidence: partly verified. ShoppingCart → Coupons with the forwarded user token passed under both providers in the lead's e2e runs (`pnpm --dir tests/e2e test` -> "50 passed" each): coupon apply and checkout in `coupons.spec.ts` "the cart refuses to apply it, and checkout refuses a cart that already holds it", and the real checkout in `checkout-health.spec.ts`. ChatAgent → ShoppingCart/Coupons was not exercised: the model endpoint is unreachable from the lead's machine. Still open: ask the chat agent to add to cart and to check a coupon.
- [x] AC-12: Given the AppHost running under Duende, and again under OpenIddict, when the e2e suite
  runs (catalog, cart, coupons, checkout, orders, admin coupons, checkout health, low stock, settings,
  all through the gateway), then every test passes.
  - Evidence: lead e2e, 2026-12-05, branch at `e48b2ae`: `pnpm --dir tests/e2e test` -> "50 passed (1.2m)" under Duende and "50 passed (46.9s)" under OpenIddict (`--IdentityType OpenIddict`), exit 0 both times. The Identity.API and OpenIdentity.App processes were confirmed for the respective runs.
- [x] AC-13: Given an anonymous caller, when it calls `GET /api/products/stock-levels`, then
  Products answers 401; a customer gets 403 and an admin gets 200 with the stock levels. (OQ-3)
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 101. xUnit `MapProductsApi_When_RouteIsStockLevels_Then_RequiresAdminOnly`; the `AdminOnly` outcomes `AuthorizeAsync_When_CustomerHasMangoScope_Then_AdminOnlyFails` (403) and `AuthorizeAsync_When_AdminHasMangoScope_Then_AdminOnlySucceeds`; no token gets 401 (`AddMangoJwtAuthentication_When_NoToken_Then_Returns401`).
  - Evidence: lead e2e, 2026-12-05, branch at `e48b2ae`: `pnpm --dir tests/e2e test` -> "50 passed (1.2m)" under Duende and "50 passed (46.9s)" under OpenIddict (`--IdentityType OpenIddict`), including `low-stock.spec.ts` "stock levels are admin-only, …".

## Non-functional
- [x] Security: no new unauthenticated surface. The coupon lookup loses its anonymous access, and no
  API accepts a token without its own audience.
  - Evidence: xUnit `MapProductsApi_When_AnyRouteIsAnonymous_Then_ItIsAKnownCatalogRead` (only the three catalogue reads are anonymous), `MapCouponEndpoints_When_GettingCouponByCode_Then_RequiresApiScope`, `MapOrdersApi_When_Mapped_Then_RouteRequiresApiScope`, and the audience cases under AC-1 and AC-2.
- [x] Build: no new compiler warnings against the post-merge baseline, and `dotnet format` reports
  nothing in changed files.
  - Evidence: `dotnet build MangoAspire.sln --no-incremental` -> "106 Warning(s)", "0 Error(s)"; the unique warning lines are identical to the post-merge baseline (106). `dotnet format MangoAspire.sln --verify-no-changes --include <the 36 .cs files changed against origin/master>` -> `format-verify exit=0`.

## Out of scope (reminder)
- Removing committed client secrets (SEC-CRED-001), picking one provider (REFACTOR-IDP-001), client
  credentials or token exchange between services, per-API scopes in the SPA or Mango.Web, merging the
  two admin policies.
