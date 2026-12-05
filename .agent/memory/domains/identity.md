# Identity — the Duende / OpenIddict provider switch

Two identity providers exist and are **mutually exclusive**: `Identity.API` (Duende IdentityServer)
and `OpenIdentity.App` (OpenIddict). The AppHost starts exactly one.

## The switch

- `IdentityType` (`Duende` | `OpenIddict`) is read from `appsettings.json`, the `IdentityType` /
  `IDENTITY_TYPE` environment variables, or `--IdentityType`. **Unrecognised values throw at
  startup** — deliberately, so a typo cannot silently boot the wrong provider.
- **Known bug (2026-12-05):** `scripts/run-app.ps1 -IdentityType OpenIddict` still starts Duende. The
  AppHost launch profile (`Properties/launchSettings.json`) sets `IdentityType=Duende`, and
  `dotnet run` lets it override the inherited environment variable. Pass `-- --IdentityType OpenIddict`
  to `dotnet run` instead, and check which provider process started.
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

## Token audience — every user token names every API (SEC-AUTH-002)

Each API validates `aud` against its own name (`ApiAudiences` in `Mango.Core/Auth/ApiAudiences.cs`,
passed to `AddMangoJwtAuthentication(configuration, audience)`). Both providers must issue **all**
of them for a token with the `mango` scope, because the SPA, Mango.Web and service-to-service calls
(`AddAuthToken()` forwards the user's token) reach every API with one token.

- **Duende:** one `ApiResource` per audience holding the `mango` scope, built in code from
  `ApiAudiences` (not `sd.json`). `EmitStaticAudienceClaim` stays on; `{issuer}/resources` is accepted
  by no API.
- **OpenIddict:** `AuthorizationController` sets `ApiAudiences.All` as resources on authorize and on
  every code/refresh exchange, when the token's scopes include `mango` (like Duende). In the exchange,
  `request.GetScopes()` is empty for a code exchange (no `scope` parameter), and OpenIddict restores the
  granted scopes (and any resources the action left unset) only after the action returns (its
  RestoreInternalClaims sign-in handler). So read the granted scopes from `authenticateResult.Principal`
  (the code or refresh token) when the request has none.
  `DbInitializer` keeps the `mango` scope's `Resources` equal to the list, updating an existing row
  (the shared dev volume), like `AddMissingPermissionAsync` does for permissions.
- **Client credentials** get no resources, so no API accepts them (OQ-2: no service identity yet).
- Adding an API: add its constant to `ApiAudiences` and to `All`; both providers pick it up.
  `ApiAudiences.All` must hold every constant (`All_When_Listed_Then_HoldsEveryAudienceConstantOnce`).
- Tokens issued before the change name no API audience and get 401 until the client signs in again.
- Tests can't reach a provider: `tests/Mango.Infrastructure.Tests/Auth/JwtTestPipeline.cs` signs tokens
  with a static key and runs them through the real auth middleware (a static
  `OpenIdConnectConfiguration` set in `Configure`, and `AddRouting()` for the policy cache).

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
(`AuthRoles` in `Mango.Core/Auth/AuthRoles.cs`). Both register forms used to offer a role picker that granted `Admin`.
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
