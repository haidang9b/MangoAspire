---
id: SEC-AUTH-002
kind: security
status: awaiting_approval
priority: high
createdUtc: 2026-12-05T06:26:36Z
updatedUtc: 2026-12-05T09:10:00Z
completedUtc: null
tags: [auth, jwt, audience, orders-api, coupons-api, duende, openiddict, zero-trust]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-AUTH-002 — Validate token audience, scope Orders, give services their own identity

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/token-audience/`. The threat, the acceptance criteria and the test plan live there.
Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, item 9 (P1, Medium).

**Description (backlog).** *No audience check:* every API skips the audience check, so a token issued
for any one API, or for any client, is accepted by all of them. *Orders:* Orders accepts any
logged-in token without checking the `mango` scope. *Unfiled follow-ups* from SEC-AUTH-001's "out of
scope": audience validation, a service identity for service-to-service calls, the Orders policy.

**Evidence (backlog).**
- `ValidateAudience = false` in `Extensions/IServiceCollectionExtensions.cs` of ChatAgent.App,
  Mango.Orchestrators, Orders.API and ShoppingCart.API (since SEC-AUTH-001, in the shared
  `JwtAuthenticationExtensions` for all but Mango.Orchestrators).
- `Orders.API/Routes/OrderEndpoints.cs:32,49`: a bare `.RequireAuthorization()`.
- `OpenIdentity.App/appsettings.json:48`: a committed client-credentials secret with the `mango`
  scope. Its removal is in SEC-CRED-001.

**What we do (backlog).**
1. Define an API resource (audience) per service in the identity provider, and include `aud` in
   tokens. REFACTOR-IDP-001 is undecided, so **both** providers (Duende `Identity.API`, OpenIddict
   `OpenIdentity.App`).
2. In the shared JWT extension, set `ValidateAudience = true` with the service's own audience, and
   move all services onto it.
3. Put the `ApiScope` policy on the Orders routes.
4. Service-to-service calls (ShoppingCart → Coupons, ChatAgent → Products/Cart/Coupons): decide between
   keeping user-token forwarding and client credentials or token exchange with narrow scopes (OQ-2).
5. Tests: a token for another audience gets 401, and a token without the scope gets 403 on Orders.

**Done when (backlog).** Every API rejects tokens with the wrong audience. The tests pass.

**Dependency.** SEC-AUTH-002 needs SEC-AUTH-001's shared `AddMangoJwtAuthentication()`. That work is
on `origin/fix/SEC-AUTH-001-service-auth`, unmerged and 22 commits behind master. The lead decided to
stack: this branch starts from it and merges `origin/master` into it. **The PR to `master` therefore
carries SEC-AUTH-001's seven commits as well.** Nothing is pushed to `fix/SEC-AUTH-001-service-auth`.

**Parallel siblings (not this ticket's work).** SEC-CHAT-001 changes ChatAgent's rate-limiter
partition key and chat history, not its JWT setup. BUG-COUPON-001 adds coupon limits in Coupons.API.
Coupons edits here are auth wiring only.

**Hotspot files siblings also edit:** every service's `Extensions/IServiceCollectionExtensions.cs`,
`src/Mango.AppHost/AppHost.cs`, `src/Services/Coupons.API/Routes/*`, `Directory.Packages.props`. Keep
the edits there to a line or two.

### Threat / goal
Any token the active provider signs (for another client, another API, or a machine client) is
accepted by every Mango API. For example, OpenIddict's `mango-services` client-credentials token with
the `mango` scope passes every `ApiScope` check today. Orders does not even check the scope. Goal: each
API accepts only tokens that name it in `aud`, Orders requires the `mango` scope, and the SPA and
Mango.Web keep working under both providers.

### Scope
In and Out are in `specs/token-audience/spec.md` → Scope. In short:
- per-API audiences in both providers (Duende `ApiResource`s; OpenIddict resources plus a seeding
  update for the existing dev database);
- `ValidateAudience = true` in the shared extension, and every API on it, Mango.Orchestrators
  included;
- `ApiScope` on Orders;
- the coupon lookup requires the `mango` scope (OQ-1);
- forwarding of user tokens kept (OQ-2);
- unit tests, the e2e coupon spec and a token-audience e2e spec, docs and memory.

Out: SEC-CRED-001 secrets, REFACTOR-IDP-001, client credentials or token exchange, per-API scopes in
the clients, merging the two admin policies.

### Steps
0. **Setup (done before the spec):** branch from `origin/fix/SEC-AUTH-001-service-auth`, merge
   `origin/master`, resolve conflicts, build, test, commit the merge.
1. **Audiences** — `Mango.Core/Auth/ApiAudiences.cs` (six constants plus `All`).
2. **Shared validation** — `Mango.Infrastructure/Extensions/JwtAuthenticationExtensions.cs`:
   `AddMangoJwtAuthentication(configuration, audience)`, `ValidateAudience = true`.
3. **APIs** — pass the audience in Products, Coupons, ShoppingCart, Orders and ChatAgent
   (`Extensions/IServiceCollectionExtensions.cs`, one line each). Mango.Orchestrators drops its inline
   JwtBearer and policy block for the shared extension, and its direct JwtBearer package reference if
   it has one.
4. **Orders** — `Routes/OrderEndpoints.cs`: `ApiScope` on the group.
5. **Duende** — `Identity.API/Extensions/IdentityServerExtensions.cs`: `AddInMemoryApiResources`, one
   resource per audience holding the `mango` scope.
6. **OpenIddict** — `Controllers/AuthorizationController.cs`: user tokens get the six audiences.
   `Data/DbInitializer.cs`: the `mango` scope is created with, or updated to, the six resources.
7. **Tests** — shared-extension pipeline tests, Orders route and pipeline tests, a per-API audience
   wiring test, and the Coupons lookup test from the merge. In e2e, update `coupons.spec.ts` and add
   `token-audience.spec.ts` (typecheck only).
8. **Docs and memory** — `docs/api/endpoints.md`, `docs/architecture/overview.md` if it describes
   token validation, `.agent/memory/domains/identity.md`. Amend COUPON-ADMIN-001's AC-7 evidence:
   its anonymous-lookup test was removed by OQ-1.

### Verification
- `dotnet build MangoAspire.sln --no-incremental`: 0 errors, unique warnings no more than the
  post-merge baseline (106).
- `dotnet test` for the affected projects, then `dotnet test MangoAspire.sln` once.
- `dotnet format --verify-no-changes MangoAspire.sln`: no finding in a changed file. The 20
  pre-existing CHARSET/FINALNEWLINE findings are in untouched files.
- `pnpm install --dir tests/e2e` and `pnpm --dir tests/e2e typecheck`.
- `scripts/sync-agent-harness.ps1 -Check -Category SpecFirst,Specs`: nothing reported.
- The lead runs e2e and the manual checks in `specs/token-audience/test-plan.md` per provider.

### Risks and open questions
- Tokens issued before the upgrade name no API audience, so they get 401 until the client signs in
  again or refreshes.
- Neither provider has automated tests. A wrong resource definition shows up only as 401s on the
  running stack, so the lead's e2e run under both providers is the real proof.
- OQ-1 (coupon lookup) and OQ-2 (service-to-service identity): decided, see
  `specs/token-audience/open-questions.md`. OQ-3 (stock levels) was added during implementation.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write `specs/token-audience/` (analyze-requirement)
  - [x] Write the plan above
  - [x] Plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
  - [x] ~~Set `activeTicketId` in `.agent/state/current.json`~~ — skipped: parallel run (six agents)
- [x] **Step 2 — Execute**
  - [x] Merge `origin/master` into the SEC-AUTH-001 base (setup, before the spec) — `fdaaa04`
  - [x] Audience constants and shared validation — `173ecd7` (constants), `8d6b0e9`
  - [x] Every API on the shared extension with its audience; Orders `ApiScope` — `8d6b0e9`, `94338f7`
  - [x] Duende API resources — `173ecd7`
  - [x] OpenIddict audiences and seeding update — `173ecd7`
  - [x] Unit tests and e2e specs — `8d6b0e9`, `94338f7`, `f4b97f3`
  - [x] Stock levels admin-only, a second merge clash found during implementation (OQ-3) — `a41bad7`
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — `dotnet test MangoAspire.sln`: 634 passed, 0 failed
        (Payments 21, ShoppingCart 39, Mango.Infrastructure 71, Orchestrators 96, EventBus.RabbitMQ 11,
        Coupons 44, Products 101, Orders 33, ChatAgent 218; 581 after the merge, +53 new).
        `pnpm --dir tests/e2e typecheck`: exit 0. `sync-agent-harness.ps1 -Check`: "harness check: OK".
        e2e not run here (lead runs it per provider)
  - [x] Security check clean (scan/audit shows no new findings) — red checks: with
        `ValidateAudience = false`, 19 of the 36 audience tests fail; with Orders' old default policy,
        4 of the 10 Orders route tests fail. `MapProductsApi_When_AnyRouteIsAnonymous_Then_ItIsAKnownCatalogRead`
        passes (no new anonymous route). No secret, key or token committed
  - [x] Zero compiler warnings (fix-warnings), if code changed — `dotnet build MangoAspire.sln
        --no-incremental`: "106 Warning(s)", "0 Error(s)"; the 106 unique warning lines are identical to
        the post-merge baseline, none in a changed file. `dotnet format --verify-no-changes --include
        <36 .cs files changed against origin/master>`: exit 0 (the full-solution run reports the same 20
        pre-existing CHARSET/FINALNEWLINE findings as before, all in untouched files)
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — `docs/api/endpoints.md`, `docs/architecture/overview.md`,
        `docs/ARCHITECTURE.md` (`852daed`)
  - [x] Conventional commit created — see `## Links` → Commits
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious —
        `identity.md` "Token audience" (`852daed`)
  - [x] Push `fix/SEC-AUTH-002-token-audience` (no PR; the lead reviews and runs e2e)
  - [x] Review fixes from the lead's triage (2026-12-05) — see Session Log
  - [x] Lead review: 2026-12-05 triage, no runtime bug; fixes `293f3b9`, `d7fac73`, `e48b2ae`
  - [x] Lead e2e under Duende and OpenIddict, at `e48b2ae`: `pnpm --dir tests/e2e test` gave "50 passed
        (1.2m)" under Duende and "50 passed (46.9s)" under OpenIddict. Manual checks: AC-7 (seeded scope
        updated) and AC-10 (client-credentials tokens get 401). AC-5, AC-7, AC-10 and AC-12 are ticked
  - [ ] Remaining manual checks:
    - [x] AC-6: a Mango.Web browse covering cart, apply coupon, checkout and orders — lead 2026-12-05,
          scripted browse on Duende: 1 passed, no 4xx/5xx (OpenIddict: `mango` scope requested; home page e2e)
    - [ ] AC-11: the ChatAgent → ShoppingCart/Coupons path. The model endpoint was unreachable from the
          lead's machine; ShoppingCart → Coupons passed
  - [ ] The user confirms OQ-1 and OQ-3 (both reverse shipped specs) and the PR is merged; then spec
        `shipped`, ticket `completed`
  - [ ] After merge (backlog item 0, steps 6 and 7; operator steps, not code):
    - [ ] Restart both identity providers so Duende generates a fresh signing key (the rotation
          SEC-AUTH-001 relies on: the old key leaves the JWKS)
    - [ ] Audit Admin accounts in both identity databases (`identitydb` and `openidentitydb`): list
          every user in the `Admin` role and remove any not from `SeedUsers`. Self-registration granted
          Admin before SEC-AUTH-001

## Links
- Branch: `fix/SEC-AUTH-002-token-audience`, from `origin/fix/SEC-AUTH-001-service-auth` (`15a58e9`)
  with `origin/master` (`2237ea0`) merged in. The PR targets `master` and carries SEC-AUTH-001.
- Commits: `fdaaa04` (merge), `580da2f` (spec, ticket), `173ecd7` (identity providers), `8d6b0e9`
  (shared audience validation), `94338f7` (Orders scope), `f4b97f3` (e2e), `a41bad7` (stock levels,
  OQ-3), `852daed` (docs, memory), plus the ticket/AC-evidence commit
- PRs: none (the lead opens it; it targets `master` and carries SEC-AUTH-001's seven commits)
- Files: `src/Shared/Mango.Core/Auth/ApiAudiences.cs`,
  `src/Shared/Mango.Infrastructure/Extensions/JwtAuthenticationExtensions.cs`,
  `src/Services/{Products.API,Coupons.API,ShoppingCart.API,Orders.API,ChatAgent.App,Mango.Orchestrators}/Extensions/IServiceCollectionExtensions.cs`,
  `src/Services/Mango.Orchestrators/Mango.Orchestrators.csproj`, `src/Services/Orders.API/Routes/OrderEndpoints.cs`,
  `src/Services/Identity.API/Extensions/IdentityServerExtensions.cs`,
  `src/Services/OpenIdentity.App/Controllers/AuthorizationController.cs`,
  `src/Services/OpenIdentity.App/Data/DbInitializer.cs`; tests under
  `tests/Mango.Infrastructure.Tests/Auth/`, `tests/Services/*/Extensions/JwtAudienceRegistrationTests.cs`,
  `tests/Services/Orders.API.Tests/Routes/OrderEndpointsTests.cs`,
  `tests/Services/Products.API.Tests/Routes/RouteAuthorizationTests.cs`; `tests/e2e/tests/coupons.spec.ts`,
  `low-stock.spec.ts`, `token-audience.spec.ts`
- Docs: `specs/token-audience/` (spec, acceptance criteria, test plan, open questions);
  `docs/api/endpoints.md`, `docs/architecture/overview.md`, `docs/ARCHITECTURE.md`,
  `docs/infrastructure/database-schema.md`, `docs/CDC.md`, `docs/CHAT_AGENT_RAG.md`, `tests/e2e/README.md`;
  supersession notes in `specs/coupon-admin/` (AC-7, spec, test-plan) and `specs/low-stock-view/`
  (spec, AC-15)
- Memory: `.agent/memory/domains/identity.md` ("Token audience"), `.agent/memory/domains/ui-web.md`,
  `.agent/memory/index.md`
- Related: `.agent/tickets/SEC-REGISTER-001/ticket.md`, the self-registration Admin hole. SEC-AUTH-001's
  `80b1cfb` fixes it and lands with this PR, so it is set to `abandoned` (superseded), with what remains
  listed there

## Decisions
- Spec-first waiver (lead, 2026-12-05 review triage): the master merge preceded the spec per the
  lead's brief. Its behaviour-changing resolutions (coupon lookup scope, `AddAdminPolicy` in the shared
  extension, the removed anonymous-lookup test) were analysed after the merge as OQ-1/OQ-3 in
  `specs/token-audience/`.
- OQ-1 and OQ-3 reverse shipped spec decisions (COUPON-ADMIN-001 AC-7; LOW-STOCK-001 "stays public").
  The adopted options stay. The lead puts both to the user as explicit yes/no questions before merge.

### Merge with master (setup)
- `.agent/state/current.json`: master's. `.gitignore`: union of SEC-AUTH-001's signing-key ignores
  and master's skill-eval results.
- `AppHost.cs`: master's wiring (orchestrators get the identity reference; the gateway references the
  orchestrators). One comment now explains both identity references for Products and Coupons.
- Coupons.API: `AddMangoJwtAuthentication()` replaces master's inline JwtBearer. The group keeps
  master's `WithTags("Coupons")`, takes SEC-AUTH-001's `ApiScope` (OQ-1), and the admin subgroup keeps
  the `Admin` policy. Master's `MapCouponEndpoints_When_LookupByCode_Then_StaysAnonymous` was removed;
  SEC-AUTH-001's `MapCouponEndpoints_When_GettingCouponByCode_Then_RequiresApiScope` covers the lookup.
- ShoppingCart.API: shared extension, and master's Refit comment. `Mango.Web/Program.cs`: master's,
  the same generated-Refit fix as SEC-AUTH-001's last commit.
- Not a textual conflict: Products.API registered JwtBearer twice (master's inline block plus
  `AddMangoJwtAuthentication()`). That throws "Scheme already exists: Bearer" at startup, so the
  inline block was removed.
- `AddMangoJwtAuthentication()` also registers master's `Admin` policy (`AddAdminPolicy()`), which
  Products' settings, Coupons' admin and the checkout-health endpoints require. The two admin policies
  (`AuthPolicies.AdminOnly`: ordinal role match; `Admin`: case-insensitive, either claim type) both
  stay. Merging them is out of scope.
- SEC-AUTH-001's isolated `ShoppingCart.API.Tests/Services/RefitClientRegistrationTests` was dropped.
  Master's `Extensions/RefitClientRegistrationTests` covers the same failure through the real
  `AddServices()`.
- SEC-AUTH-001's ticket predates the spec-first rule and is on the closed legacy list
  (`scripts/harness/spec-first-legacy.txt`), so the SpecFirst lint skips it. No change needed.
- COUPON-ADMIN-001's AC-7 cited the removed `StaysAnonymous` test, which the Specs lint reported. Its
  evidence now drops that name and carries a "superseded in part" note pointing at OQ-1. The AC stays
  ticked: its admin part still holds.

### Implementation (my calls, per the "pick the best one yourself" instruction)
- **Audience names:** `products-api`, `coupons-api`, `shoppingcart-api`, `orders-api`, `chatagent-api`,
  `orchestrators-api`, constants in `Mango.Core.Auth.ApiAudiences`. Mango.Core is referenced by both
  providers and every API, so one list serves all three sides. Names follow the Aspire resource names.
- **One `mango` scope maps to all six audiences.** The SPA and Mango.Web call every API, and services
  forward the user's token (OQ-2), so a user token must name them all. Per-API scopes would narrow
  nothing for these clients; they come with service identities (OQ-2 follow-up).
- **The audience is a parameter** of `AddMangoJwtAuthentication(configuration, audience)`, a
  compile-time constant per service, not configuration. A typo cannot ship silently, and a test pins
  each service's wiring.
- **Duende resources are built in code** from `ApiAudiences` (`AddInMemoryApiResources`), not added to
  `sd.json`, so they cannot drift from the APIs. `EmitStaticAudienceClaim` stays on (minimal change);
  no API accepts `{issuer}/resources`.
- **OpenIddict sets the resources when the token has the `mango` scope** (`ApiAudiences.All`), on
  authorize and on every code/refresh exchange, matching Duende. *(Changed in review: first written
  unconditionally, like the old `SetResources("mango")`.)* The exchange cannot use
  `request.GetScopes()` alone: a code exchange has no `scope` parameter, and OpenIddict restores the
  granted scopes only after the action returns. So it uses the requested scopes when the request names
  any (a narrowed refresh), and otherwise the scopes granted in the code or refresh token
  (`authenticateResult.Principal`). A refresh of a pre-change token also gains the audiences. The seeded
  `mango` scope's `Resources` are kept equal to the same list (exact set, so the legacy `mango`
  resource is dropped), and an existing row is updated, written only when it differs. Tokens do not
  depend on that row, so a seeding failure cannot strip `aud`.
- **Client credentials get no resources.** No API accepts a machine token until services get their
  own identity (OQ-2).
- **Mango.Orchestrators** moved onto the shared extension. Its inline JwtBearer, `ApiScope` and
  `Admin` registrations, and its direct JwtBearer package reference, are gone. The shared extension
  registers the same policies.
- **Orders:** `ApiScope` on the group; the per-route bare `RequireAuthorization()` calls are removed.
- **Tests without a new package:** no `Microsoft.AspNetCore.TestHost` in `Directory.Packages.props`
  (a hotspot), so `JwtTestPipeline` drives the real authentication and authorization middleware
  through an `ApplicationBuilder`, with a static RSA key and `OpenIdConnectConfiguration` in place of
  discovery. Orders.API.Tests compiles it as a linked file rather than a copy.
- **No OpenIdentity.App test project** for the seeding update. Precedent: SEC-SPA-001 deferred
  provider-manager tests to TEST-INT-001, and the token path no longer depends on that row. AC-7
  stays a manual check.

### Follow-ups (not this ticket)
- Merge the two admin policies: `AuthPolicies.AdminOnly` (`RequireRole`, ordinal match on
  `ClaimTypes.Role`) and `AuthorizationOptionsExtensions.AdminPolicy` (`"Admin"`: case-insensitive,
  either `role` or `ClaimTypes.Role`). Both require the `mango` scope, and both are registered by
  `AddMangoJwtAuthentication()`.
- Token exchange for service-to-service calls once REFACTOR-IDP-001 leaves one provider (OQ-2).
- Provider-level tests (OpenIddict resources per scope, seeding update, Admin-free registration):
  TEST-INT-001; neither provider has a test project.
- **`scripts/run-app.ps1 -IdentityType OpenIddict` silently runs Duende** (found during the lead's e2e,
  2026-12-05; already on master, not fixed here). The script sets `$env:IdentityType`, but
  `src/Mango.AppHost/Properties/launchSettings.json` sets `IdentityType=Duende` in the launch profile,
  and `dotnet run` lets the profile override the inherited variable. A workaround that works: `dotnet
  run --project src/Mango.AppHost/Mango.AppHost.csproj -- --IdentityType OpenIddict`. Fix: drop the
  profile value or pass the switch as a command-line argument from the script. Needs its own bug
  ticket.

## Gotchas
- **A second merge clash with no textual conflict:** LOW-STOCK-001's `GET /api/products/stock-levels`
  landed inside SEC-AUTH-001's `AdminOnly` `/api/products` group, so it silently became admin-only
  while its e2e test still expected anonymous access. The lead's brief named only the coupons clash.
  Analysed and decided as OQ-3. Lesson: after merging a protected-by-default route group, diff the
  routes the other side added to that group.
- **Products registered JwtBearer twice after the merge** (master's inline block plus the shared
  extension). It compiled, and only startup would have thrown "Scheme already exists: Bearer".
- **`AuthorizationPolicyCache` needs `EndpointDataSource`:** a hand-built auth pipeline in a test needs
  `services.AddRouting()`.
- **Git Bash `sed -i` rewrites CRLF files as LF.** It is harmless here (`* text=auto` normalises
  on commit), but check before relying on it.
- **New `.cs` files need a UTF-8 BOM** (`charset = utf-8-bom`), or `dotnet format` reports CHARSET.
- **Check which provider actually started** before trusting an OpenIddict e2e run:
  `run-app.ps1 -IdentityType OpenIddict` starts Duende (see Follow-ups).

## Open Questions
All decided; analysis in `specs/token-audience/open-questions.md`.
- OQ-1: the coupon lookup requires the `mango` scope (option B).
- OQ-2: services keep forwarding the user's token, now audience-checked (option A).
- OQ-3: stock levels are admin-only (option A). This clash was found during implementation.

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Branched from `origin/fix/SEC-AUTH-001-service-auth` and merged `origin/master`: 7 conflicts, plus a
  duplicate JwtBearer registration in Products the textual merge missed. Build 0 errors, 581/581 tests,
  merge committed as `fdaaa04`. Warning baseline after the merge: 106 unique warnings.
- Spec `specs/token-audience/` written with OQ-1 and OQ-2. Both decided and the plan approved under the
  user's blanket instruction in the lead session ("auto approved, auto choice").
- Implemented in five commits: identity providers, shared validation, Orders, e2e, and stock levels.
  OQ-3 (stock levels) came up mid-implementation and was decided under the same instruction. Build
  106 warnings (= baseline), 634/634 tests, format clean on changed files, harness check OK.
  ACs 1–4, 8, 9 and 13 plus both non-functional items are ticked with evidence. AC-5, 6, 7, 10, 11 and
  12 need the running stack.
- Status `awaiting_approval`: implementation done; waiting on lead review + e2e.
- Lead review triage (no runtime bug found), fixes applied:
  - OpenIddict now names the six audiences only when the token has the `mango` scope, like Duende. In
    the exchange it uses the requested scopes when the request names any, else the scopes granted in
    the code or refresh token. No OpenIdentity.App test project exists, so the lead's OpenIddict e2e
    run (AC-5) covers it.
  - Spec-first waiver and the shipped-spec reversals recorded (Decisions; OQ-1 and OQ-3 blocks).
  - Stale "public" statements fixed in `docs/infrastructure/database-schema.md` and
    `tests/e2e/README.md`. Dated supersession notes added in `specs/low-stock-view/`
    (acceptance-criteria AC-15, spec) and `specs/coupon-admin/` (spec, test-plan).
  - The CDC snapshot examples in `docs/CDC.md` and `docs/CHAT_AGENT_RAG.md` now send an admin token.
  - `ProductEndpoints.cs` comments that stock levels are admin-only through the group default.
  - SEC-REGISTER-001 abandoned as superseded and linked both ways. Neither provider has a test project,
    so its registration tests go to TEST-INT-001.
  - Follow-ups and the post-merge operator steps added.
- Lead e2e at `e48b2ae` passed under both providers:
  - `pnpm --dir tests/e2e test` gave 50 passed under Duende and 50 passed under OpenIddict, each with
    the provider process confirmed.
  - AC-7 confirmed on the shared dev volume: the `mango` scope went from `["mango"]` to the six
    audiences.
  - AC-10 confirmed with real client-credentials tokens: 401 everywhere under both providers.
  - AC-6 and AC-11 are partly verified: Mango.Web's home page only, and no ChatAgent path because the
    model endpoint was unreachable.
  - Found while testing: `run-app.ps1 -IdentityType` is ignored (follow-up).
  - Status stays `awaiting_approval`: waiting on the user's OQ-1/OQ-3 confirmations and the PR merge.

Lead Mango.Web browse (`3061cb0`, Duende): sign-in, add to cart, apply `10OFF`, checkout to
Confirmation and the orders page with no 4xx/5xx response (`1 passed`). AC-6 ticked. AC-11 stays partly
verified (ChatAgent path needs a reachable model endpoint).
