# Open questions — Token audience per API

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — Does `GET /api/coupons/{code}` require a signed-in caller with the `mango` scope (SEC-AUTH-001), or stay anonymous (COUPON-ADMIN-001)?

**Owner:** security lead / PO · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — require the `mango` scope on the lookup)
**Traced to:** AC-9

### Problem statement
SEC-AUTH-001 and COUPON-ADMIN-001 made opposite calls on the coupon lookup by code. The merge that
brings SEC-AUTH-001 up to date with master has to keep one of them, and the Coupons route tests, the
e2e coupon spec and the docs follow from that choice.

### Background & business context
- Fact: SEC-AUTH-001 put `ApiScope` on the whole `/api/coupons` group because every caller runs in a
  signed-in request and forwards the user's token. Its stated reason: anonymous lookups let anyone
  enumerate coupon codes (commit `cea89bc`; `.agent/tickets/SEC-AUTH-001/ticket.md` → Decisions).
- Fact: COUPON-ADMIN-001, merged to master after SEC-AUTH-001 branched, kept the lookup public:
  `specs/coupon-admin/acceptance-criteria.md` AC-7 ("`GET /api/coupons/{code}` stays open"), the e2e
  test "leave the lookup by code open to anonymous callers" (`tests/e2e/tests/coupons.spec.ts:43`),
  and the route comment "Public: ShoppingCart, the chat agent and both frontends look coupons up by
  code".
- Fact: the security backlog, written on 2026-12-05 after COUPON-ADMIN-001 merged, asks for the
  SEC-AUTH-001 behaviour: "coupon lookup requires the `mango` scope" (backlog item 0, step 5). Item 8
  notes that the seeded coupon codes follow a guessable pattern.
- Fact: every known caller is already signed in. The SPA looks coupons up only from `CartContext`
  behind `ProtectedRoute` (`src/UI/mango-ui/src/context/CartContext.tsx:42`). ShoppingCart, ChatAgent
  and Mango.Web forward the user's token (`AddAuthToken()`:
  `ShoppingCart.API/Extensions/IServiceCollectionExtensions.cs:77`,
  `ChatAgent.App/Extensions/IServiceCollectionExtensions.cs:155`, `Mango.Web/Program.cs:67-82`).
- Goal: stop anonymous enumeration of discount codes without breaking a shopper's cart or checkout.

### Business impact
- Users / UX: none for shoppers, who look coupons up only after signing in.
- Business process & revenue: guessed codes are discount abuse. A lookup that needs an account
  makes guessing slower and attributable.
- Technical & data: one route policy, its unit test, the e2e coupon spec and the docs.
- Operations & support: none.
- Compliance & risk: lowers the exposure of discount codes.
- Downstream: `specs/coupon-admin/` AC-7 (its last sentence is superseded), `tests/e2e/tests/coupons.spec.ts`,
  `docs/api/endpoints.md`, `Coupons.API.Tests/Routes`.
- Cost of delay: the SEC-AUTH-001 merge, and with it this ticket, cannot build green until one
  behaviour is picked.

### Assumptions & constraints
- Assumption: nothing outside this repo (a partner site, a marketing page) looks coupons up
  anonymously. Confirm with the PO.
- Constraint: BUG-COUPON-001 (a parallel branch) adds coupon limits in Coupons.API. This decision
  changes route auth only (hotspot `Coupons.API/Routes/*`).

### Available options
- **A — Keep the lookup anonymous (COUPON-ADMIN-001):** no change for any caller. Pros: no test or doc
  change. Cons: anyone on the internet can probe codes through the gateway, with no rate limit and no
  identity.
- **B — Require `ApiScope` on the lookup (SEC-AUTH-001):** an anonymous lookup gets 401. Pros: closes
  anonymous enumeration; matches the backlog; every caller already sends a token. Cons: the e2e test
  and COUPON-ADMIN-001's AC-7 sentence change. A self-registered customer can still probe codes.
- **C — Keep it anonymous behind a rate limit:** limit lookups per IP at Coupons or the gateway. Pros:
  no caller change. Cons: a new mechanism for one route; per-IP limits are weak behind NAT or proxies;
  still unattributed.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value (code exposure) | Low: codes open to anyone | High: only account holders, attributable | Medium: slowed, not closed |
