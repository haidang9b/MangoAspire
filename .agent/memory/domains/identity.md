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

Both register it with `AddSeedUsersOptions` (validated at start-up: `Id`, `UserName`, `Role` per
account). Seed passwords live only in each provider's `appsettings.Development.json` (BUGHUNT-001);
a seeder skips an account with no password and logs a warning naming the key. Both seeders check
each role and each account on every start, so an account skipped for a missing password is created
once the password is set; an existing account is never touched. Duende issues `given_name` and
`family_name` from the user's FirstName/LastName columns only, never from stored claims (accounts
registered before BUGHUNT-001 stored them swapped). OpenIdentity.App's seeded clients come from `OpenIddictClientsOptions`
(`OpenIddict:Clients`, validated; defaults = the old inline fallbacks), so both client secrets are now
required at every start, not only when the client row is first created; client ids must not be blank
and redirect/post-logout URIs must be absolute http(s) (REFACTOR-CONFIG-001).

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

Role removal (BUGHUNT-001):
- **OpenIddict:** tokens carry only current role membership: `ApplyRoleClaims` replaces every
  `role` claim, removing all when the user has none. Stored `role` user claims (`role: Admin` on
  pre-SEC-AUTH-001 registrations) are ignored and no longer written. The principal also drops the
  security stamp, which `GetDestinations` would otherwise put in the access token.
- **Duende:** `mango` and `mango-spa` set `UpdateAccessTokenClaimsOnRefresh` in `sd.json`, so a
  refresh re-reads roles. A removed role still lasts up to the 5-minute `UserProfileCache` (nothing
  invalidates it on Duende), and an issued access token keeps it until it expires.

## Sign-in throttling (BUGHUNT-001, SEC-CRED-001)

- Both providers: lockout after 5 failed passwords for 15 minutes (`AddIdentity` options plus
  `lockoutOnFailure: true`); the login page then shows `AccountOptions.LockedOutErrorMessage`.
- Both providers: rate-limiter policy `account`, a fixed window of 10 per minute per client IP, on
  the Login and Register POSTs only; it answers 429. `UseRateLimiter()` sits after `UseRouting()`
  because the policy is endpoint metadata. Browsers reach the IdP directly, so the remote
  IP is the client's; behind a proxy without forwarded headers all clients would share one bucket.
- The token and authorize endpoints are not limited.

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
- **Sign-out pages differ.** Duende skips its logout prompt when the `id_token_hint` is valid, then
  stops on its signed-out page: `AutomaticRedirectAfterSignOut` is `false`, so despite the
  "Redirecting you back" text the user clicks "Return to mango-spa". OpenIdentity.App always asks
  "Do you want to end your session?", then redirects. `tests/e2e/tests/auth-logout.spec.ts` covers both.

## Token pruning (OpenIddict, PERF-API-001)

OpenIdentity.App registers Quartz (in-memory store, `AddQuartzHostedService` with
`WaitForJobsToComplete`) and `UseQuartz()` on OpenIddict's core, the documented setup: an hourly job
deletes tokens and authorizations that are no longer valid once older than 14 days (OpenIddict's
defaults). Until then nothing pruned them; both packages were referenced but never registered. The
OpenIddict 7.10.1 upgrade needs Quartz 4 (below), so re-check this wiring then.

## JwtBearer claim mapping in the APIs (SEC-CHAT-001)

No service sets `MapInboundClaims`, and JwtBearer's default (still `true` in .NET 11) renames the
token's `sub` to `ClaimTypes.NameIdentifier`. Both providers put the user id in `sub`.

- `CurrentUserContextMiddleware` reads `NameIdentifier`, so the `UserId` of `ICurrentUserContext`
  is set.
- Code reading `HttpContext.User.FindFirst("sub")` directly gets null, silently. ChatAgent's rate
  limiter did, fell back to the client IP, and since every request comes through the gateway, all
  customers shared one bucket. It now reads `NameIdentifier`, then `sub`.
- Turning mapping off in one service would break its `ICurrentUserContext` instead; change both
  together or neither.
- To test claim shapes, build the principal with `new JwtBearerOptions().TokenHandlers` rather than
  a hand-made identity (`tests/Services/ChatAgent.App.Tests/Extensions/RateLimitingExtensionsTests.cs`).

## Frontends

Neither frontend needed a source change for the switch — both read the resolved endpoint from
configuration:

- `Mango.Web` receives `ServiceUrls__IdentityApp` and `OpenIdConnect__Authority`.
- `mango-ui` receives `VITE_IDENTITY_URL`.

The gateway (YARP) required no change: it proxies the business APIs, and both frontends reach the
identity provider directly.

## Package versions, licence and vendor advisories (SEC-DEPS-003)

- **Vendor advisories bypass NuGet audit.** Duende and OpenIddict publish GitHub *repository*
  advisories, often without a CVE, that never reach the global advisory database. In December 2026,
  `dotnet list package --vulnerable` reported the solution clean while 10 affected the installed
  versions (2 critical).
  Read `github.com/DuendeSoftware/products/security/advisories` and
  `github.com/openiddict/openiddict-core/security/advisories` when auditing these packages.
- **Duende 7.4.15.** Duende marks every superseded patch "CriticalBugs" on NuGet, so a
  `--deprecated` hit on `Duende.*` just means a newer patch exists; check its advisories.
- **Duende licence: none configured, deliberately** (OQ-2 in `specs/dependency-updates-2026-12/`).
  Keyless use is allowed for development, testing and personal projects; v7 logs trial-mode warnings
  and errors past 500 protocol requests but keeps serving. Production needs a key (Community Edition
  if eligible) or `IdentityType=OpenIddict`. IdentityServer 7 does not bind the key from
  `IConfiguration` itself (v8 does): set the LicenseKey option inside `AddIdentityServer` from a
  secret, or place an uncommitted `Duende_License.key` in the content root.
- **OpenIddict 7.6.0: accepted residual until SEC-DEPS-004.** Fixed only in 7.10.1, which needs
  EF Core 11 and Quartz 4 (`.agent/memory/stack.md`). Exposure as configured (Core + Server +
  Validation, no client stack):
  - GHSA-46m5-h4wg-43f6 and GHSA-7rcv-637m-gmc3 (medium, refresh-token and token-invalidation races)
    apply, but need a request timed against the legitimate client's own.
  - GHSA-9g9r-8cxh-q5wq (high, RCE in OpenIddict's client system-integration package) is in the
    package graph only; the client stack is never registered.
  - GHSA-cxgj-hwwh-855g (needs authorization-entry validation, which is off) and
    GHSA-925x-4h4v-2792 (client assertions across several servers) do not apply.
