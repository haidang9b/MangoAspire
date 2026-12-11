---
id: BUGHUNT-001
kind: security
status: awaiting_approval
priority: high
createdUtc: 2026-12-11T00:00:00Z
updatedUtc: 2026-12-11T23:00:00Z
completedUtc: null
tags: [security, review, identity, eventbus, chat-agent, spa, mango-web]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# BUGHUNT-001 — Fix the findings of the 2026-12-11 BugHunter review in one PR

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/bughunt-review-fixes/`. The findings, the acceptance criteria and the test plan live
there.

Requested by the repo owner on 2026-12-11: review the repository with the Claude-BugHunter skills,
fix everything in one PR without waiting for them, then review again after the fixes and repeat
until nothing is left.

### Threat / goal
Sixteen new findings (one High, four Medium, eleven Low) and twelve known backlog items that are
still present and small enough to fix here; the table is in the spec. The High one (C1) lets an
OpenIddict user who was removed from Admin keep Admin in every new access token.

### Scope
In: the findings and items in the spec's two tables. Out: the spec's Scope → Out list (B1 stock to
anonymous callers needs a product decision; client secrets need a rotation; larger backlog tickets).

### Steps
1. Review: five read-only reviewers, one per area, each applying the BugHunter checklists and the
   triage gate to `origin/master` at `276a1ea`.
2. Fix: one fix agent per area, each in its own worktree and branch from `276a1ea`, test first where
   a test project exists: identity (C1, C1b, C3, K1–K3), event bus (A1, A2), shared infrastructure
   and commerce (B2, H1–H3, C2, F6), chat agent (D1–D5), frontends (E1–E5, H5, H6, F10, F14).
3. Merge the area branches into `fix/BUGHUNT-001-review-fixes`; full build, tests, format and harness
   check.
4. Second review of the merged diff with the same checklists; fix what it finds; repeat until it
   finds nothing.
5. Docs, memory, ACs with evidence; push and open one PR.

### Verification
`dotnet build MangoAspire.sln` compared with the baseline build of `276a1ea` (0 errors); `dotnet test
MangoAspire.sln` (baseline 1091 passed across 10 projects); `dotnet format --verify-no-changes` on
changed files; `pnpm --dir src/UI/mango-ui lint` and `build`;
`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`;
the second BugHunter review reporting no open finding.

### Risks and open questions
- Login lockout lets anyone lock an account for 15 minutes by guessing; that is the trade-off
  SEC-CRED-001 chose. The rate limiter bounds it per IP.
- Retrying transient handler failures (A2) delays dead-lettering by up to the retry window; handlers
  are idempotent, so a retry cannot double-apply.
- No open question. B1 needs a product decision and is listed under Follow-ups.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope — five BugHunter reviewers on `276a1ea`
  - [x] Write `specs/bughunt-review-fixes/` (analyze-requirement)
  - [x] Write the plan above
  - [x] Plan approved by the user — delegated: the owner asked on 2026-12-11 for every finding to be
    fixed in one PR without waiting for them; they review it in the PR
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — five area fix agents, test first; then three more review
    rounds, each fixed: round 2 (15 follow-ups), round 3 (8), round 4 (1 Low, 1 nit); round 4 found
    no new issue in the round-3 changes
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — `dotnet test MangoAspire.sln`: 1,222 passed, 0 failed
    across 10 projects (baseline 1,091); `pnpm --dir src/UI/mango-ui lint` and `build` exit 0;
    `pnpm --dir tests/e2e typecheck` exit 0; `dotnet format --verify-no-changes` on every changed
    `.cs` file exit 0; `sync-agent-harness.ps1 -Check`: OK
  - [x] Security check clean (scan/audit shows no new findings) — the fourth BugHunter review of the
    round-3 changes reported no issue; its one Low note (R4-1) and nit (R4-2) are fixed in `33aa29a`.
    No package added, so no new dependency advisories
  - [x] Zero compiler warnings (fix-warnings), if code changed — no new ones: `dotnet build` 152
    warnings, 0 errors (baseline 154); the per-file counts differ only in Identity.API
    `AccountController.cs` CS8604, 18 -> 14
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — EVENT_BUS, CHECKOUT_SAGA, CDC, CHAT_AGENT_RAG, OBSERVABILITY,
    api/endpoints, ARCHITECTURE, architecture/overview, frontend docs, README (docker-compose
    issuer note), the audit backlog, `specs/config-validation-and-tokens` AC-7 (amended)
  - [x] Conventional commit created — one commit per fix, scoped by area
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious — identity,
    checkout-saga, cart-checkout, ui-web, frontend-spa, architecture
  - [ ] Manual checks (the unticked ACs: AC-5, AC-6, AC-7, AC-25 to AC-30, AC-32, AC-33, AC-38,
    AC-39, AC-41) and `pnpm --dir tests/e2e test` against a running AppHost
  - [ ] Merge; then spec `shipped`, ticket `completed`

## Links
- Branch: `fix/BUGHUNT-001-review-fixes` (from `origin/master` at `276a1ea`)
- Commits: `git log --oneline 276a1ea..fix/BUGHUNT-001-review-fixes` (one per fix, all tagged
  BUGHUNT-001)
- PRs:
- Files: `src/EventBus.RabbitMQ`, `src/Mango.AppHost`, `src/Services/ChatAgent.App`,
  `src/Services/Identity.API`, `src/Services/OpenIdentity.App`, `src/Services/ShoppingCart.API`,
  `src/Shared/Mango.Core`, `src/Shared/Mango.Infrastructure`, `src/UI/Mango.Web`, `src/UI/mango-ui`,
  their tests, `tests/e2e`, docs and memory
- Docs:
  - Spec: `specs/bughunt-review-fixes/`
  - Audit: `docs/audits/2026-12-05-security-tech-debt-backlog.md`
- Memory: `.agent/memory/domains/identity.md`, `checkout-saga.md`, `cart-checkout.md`,
  `ui-web.md`, `frontend-spa.md`

## Decisions
- D1: Grafana anonymous visitors are Viewers with `GF_USERS_VIEWERS_CAN_EDIT`, the login form and
  basic auth off. Editor was tried and reverted in round 2: an Editor can save over dashboards and
  add alert contact points that call any URL.
- D2: the seed password is optional in `SeedUsersOptions`; both seeders skip an account without one
  (warning), create it once it is set, and leave an account whose Id or user name belongs to another
  one alone (warning). `specs/config-validation-and-tokens` AC-7 is amended accordingly.
- D3: transient handler failures are retried in the bus (`HandlerRetryCount` 6,
  `HandlerRetryBudget` 2 min, no retry starts or waits past the budget); a broker-closed consumer
  channel is re-subscribed. The CDC consumers do not wait for the topology import; they retry a
  missing stream (a failing import must not stop the cart or the chat agent). The stream half is
  superseded: master removed the stream consumer and Debezium in REFACTOR-CDC-001 (#84), merged
  into this branch 2026-12-11; AC-10 and part of AC-35 are marked superseded.
- D4: `CheckoutAsync` is not a write tool (it places no order); `EnabledWriteTools` is null by default
  and `DefaultEnabledWriteTools` applies only when it is unset.
- D5: Mango.Web Logout validates its antiforgery token while signed in, and otherwise requires a
  same-origin request, so a lapsed session can end the IdP session but another site cannot force it.
- D6: England, Scotland and Wales flag emoji are rejected in chat (they are Tag-character
  sequences, the same encoding as hidden-text injection).

## Gotchas
- Semantic Kernel drops the `Async` suffix from a `[KernelFunction]` without an explicit name; every
  name-keyed rule silently stops matching.
- The .NET configuration binder appends configured array items to a non-empty default array.
- An antiforgery token is bound to the signed-in user, so a form rendered while signed in fails the
  check once the cookie lapses; a cross-site POST also arrives without the SameSite=Lax cookie.
- `string.Normalize(FormKC)` throws on U+FFFE and lone surrogates; strip before normalising.
- RabbitMQ.Client does not recover a channel the broker closed (e.g. `consumer_timeout`), and EF's
  own retries multiply with any retry wrapped around a handler.

## Open Questions
## Follow-ups
- **B1, exact stock to anonymous callers.** `GET /api/products` and `GET /api/products/{id}` are
  anonymous and return `Stock` and `Version`; the SPA shows shoppers "In stock: N". That contradicts
  `specs/token-audience/` OQ-3 ("shoppers never see stock levels"). Either return an in-stock flag to
  non-admins, or correct OQ-3's premise. Needs the product owner.
- Client secrets in git need a rotation by an operator (SEC-CRED-001 step 4).
- docker-compose: signed-in calls may fail issuer validation (Duende issues `iss` for the browser's
  host, the APIs read `identity.api` metadata). Pin the issuer.
- The token and authorize endpoints are not rate-limited.
- Accounts registered on Duende before this change keep their swapped stored name claims; they are
  no longer issued, but the rows remain. Stored OpenIddict `role` claims likewise remain unused.

## Blockers

## Session Log
### 2026-12-11
- Baseline at `276a1ea`: `dotnet build MangoAspire.sln` 0 errors, 154 warnings;
  `dotnet test MangoAspire.sln` 1091 passed, 0 failed across 10 projects.
- Review round 1: 16 new findings (C1 High; A1, A2, D1, E1 Medium; the rest Low) plus 12 known
  items in scope. Fixed by five area agents, each test first. Red lines recorded, e.g.
  `identity.FindAll(Claims.Role) should be empty but had` (C1), `Expected invocation on the mock
  should never have been performed, but was 1 times: api => api.AddToCartAsync(...)` (D1),
  `page should be empty but had 10 items` (B2), `The MetadataAddress or Authority must use HTTPS`
  (C2), health `Unhealthy` instead of `Healthy` (A1), handler ran once instead of twice (A2).
- Review round 2 (fixes re-reviewed per area): 15 follow-ups, among them Logout 400 after a lapsed
  session (Medium), chat checkout refused once authorization ran, a long DB outage able to stop a
  consumer for good (Medium), Grafana Editor, the Duende seeder's early return, soft hyphen and
  U+FFFE in chat input, times no longer grounded. All fixed with tests where a project exists.
- Review round 3: chat clean; identity/web: cross-site forced logout, Grafana `admin`/`admin` via the
  login form, a renamed seed account crash-looping start-up; event bus: budget docs, the CDC gate's
  blast radius, two weak tests; plus the pre-existing `EnabledWriteTools` binder bug. All fixed.
- Review round 4 (round-3 changes): no issue; one Low note and one nit, both fixed in `33aa29a`.
- Final: `dotnet test MangoAspire.sln` 1,222 passed, 0 failed; `dotnet build` 152 warnings, 0 errors;
  format, lint, SPA build, e2e typecheck and harness check clean. 29 of 43 ACs ticked with evidence;
  the other 14 need a running stack or a browser.
- 2026-12-11: merged master (`9d110fc` REFACTOR-CDC-001 #84, `caa5235` CHAT-SWITCH-001 #86). 13
  conflicts. Master removed the stream consumer, Debezium and `docs/CDC.md`, so our stream fixes
  (start-up retry, `rabbitmq-stream-consumer` check, `cdc-topology` notes, `EventBus:Stream` options)
  went with them; AC-10 and part of AC-35 are marked superseded. Kept: queue-consumer retry and
  re-subscribe, handler retry; the backfill concurrency check alongside master's chat-off pause; both
  sides' VectorIndexer and backfill tests in one class each. After the merge: `dotnet test` 1,268
  passed, 0 failed; `dotnet build` 0 errors, 152 warnings; format, lint, SPA build, e2e typecheck
  and harness check clean.