| User experience | High: no change | High: shoppers are signed in already | High: no change for normal use |
| Technical feasibility | High: nothing to do | High: one route policy | Medium: new limiter config and partitioning |
| Development effort (lower is better) | Low: none | Low: policy, tests, docs | Medium: limiter, tests, gateway or service wiring |
| Risk / compliance (lower is better) | High: enumeration stays open | Low: unknown caller breaks (see Assumption) | Medium: bypassable limits |

Same for all: Operational impact (Low).

**Trade-off:** A wins on effort; B wins on exposure and matches the backlog; C sits between them at
higher effort. Exposure decides it, because the ticket is a security fix and every legitimate caller
already holds a token.

### PO recommendation & rationale
**Recommend B.** Every legitimate lookup already comes with a signed-in user's token, so requiring the
`mango` scope removes anonymous probing at no cost to shoppers, as the backlog asks. Trade-off
accepted: COUPON-ADMIN-001's "stays open" sentence and its e2e test change. A customer account can
still probe codes; BUG-COUPON-001's limits address abuse of a found code.

### Risks & dependencies
- An unknown anonymous consumer would start getting 401. Mitigation: the Assumption above; the
  change is one policy line to revert.

### Stakeholder decision / confirmation
- **Decides:** security lead, with the PO · **Question:** Should the coupon lookup by code require a
  signed-in caller with the `mango` scope (yes / no)? · **Needed by:** before the SEC-AUTH-001 merge
  is committed on this branch
- **Until then:** nothing; the merge resolution depends on it.
- Reverses a shipped spec decision; the lead raises it with the user for explicit confirmation before merge. (COUPON-ADMIN-001, AC-7: "`GET /api/coupons/{code}` stays open".)

### Information gaps
- None.

## OQ-2 — For service-to-service calls (ShoppingCart → Coupons, ChatAgent → ShoppingCart/Coupons), keep forwarding the user's token, or give services their own identity (client credentials or token exchange with narrow scopes)?

**Owner:** security lead / PO · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — keep forwarding the user's token, now audience-checked; no service identity in this ticket)
**Traced to:** AC-10, AC-11

### Problem statement
With per-API audiences, a forwarded user token is accepted downstream only if it names the downstream
API. The backlog asks whether services keep forwarding the user's token or get an identity of their
own. The choice sets which tokens each API must accept and what the identity providers must issue.

