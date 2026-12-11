# BugHunter review fixes (2026-12-11)

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-11

Approval: on 2026-12-11 the repo owner asked for a review of the whole repository with the
Claude-BugHunter skill pack, for every finding to be fixed in one PR without waiting for them, and
for the review to be repeated after the fixes until nothing is left. This spec records the findings
and the fixes made under that instruction. The owner reviews them in the PR.

## Problem
Security and bug ticket BUGHUNT-001. A white-box review of `origin/master` at `276a1ea` used the
source-review checklists of the BugHunter skills (`hunt-idor`, `hunt-auth-bypass`, `hunt-oauth`,
`hunt-ato`, `hunt-open-redirect`, `hunt-aspnet`, `hunt-csrf`, `hunt-cors`, `hunt-cicd`,
`hunt-business-logic`, `hunt-race-condition`, `hunt-exceptional-conditions`, `hunt-deserialization`,
`hunt-sqli`, `hunt-api-misconfig`, `hunt-llm-ai`, `hunt-rag-vector`, `hunt-ssrf`, `hunt-xss`,
`hunt-dom`, `hunt-spa-api`), and gated every candidate with `triage-validation`. Five reviewers
covered the saga and messaging, the commerce APIs, identity and the edge, the chat agent, and the
two frontends. Items already in `docs/audits/2026-12-05-security-tech-debt-backlog.md` were reported
separately as "known, still present".

New findings, most severe first:

| ID | Severity | Area | Finding |
|---|---|---|---|
| C1 | High | OpenIdentity.App | Removing a user's last role leaves the stored `role` claim (Admin for pre-#69 registrations) in their access tokens. `CreatePrincipalAsync` replaces role claims only when the user still has a role. |
| A1 | Medium | EventBus.RabbitMQ | If the broker is unreachable when a service starts, the consumer resolves `IConnection` outside its retry loop and gives up for good: sagas stop and the timeout sweeper stays paused. The CDC stream consumer fails silently on any transient setup error. |
| A2 | Medium | EventBus.RabbitMQ | A transient database failure in a handler dead-letters the event with no retry. The saga sweeper then cancels paid orders, or never sees the checkout. |
| D1 | Medium | ChatAgent.App | Semantic Kernel drops the `Async` suffix from function names, so `ToolCatalog.IsWrite` never matches: the tool authorizer (write budget, quantity cap, stock check, coupon pattern, kill switch) never runs. |
| E1 | Medium | mango-ui | The cart loads once per sign-in. The checkout page can show a stale total while the server charges the current cart, and after ordering the deleted cart stays on screen. |
| B2 | Low | Mango.Core | `Paginate` multiplies in `int`: `pageIndex=2147483647` wraps to a negative OFFSET and a 500 on an anonymous endpoint. |
| C2 | Low | Mango.Infrastructure | JwtBearer keeps `RequireHttpsMetadata = true`, so with the http identity URL docker-compose uses, every JWT-protected API returns 500, anonymous GETs included. |
| C3 | Low | Identity.API | Duende registration swaps given and family name, and throws (500, half-created account) when either is blank. `ProfileService` adds the name claims once per role. |
| D2 | Low | ChatAgent.App | The fact checker counts digits inside product GUIDs as grounding for prices and percentages. |
| D3 | Low | ChatAgent.App | A question the guards blocked is sent to the tool-enabled model as history on the next turn. |
| D4 | Low | ChatAgent.App | The embedding backfill can save a vector for old text and mark the row done. |
| D5 | Low | ChatAgent.App | Unicode Tag characters and variation selectors (astral code points) pass the prompt format check and the untrusted-text filter. |
| E2 | Low | mango-ui | The pickup time is pre-filled with UTC wall time but validated as local time, so shoppers east of UTC always fail validation. |
| E3 | Low | mango-ui | After sign-in, Back returns to `/callback`, which fails and pushes `/` again. |
| E4 | Low | Mango.Web | The cookie session outlives the forwarded access token, so API calls return 401 until the user signs in again. |
| E5 | Low | Mango.Web | A refused checkout shows "Nothing to checkout" and hides the service's reason. |

Known items the review found still present and small enough to fix here:

