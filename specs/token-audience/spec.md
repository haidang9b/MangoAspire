# Token audience per API, Orders scope check, service-to-service identity

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-05

## Problem
Security finding SEC-AUTH-002 (backlog `docs/audits/2026-12-05-security-tech-debt-backlog.md`,
item 9: P1, severity Medium).

- **No audience check.** Every API validates bearer tokens with `ValidateAudience = false`
  (`Mango.Infrastructure/Extensions/JwtAuthenticationExtensions.cs`, and Mango.Orchestrators' own
  copy). Any token the active identity provider signs is accepted by every API, whoever it was
  issued for. For example, OpenIddict's client-credentials client `mango-services` may request
  the `mango` scope, and its token (subject = the client id) passes every `ApiScope` check today.
- **Orders checks no scope.** `Orders.API/Routes/OrderEndpoints.cs` uses a bare
  `.RequireAuthorization()`, so any signed-in token is enough. The `mango` scope is not checked.
- **Neither provider issues a per-API audience.** Duende emits only its static
  `{issuer}/resources` audience (`EmitStaticAudienceClaim`). OpenIddict stamps every user token
  with the single resource `mango`.
- **Service-to-service calls have no identity of their own.** ShoppingCart → Coupons and
  ChatAgent → ShoppingCart/Coupons forward the user's token (`AddAuthToken()`).

Threat: an attacker who gets any token from the provider (a token for another client, another API,
or a machine client) can replay it against any Mango API. Severity: Medium (needs a valid token from
the same provider).

## User & outcome
Shoppers and admins see no change. The SPA (`mango-spa`) and Mango.Web (`mango`) keep working under
both identity providers, including calls through the gateway. A security reviewer can show that:

- each API accepts only tokens whose `aud` names that API;
- Orders refuses a token without the `mango` scope with 403;
- a token for another audience, or with none, gets 401.

## Scope
### In
- One audience (API resource) per business API: Products, Coupons, ShoppingCart, Orders, ChatAgent
  and Mango.Orchestrators. The names are shared constants that both providers and the APIs use.
- **Duende** (`Identity.API`): an `ApiResource` per audience, each holding the `mango` scope, so a
  token for the `mango` scope carries every API audience.
- **OpenIddict** (`OpenIdentity.App`): user tokens granted the `mango` scope carry every API audience. The `mango` scope's
  resources are seeded as the six audiences, and an existing (already seeded) database is updated
  on start.
- `AddMangoJwtAuthentication()` takes the service's audience and sets `ValidateAudience = true`.
  Every API uses it, Mango.Orchestrators included (it still had its own JwtBearer setup).
- Orders routes require the `ApiScope` policy.
- Coupons lookup by code requires a signed-in caller with the `mango` scope (OQ-1). The
  `tests/e2e` coupon spec follows.
- `GET /api/products/stock-levels` is admin-only (OQ-3). The `tests/e2e` low-stock spec follows.
- Service-to-service calls keep forwarding the user's token (OQ-2). No API accepts a
  client-credentials token, because none carries an API audience.
- Unit tests: a wrong or missing audience gets 401 on every API, a token without the scope gets 403
  on Orders, and each service's own audience is wired.
- Docs and identity memory.

### Out
- Removing committed client secrets (`OpenIdentity.App/appsettings.json` `MangoServices`, Duende
  `sd.json`): SEC-CRED-001.
- Picking one identity provider: REFACTOR-IDP-001 is undecided, so both must work.
- Client credentials or token exchange for service-to-service calls, and per-API scopes that
  narrow a user token to fewer audiences. OQ-2 defers them.
- Merging the two admin policies (`AuthPolicies.AdminOnly`, `AuthorizationOptionsExtensions.AdminPolicy`).
  Both stay, unchanged.
- ChatAgent rate limiting and chat history (SEC-CHAT-001); coupon limits (BUG-COUPON-001).

## Constraints & assumptions
- **Depends on SEC-AUTH-001** (the shared `AddMangoJwtAuthentication()`), which is not merged. This
  branch carries SEC-AUTH-001's commits, merged up to date with master, so the PR to master ships
  both.
- **Both providers.** REFACTOR-IDP-001 is open. Every change is made in Duende and in OpenIddict,
  and both must issue the same audience names.
- **Shared persistent dev database.** OpenIddict seeds into the shared `openidentitydb`. Seeding must
  update an existing `mango` scope record, not only create one on an empty database. No schema
  change and no migration: scope resources are an existing column.
- **Tokens issued before the change** carry no API audience (Duende: only `{issuer}/resources`;
  OpenIddict: `mango`). After the upgrade they get 401 until the client signs in again or refreshes
  its token.
- **Technical impact:**
  - `Mango.Core.Auth`: an audience constants class.
  - `Mango.Infrastructure`: `AddMangoJwtAuthentication(configuration, audience)`.
  - Every API's `Extensions/IServiceCollectionExtensions.cs` passes its audience.
  - Mango.Orchestrators drops its inline JwtBearer and policy setup.
  - `Orders.API/Routes/OrderEndpoints.cs`: `ApiScope` on the group.
  - `Identity.API/Extensions/IdentityServerExtensions.cs`: `AddInMemoryApiResources`.
  - `OpenIdentity.App`: `AuthorizationController` (`SetResources`) and `DbInitializer` (seed and
    update the `mango` scope's resources).
  - No feature slice, endpoint, DTO, migration or frontend source changes.
- **Edge cases:**
  - Duende emits one `aud` value per resource plus its static audience; OpenIddict emits an `aud`
    array. JwtBearer accepts a token when any `aud` value matches.
  - Scope claims keep both providers' shapes. `RequireMangoScope()` is unchanged.
  - No i18n, currency or timezone impact.

## Open questions
- [x] OQ-1: Does `GET /api/coupons/{code}` require a signed-in caller with the `mango` scope (SEC-AUTH-001), or stay anonymous (COUPON-ADMIN-001)? — owner: security lead / PO
- [x] OQ-2: For service-to-service calls (ShoppingCart → Coupons, ChatAgent → ShoppingCart/Coupons), keep forwarding the user's token, or give services their own identity (client credentials or token exchange with narrow scopes)? — owner: security lead / PO
- [x] OQ-3: Does `GET /api/products/stock-levels` stay public (LOW-STOCK-001), or become admin-only like every other non-catalogue Products route (SEC-AUTH-001)? — owner: PO / security lead

## Related
- Ticket: `.agent/tickets/SEC-AUTH-002/ticket.md`
- Depends on: `.agent/tickets/SEC-AUTH-001/ticket.md`
- Backlog: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, items 0, 9 and 17
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md), [identity](../../.agent/memory/domains/identity.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