### Background & business context
- Fact: ShoppingCart calls Coupons (`GET /api/coupons/{code}` in apply-coupon and checkout). ChatAgent
  calls ShoppingCart (the signed-in user's cart) and Coupons. All three clients use `AddAuthToken()`,
  which copies the incoming request's access token
  (`Mango.Infrastructure/Extensions/IHttpClientBuilderExtensions.cs:38-48`).
- Fact: ChatAgent no longer calls Products. Products reach it over Debezium CDC (`Mango.AppHost/AppHost.cs`,
  the comment above `chatagent-app`).
- Fact: every one of these calls happens inside a user's HTTP request. No background job calls another
  API over HTTP; the saga talks over RabbitMQ (`docs/CHECKOUT_SAGA.md`).
- Fact: cart calls act for one user. ShoppingCart keys carts by the user id, so the receiving API needs
  the user's identity, not the calling service's.
- Fact: each provider has an unused client-credentials client. OpenIddict's `mango-services` may
  request the `mango` scope (`OpenIdentity.App/Data/DbInitializer.cs`, "Mango Services"). Duende's
  `client` may request `read` and `write` (`Identity.API/sd.json`). Their committed secrets are
  SEC-CRED-001.
- Fact: REFACTOR-IDP-001 (keep one provider) is undecided, so any new grant must be built and tested
  in both providers (backlog item 17).
- Goal: least privilege between services without losing the user's identity on user-scoped calls.

### Business impact
- Users / UX: none whichever option wins, if done right.
- Business process & revenue: none.
- Technical & data: token acquisition in callers, new clients and scopes in two providers (B, C), or
  none (A).
- Operations & support: B adds client secrets per service to store and rotate; C adds a grant type to
  run in two providers.
- Compliance & risk: decides how far a stolen or replayed token reaches.
- Downstream: `ShoppingCart.API` and `ChatAgent.App` HTTP clients, both providers' client and scope
  seeding, `AppHost.cs` parameters, SEC-CRED-001 (secret handling), REFACTOR-IDP-001.
- Cost of delay: until decided, the audience design cannot be fixed: forwarding needs every user
  token to name every downstream API.

### Assumptions & constraints
- Assumption: no service needs to call another API outside a user's request in the near term. Confirm
  with the PO before such a feature is planned.
- Constraint: both providers stay (REFACTOR-IDP-001 open).
- Constraint: committed secrets are being removed (SEC-CRED-001). New per-service secrets would need
  the AppHost secret-parameter route from day one.

### Available options
- **A — Keep forwarding the user's token:** with audience validation on, user tokens name every Mango
  API, so forwarded calls keep working and act as the user. No API accepts a client-credentials token,
  because none carries an API audience. Pros: no new secrets, grants or code paths; user identity is
  kept. Cons: a user token is valid at every API, so a compromised service can replay the tokens it
  receives anywhere the user could go.
- **B — Client credentials per calling service, narrow scopes:** ShoppingCart and ChatAgent get their
  own clients with a scope such as `coupons.read` (audience `coupons-api` only). Cart calls still need
  the user, so ChatAgent → ShoppingCart keeps forwarding. Pros: Coupons lookups carry a narrow,
  attributable token. Cons: half the calls stay as in A; adds secrets, token caching and an extra
  Coupons policy (`mango` or `coupons.read`), in two providers.
- **C — Token exchange (RFC 8693):** each service swaps the incoming user token for one that names only
  the target API, keeping the user as subject. Pros: least privilege on every hop with the user kept.
  Cons: a new grant in both providers (a Duende extension grant, OpenIddict's token exchange), an
  exchange per outbound call, and the most testing.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value (blast radius of a leaked token) | Medium: user token works at every API | Medium: narrower only for coupon lookups | High: one audience per hop |
| User binding on user-scoped calls | High: calls act as the user | Medium: cart calls forward as in A, lookups lose the user | High: user kept as subject |
| Technical feasibility | High: works today | Medium: two providers, token cache, dual-scope policy | Unknown — whether OpenIddict 7.6's token exchange works here without custom handlers |
| Operational impact (lower is better) | Low: nothing new | Medium: per-service secrets to store and rotate | Medium: a new grant in two providers |
| Development effort (lower is better) | Low: none | Medium: clients, handlers, seeding twice | High: grant, exchange handler, seeding twice |
| Risk / compliance (lower is better) | Medium: accepted replay risk | Medium: new secrets while SEC-CRED-001 removes old ones | Medium: new grant code in two providers |

**Trade-off:** C wins on least privilege and user binding; A wins on effort, operations and risk; B is a
half measure that adds secrets and still forwards user tokens for carts. Effort decides it now: every
service already receives the full user token from the gateway, so B or C narrow only the outbound
hop, and both cost double while two providers are kept.

### PO recommendation & rationale
**Recommend A.** Forwarding keeps every call bound to the signed-in user at no extra cost, and the new
audience check still closes the real hole: tokens for other clients and machine clients stop working.
Trade-off accepted: a user token stays valid at every Mango API. Revisit C once REFACTOR-IDP-001 leaves
one provider, so it is built once.

### Risks & dependencies
- A compromised service can replay user tokens it receives. Mitigation: short access-token lifetimes
  (existing), and a follow-up for token exchange after REFACTOR-IDP-001.
- Depends on nothing; REFACTOR-IDP-001 only changes when C becomes cheaper.

### Stakeholder decision / confirmation
- **Decides:** security lead, with the PO · **Question:** Keep user-token forwarding for
  service-to-service calls (A), or build client credentials (B) or token exchange (C)? · **Needed by:**
  before the audience design is implemented
- **Until then:** the shared audience validation and the Orders scope check, which every option needs.

### Information gaps
- None.

## OQ-3 — Does `GET /api/products/stock-levels` stay public (LOW-STOCK-001), or become admin-only like every other non-catalogue Products route (SEC-AUTH-001)?

**Owner:** PO / security lead · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — stock levels are admin-only)
**Traced to:** AC-13

### Problem statement
The merge of master into SEC-AUTH-001 changed the stock-levels endpoint's access with no textual
conflict. SEC-AUTH-001 puts `AdminOnly` on the whole `/api/products` group and opts only the
catalogue reads out. LOW-STOCK-001, merged later, added `GET /api/products/stock-levels` to that
group and expected it to stay public. Someone must decide which behaviour ships. The
low-stock e2e test and the Products route tests follow from that choice.

### Background & business context
- Fact: SEC-AUTH-001 protects the `/api/products` group with `AdminOnly` by default, so a route added
  later is protected unless opted out. Its test allows exactly three anonymous routes (two product
  reads and the catalogue types) (`Products.API.Tests/Routes/RouteAuthorizationTests.cs`;
  `docs/api/endpoints.md`, "Apply the policy to the route group").
- Fact: LOW-STOCK-001 left "authentication on the catalogue endpoints (`/api/products`, including
  stock levels)" out of scope: they "stay public", and `PUT`/`DELETE /api/products` "are still open;
  closing them is separate work" (`specs/low-stock-view/spec.md`, Out and Constraints). Its e2e test
  "stock levels stay public, …" reads them anonymously (`tests/e2e/tests/low-stock.spec.ts:76`).