| ID | Source | Item |
|---|---|---|
| H1 | SEC-HARDEN-001 #1 | 500 responses return `exception.Message` in every environment. |
| H2 | SEC-HARDEN-001 #2 | No maximum page size. Fixed with B2. |
| H3 | SEC-HARDEN-001 #3 | Grafana gives anonymous visitors the Admin role. |
| H5 | SEC-HARDEN-001 #5 | Mango.Web has no antiforgery validation; Remove and Logout change state on GET. |
| H6 | SEC-HARDEN-001 #6 | Mango.Web calls `UseAuthorization()` twice. |
| K1 | SEC-CRED-001 step 2 | Login never locks an account (`lockoutOnFailure: false`). |
| K2 | SEC-CRED-001 step 3 | No rate limit on login or register. |
| K3 | SEC-CRED-001 step 1 | Seed passwords live in the base `appsettings.json`, so the seed runs in every environment. |
| F6 | Follow-up row 6 | The checkout validator accepts control characters; a NUL fails the Orders insert. |
| F10 | Follow-up row 10 | Mango.Web shows `&` as `&amp;` in descriptions. |
| F14 | Follow-up row 14 | Mango.Web's product edit form omits `Version`, so its edits are last-write-wins. |
| C1b | (with C1) | Duende clients keep `UpdateAccessTokenClaimsOnRefresh = false`, so a refresh token issued to an Admin keeps minting Admin access tokens after demotion. |

## User & outcome
- **Shoppers:** they are charged the total they were shown; the pickup time works in every time
  zone; Back after sign-in goes back; a dead broker or a database blip no longer cancels paid
  orders or loses carts.
- **Operators:** removing a role takes effect at the next token, accounts lock after repeated wrong
  passwords, 500s no longer show internals, and Grafana is read-only for anonymous visitors (Explore still works).
- **The chat agent's guard rails** (write budget, quantity cap, stock check, kill switch,
  fact checker, history filter) do what `docs/CHAT_AGENT_RAG.md` says they do.

## Scope
### In
Every finding and item in the two tables above. Each AC in `acceptance-criteria.md` names the
finding it covers.

### Out
- **B1, exact stock to anonymous callers.** `GET /api/products` returns `Stock` and `Version` to
  anyone, and the SPA shows shoppers "In stock: N". `specs/token-audience/` OQ-3 decided that stock
  levels are admin-only, but the shipped SPA shows them. Hiding them changes what shoppers see, so it
  needs the product owner's decision; it is recorded as a follow-up in the ticket.
- **Client secrets in git** (SEC-CRED-001 step 4): the values are public, so moving them is useful
  only together with a rotation by an operator.
- **SEC-HARDEN-001 #4** (local infrastructure credentials, per-service RabbitMQ users),
  **CI-SEC-001**, **CI-GATE-001**, **TEST-INT-001**, **REFACTOR-IDP-001**, **REFACTOR-WEB-001**:
  larger tickets or decisions.
- Follow-up rows 2, 4, 5, 13, 19, 20, 24, 25 (need Postgres-backed tests, a migration or the
  single-provider decision), 11 (CSP needs per-deployment URLs), 12 (refresh-token rotation, which
  breaks duplicated tabs that share one token), 21 and 22.
- **docker-compose issuer.** With C2 fixed, anonymous calls work in docker-compose, but Duende
  issues `iss` for the host the browser uses while the APIs read metadata from `identity.api`.
  Pinning the issuer is a deployment choice and is left as a follow-up.
- Rate limiting the token and authorize endpoints, a daily chat token quota (row 23).

## Constraints & assumptions
- Vertical Slice rules, `ResultModel<T>`, a validator per command, no new packages, no new nullable
  warnings (AGENTS.md).
- No EF migration. Stored `role` user claims on OpenIddict become harmless once tokens are built
  from role membership only; they are not deleted.
- The SPA has no test runner: its ACs are verified with lint, build and a manual check.
- Identity.API and Mango.Web have no test project (TEST-INT-001); their ACs are verified by build
  and a manual check.

## Open questions
None. B1 is out of scope above, with the decision it needs.

## Related
- Ticket: `.agent/tickets/BUGHUNT-001/ticket.md`
- Audit: [docs/audits/2026-12-05-security-tech-debt-backlog.md](../../docs/audits/2026-12-05-security-tech-debt-backlog.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
