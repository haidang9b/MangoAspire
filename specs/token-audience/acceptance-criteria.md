# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks.

The six business APIs are Products.API, Coupons.API, ShoppingCart.API, Orders.API, ChatAgent.App and
Mango.Orchestrators. Their audiences are `products-api`, `coupons-api`, `shoppingcart-api`,
`orders-api`, `chatagent-api` and `orchestrators-api`.

- [ ] AC-1: Given a token signed by the identity provider whose `aud` names other Mango APIs but not
  the receiving one, when it calls a protected route of any of the six APIs, then the API answers 401.
- [ ] AC-2: Given a token signed by the identity provider with no `aud` claim, when it calls a
  protected route of any of the six APIs, then the API answers 401.
- [ ] AC-3: Given a token signed by the identity provider whose `aud` includes the receiving API's
  audience (alone, or among the other APIs' audiences) and that carries the `mango` scope, when it
  calls an `ApiScope` route, then the API lets it through (neither 401 nor 403).
- [ ] AC-4: Given any of the six APIs, when its services are registered, then its JWT bearer options
  validate the audience and accept only that API's own audience.
- [ ] AC-5: Given a user signed in to the SPA (`mango-spa`) under Duende, and again under OpenIddict,
  when the SPA's access token is read, then its `aud` contains all six API audiences.
- [ ] AC-6: Given a user signed in to Mango.Web (`mango`) under either provider, when Mango.Web lists
  products, opens the cart, applies a coupon, checks out and lists orders, then no call fails with 401.
- [ ] AC-7: Given an OpenIddict database seeded before this change (the `mango` scope's resources are
  `mango`), when OpenIdentity.App starts, then the `mango` scope's resources are exactly the six API
  audiences.
- [ ] AC-8: Given a token for Orders' audience without the `mango` scope, when it calls
  `GET /api/orders` or `GET /api/orders/{id}`, then Orders answers 403; with no token, it answers 401.
- [ ] AC-9: Given an anonymous caller, when it calls `GET /api/coupons/{code}`, then Coupons answers
  401. A signed-in customer gets 200, with the coupon or a null payload for an unknown or inactive
  code. (OQ-1)
- [ ] AC-10: Given a client-credentials token (OpenIddict `mango-services` with the `mango` scope, or
  Duende `client`), when it calls any of the six APIs, then the API answers 401, because the token
  names no API audience. (OQ-2)
- [ ] AC-11: Given a signed-in user's request, when ShoppingCart looks a coupon up in Coupons (apply
  coupon, checkout), or ChatAgent calls ShoppingCart and Coupons, then the receiving API accepts the
  forwarded user token. (OQ-2)
- [ ] AC-12: Given the AppHost running under Duende, and again under OpenIddict, when the e2e suite
  runs (catalog, cart, coupons, checkout, orders, admin coupons, checkout health, low stock, settings,
  all through the gateway), then every test passes.
- [ ] AC-13: Given an anonymous caller, when it calls `GET /api/products/stock-levels`, then
  Products answers 401; a customer gets 403 and an admin gets 200 with the stock levels. (OQ-3)

## Non-functional
- [ ] Security: no new unauthenticated surface. The coupon lookup loses its anonymous access, and no
  API accepts a token without its own audience.
- [ ] Build: no new compiler warnings against the post-merge baseline, and `dotnet format` reports
  nothing in changed files.

## Out of scope (reminder)
- Removing committed client secrets (SEC-CRED-001), picking one provider (REFACTOR-IDP-001), client
  credentials or token exchange between services, per-API scopes in the SPA or Mango.Web, merging the
  two admin policies.