- Fact: only the admin inventory page reads stock levels
  (`src/UI/mango-ui/src/pages/AdminInventoryPage/AdminInventoryPage.tsx:24`, behind `AdminRoute`).
  The response is every product's exact stock plus the store's reorder threshold.
- Goal: expose inventory data only to the people who manage it, without breaking the admin page.

### Business impact
- Users / UX: none. Shoppers never see stock levels; the admin page already sends the admin's token.
- Business process & revenue: exact stock and the reorder threshold are internal figures, for
  example to a competitor watching sell-through.
- Technical & data: one route's policy, a route test, the low-stock e2e test.
- Operations & support: none.
- Compliance & risk: smaller anonymous surface.
- Downstream: `specs/low-stock-view/` (its "stock levels stay public" note is superseded),
  `tests/e2e/tests/low-stock.spec.ts`, `docs/api/endpoints.md`.
- Cost of delay: the merged branch already makes the endpoint admin-only, and the low-stock e2e test
  fails until one side is chosen.

### Assumptions & constraints
- Assumption: no dashboard or partner integration reads stock levels anonymously. Confirm with the
  PO.
- Constraint: the catalogue reads (`GET /api/products`, `GET /api/products/{id}`,
  `GET /api/catalog-types`) stay anonymous: both frontends browse before sign-in (SEC-AUTH-001).

### Available options
- **A — Admin-only (the merged behaviour):** an anonymous call gets 401 and a customer 403. Pros:
  matches the only consumer; keeps SEC-AUTH-001's protected-by-default rule with no exception. Cons:
  the low-stock e2e test and the spec's note change.
- **B — Public (LOW-STOCK-001):** add `AllowAnonymous` to the route and a fourth entry to the allowed
  anonymous routes. Pros: no e2e change. Cons: inventory figures are open to anyone, for no consumer
  that needs it, and the anonymous allow-list grows past the catalogue reads.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value (data exposure) | High: only admins see inventory | Low: anyone can read every stock figure |
| User experience | High: the admin page already sends the token | High: no change |
| Development effort (lower is better) | Low: route test, e2e test update | Low: one attribute, one allow-list entry |
| Risk / compliance (lower is better) | Low: an unknown anonymous reader would break (see Assumption) | Medium: an exception to the protected-by-default rule |

Same for all: Technical feasibility (High), Operational impact (Low).

**Trade-off:** B saves the e2e change; A wins on exposure and keeps one rule for Products. Exposure
decides it, because the only consumer is an admin page that already authenticates.

### PO recommendation & rationale
**Recommend A.** Stock levels serve the admin inventory page only, and LOW-STOCK-001 left them public
only because the whole catalogue was public then. Trade-off accepted: the low-stock e2e test asserts
401/403 for anonymous and customer callers instead of reading anonymously.

### Risks & dependencies
- An unknown anonymous reader would start getting 401. Mitigation: the Assumption above; one
  `AllowAnonymous` reverts it.

### Stakeholder decision / confirmation
- **Decides:** PO, with the security lead · **Question:** Should stock levels be admin-only (yes / no)?
  · **Needed by:** before this branch's PR
- **Until then:** nothing; the merged code already behaves as A.
- Reverses a shipped spec decision; the lead raises it with the user for explicit confirmation before merge. (LOW-STOCK-001: stock levels "stay public".)

### Information gaps
- None.
