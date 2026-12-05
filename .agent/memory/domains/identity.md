# Identity — the Duende / OpenIddict provider switch

Two identity providers exist and are **mutually exclusive**: `Identity.API` (Duende IdentityServer)
and `OpenIdentity.App` (OpenIddict). The AppHost starts exactly one.

## The switch

- `IdentityType` (`Duende` | `OpenIddict`) is read from `appsettings.json`, the `IdentityType` /
  `IDENTITY_TYPE` environment variables, or `--IdentityType`. **Unrecognised values throw at
  startup** — deliberately, so a typo cannot silently boot the wrong provider.
- Only the selected provider is registered; every consumer binds to a single `identityRef`.
- The authority is propagated as `ServiceUrls__IdentityApp` from the resolved `identityEndpoint`
  rather than being configured per service. JWT `Authority` binds from `ServiceUrls:IdentityApp`, so
  **no provider-specific branching remains in the microservices**.

## Seed accounts

`SeedUsersOptions` (`Mango.Core.Options`) gives both providers one seed-account contract with **fixed
IDs**, which keeps the OIDC `sub` claim stable across a provider switch. Changing those IDs
invalidates existing tokens and any data keyed by `sub`.

## Scope policy — the whitespace trap

Duende emits one claim per scope; OpenIddict emits a single space-delimited claim. A
`RequireClaim("scope", "mango")` policy therefore passes under one provider and fails under the
other. `ApiScope` policies use a **whitespace-splitting assertion** instead, so both token shapes
satisfy them. Do not revert this to `RequireClaim`.

The assertion lives once, in `RequireMangoScope()` inside `Mango.Infrastructure`'s
`AddMangoJwtAuthentication()`, which every API calls (SEC-AUTH-001). Products.API and Coupons.API
had no authentication at all before that ticket.

## Signing keys are runtime-generated, never committed

Duende's `AddDeveloperSigningCredential()` writes `tempkey.jwk` and automatic key management writes
`keys/is-signing-key-*.json`, both in `Identity.API`'s content root. Both are git-ignored and
excluded from build/publish output in `Identity.API.csproj`. The Web SDK treats every `*.json` as
`Content`, so without that exclusion the private key ships in `bin/` and container images. They used
to be committed; SEC-AUTH-001 rotated them by deleting them.
Deleting them rotates the key: the provider generates new ones on its next start and stops
publishing the old key in JWKS, so every outstanding Duende token is rejected.

## Roles

`Admin` comes only from `SeedUsers`; self-registration in both providers always assigns `Customer`
(`Mango.Core.Auth.AuthRoles`). Both register forms used to offer a role picker that granted `Admin`.
Accounts created that way before SEC-AUTH-001 still hold the role. `RequireRole` compares
ordinally, so the casing in `SeedUsers` must be exactly `Admin`. JwtBearer maps the inbound `role`
claim to `ClaimTypes.Role`. Duende's register action also adds a stray `role: User` claim. It grants
nothing.

## Client configuration shapes differ

Redirect and post-logout URIs are pushed into whichever provider is active, using that provider's
own configuration shape: `OpenIddict__Clients__*` versus `IdentityServer__Clients__*`.

- The SPA client is seeded **only** by `OpenIdentity.App`.
- Duende declares its clients **statically** in `Identity.API/sd.json`, `mango-spa` included
  (public, `AllowOfflineAccess`, hardcoded `localhost:5173` URIs).

## Token revocation and refresh-token rotation (SEC-SPA-001)

The SPA revokes its tokens on sign-out, so both providers must advertise `revocation_endpoint`.
Revoking the access token does not reach the APIs: they validate JWTs locally, so a revoked access
token keeps working there until it expires. Only the refresh token is really revoked, plus
OpenIddict's own userinfo endpoint (Duende cannot revoke JWT access tokens at all).

- **OpenIddict:** `SetRevocationEndpointUris("/connect/revoke")`, no passthrough. `mango-spa` needs
  `Permissions.Endpoints.Revocation`. `DbInitializer` only creates missing clients, so a permission
  added later must also be added to the existing row (it does this for the revocation permission).
  Rolling refresh tokens are on (OpenIddict default: no `DisableRollingRefreshTokens()`), with a
  30 s reuse leeway and a 14-day lifetime.
- **Duende:** `connect/revocation` is on by default and CORS comes from the client's
  `AllowedCorsOrigins`, so no change was needed. Duende 7 defaults `RefreshTokenUsage` to `ReUse`:
  `mango-spa` refresh tokens are **not** rotated there (open question in SEC-SPA-001).

## Frontends

Neither frontend needed a source change for the switch — both read the resolved endpoint from
configuration:

- `Mango.Web` receives `ServiceUrls__IdentityApp` and `OpenIdConnect__Authority`.
- `mango-ui` receives `VITE_IDENTITY_URL`.

The gateway (YARP) required no change: it proxies the business APIs, and both frontends reach the
identity provider directly.
