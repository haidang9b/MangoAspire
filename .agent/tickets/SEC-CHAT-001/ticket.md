---
id: SEC-CHAT-001
kind: security
status: awaiting_approval
priority: normal
createdUtc: 2026-12-05T06:23:17Z
updatedUtc: 2026-12-05T07:27:14Z
completedUtc: null
tags: [chat-agent, rate-limiting, cost, guards, jwt]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-CHAT-001 — Chat rate limiting, cost limits and guard fail-open

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/chat-limits/` — the threat, the acceptance criteria and the test plan live there.

### Threat / goal
Backlog `docs/audits/2026-12-05-security-tech-debt-backlog.md`, section "13. SEC-CHAT-001" (P2,
severity Medium, effort M).

**Description (backlog)**
1. **Rate limiter (suspected).** The chat rate limiter partitions on the `sub` claim. JwtBearer
   renames `sub` to `ClaimTypes.NameIdentifier` by default, and nothing in the repo turns that
   mapping off, so the lookup misses and falls back to the user name or the client IP. Behind the
   gateway every user can share one IP, so one user could block chat for everyone.
2. **Unbounded history and cost.** Chat history is kept in a process-wide dictionary that is never
   evicted, and the whole history goes to the model every turn. Memory and token cost grow without
   limit.
3. **Guard fail-open.** When the relevance guard returns an unknown category, the message is
   **allowed** while `FailOpen` is true, which is the default.

**Evidence (backlog, re-confirmed on `2237ea0`)**
- `ChatAgent.App/Extensions/RateLimitingExtensions.cs:116-120`:
  `User.FindFirst("sub") ?? Identity.Name ?? RemoteIpAddress`. No `MapInboundClaims` anywhere in
  `src/`. **Confirmed by test** (see Session Log): the principal JwtBearer builds carries the
  subject as `ClaimTypes.NameIdentifier` and no `sub`, and two users behind one gateway IP share
  both the window and the concurrency bucket.
- **New finding while confirming:** `ChatRoute.cs:45-46` calls `RequireRateLimiting` twice, but the
  rate limiter middleware reads a single `EnableRateLimitingAttribute` (the last one), so only the
  concurrency policy applies and the per-minute window is never enforced on `POST /api/chat`.
  Confirmed by test against the real route metadata (`[200, 200, 200]` with `PermitLimit = 2`).
- `ChatAgent.App/Services/AgentService.cs:141,206` appends turns, and `:159` sends a full copy each
  turn.
- `ChatAgent.App/Services/ChatHistoryMemoryStorage.cs:14`: a
  `ConcurrentDictionary<string, ChatHistory>` with no eviction.
- `ChatAgent.App/Guards/RelevanceGuard.cs:316-319`: an unrecognised label gives
  `GuardVerdict.Allow(...)` when fail-open.
- `ChatAgent.App/Configurations/GuardOptions.cs:26`: `FailOpen = true`.
- `ChatAgent.App/Guards/ResponseGuard.cs:183-190` (found while analysing): the response reviewer's
  unusable verdict also approves the draft under fail-open (OQ-8).

**What we do (backlog)**
1. Partition the limiter on `ClaimTypes.NameIdentifier`, matching `CurrentUserContextMiddleware`.
   Add a unit test with a real `ClaimsPrincipal`.
2. Send only the last N turns, or a token budget, and set a maximum output-token count in the
   execution settings.
3. Replace the dictionary with `IMemoryCache`/`HybridCache` using sliding expiration and a size
   limit.
4. Decide whether an unknown guard category should **block** regardless of `FailOpen`. We recommend
   yes: keep `FailOpen` for "model unavailable" only.
5. Optional: a daily token quota per user.

**Done when (backlog)**
- Two different users don't share a rate-limit bucket (tested).
- History is bounded in memory and in prompt size.

**Parallel-run notes (lead brief)**
- Sibling SEC-AUTH-002 changes ChatAgent's JWT/audience setup in
  `src/Services/ChatAgent.App/Extensions/IServiceCollectionExtensions.cs`. Do not change the JWT
  bearer setup (no `MapInboundClaims` change); fix the limiter's claim lookup instead.
- Hotspots shared with siblings: `IServiceCollectionExtensions.cs` (keep any edit tiny) and
  `Directory.Packages.props` (only for a new package). This ticket needs neither.

### Scope
In:
- The limiter's partition key (`ClaimTypes.NameIdentifier`, then `sub`, then the client IP) and
  making both limits actually apply to `POST /api/chat` (OQ-6, OQ-7).
- A bounded prompt window (last N turns within a character budget) and a max output-token cap on
  the agent's draft call (OQ-3, OQ-4).
- A bounded, sliding-expiry in-memory history cache, trimmed per conversation (OQ-5).
- Relevance and response guards: `FailOpen` covers only "no reply from the model"; an unusable
  reply blocks (OQ-1, OQ-8).
- Unit tests, `/docs/CHAT_AGENT_RAG.md`, and a memory note on JwtBearer claim mapping.

Out:
- The JWT bearer setup itself (SEC-AUTH-002).
- A daily per-user token quota: deferred to a follow-up ticket (OQ-2).
- Execution settings on the guard calls (`GuardChatClient` deliberately sends none).
- Forwarded-headers handling in ChatAgent (only reachable by subject-less tokens, OQ-6).

### Steps
1. `Extensions/RateLimitingExtensions.cs`: partition on `NameIdentifier` → `sub` → IP, with
   `user:` / `ip:` prefixes; the window stays the `chat` endpoint policy and the concurrency bound
   moves to the global limiter, scoped to endpoints carrying the `chat` policy.
   `Routes/ChatRoute.cs`: one `RequireRateLimiting`.
2. `Configurations/ChatHistoryOptions.cs` (`AIAgent:History`) and `AIAgent:MaxOutputTokens`;
   defaults in the classes and `appsettings.json`.
3. `Services/ChatHistoryWindow.cs`: prompt window and per-conversation trim.
   `Services/AgentService.cs`: use both; `AzureOpenAIPromptExecutionSettings` with `MaxTokens` sent
   as `max_completion_tokens`.
4. `Services/ChatHistoryMemoryStorage.cs`: a dedicated `MemoryCache` with `SizeLimit` and sliding
   expiration; cold load of the window size.
5. `Guards/RelevanceGuard.cs`, `Guards/ResponseGuard.cs`, `Configurations/GuardOptions.cs`: the
   fail-open split.
6. Tests in `tests/Services/ChatAgent.App.Tests/` mirroring the source folders.

### Verification
- `dotnet build MangoAspire.sln` (no new warnings against the 107-warning baseline).
- `dotnet test tests/Services/ChatAgent.App.Tests/ChatAgent.App.Tests.csproj`, then
  `dotnet test MangoAspire.sln`.
- `dotnet format --verify-no-changes MangoAspire.sln`.
- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check -Category SpecFirst,Specs`.
- Runtime checks on the running stack are for the lead (e2e/manual), listed in the spec.

### Risks and open questions
- `max_completion_tokens` must be accepted by the configured deployment; on a reasoning model the
  cap includes reasoning tokens, hence the generous default (OQ-4). Manual check on the stack.
- Blocking unusable guard replies can refuse more customers if a guard model is non-conformant;
  the warning logs make that measurable (OQ-1, OQ-8, OQ-9).
- OQ-1..OQ-9 analysed in `specs/chat-limits/open-questions.md`; all decided under the user's blanket
  approval (OQ-9 added in review round 1).

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write `specs/<slug>/` (analyze-requirement) — `specs/chat-limits/`
  - [x] Write the plan above
  - [x] Plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — limiter partition key and window enforcement (`f3f89a3`),
        prompt window, output cap and bounded history cache (`7392d04`), guard fail-open limited to
        a missing reply (`7579a51`), decided defaults pinned (`76417d4`). No edit to
        `IServiceCollectionExtensions.cs` or `Directory.Packages.props`.
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing —
        `dotnet test tests/Services/ChatAgent.App.Tests/ChatAgent.App.Tests.csproj`:
        `Passed!  - Failed: 0, Passed: 256, Skipped: 0, Total: 256` (224 before this ticket);
        `dotnet test MangoAspire.sln`: 9 projects, 604 passed, 0 failed;
        `dotnet format --verify-no-changes MangoAspire.sln --include <the 17 changed .cs files>`:
        exit 0. The whole-solution verify exits 2 on 25 pre-existing findings, none in a file this
        branch changes (see Gotchas). `sync-agent-harness.ps1 -Check`: `harness check: OK`.
  - [x] Security check clean (scan/audit shows no new findings) — no new package, no new endpoint;
        `ChatRoute_When_Mapped_Then_RequiresTheApiScopePolicyAndOneRateLimitPolicy` pins `ApiScope`
        and a single rate-limit policy on `POST /api/chat`. Red-then-green: the limiter tests
        failed 3 of 4 on master (Session Log), and the 8 new guard cases failed 8 of 8 against
        master's guards, passing after the change.
  - [x] Zero compiler warnings (fix-warnings), if code changed — `dotnet build MangoAspire.sln`:
        `107 Warning(s)`, `0 Error(s)`, the same as the baseline; the normalised warning list is
        identical and has no ChatAgent entry
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — `docs/CHAT_AGENT_RAG.md`: rate limiting (one policy plus the
        global in-flight bound, partition key order), new "Cost and memory bounds" section,
        failure behaviour (FailOpen = no reply only), configuration table, testing. The skill's
        preview step was covered by the user's blanket approval.
  - [x] Conventional commit created — see Links → Commits
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious —
        `identity.md` (JwtBearer `sub` → `NameIdentifier` in the APIs) and its index line;
        `ops/commands.md` (whole-solution format verify fails on master; new files need a BOM)
  - [x] ~~set activeTicketId~~ — skipped: parallel run (six agents; `.agent/state/current.json` untouched)
  - [x] Code-review fixes (lead review round 1, 2026-12-05; all 13 findings applied) — empty guard
        reply is unusable, new OQ-9 (`7904a42`); capped or empty draft falls back, per-conversation
        lock on the cached history, cache holds the stored text, cold load trimmed (`4a7ff83`);
        in-flight limiter scope and release tests, test app disposed (`140054c`); docs
        (`041638e`); OQ authority lines, Status on the Owner line, OQ-4 recommendation without the
        implementation note, AC-17..AC-22, AC-10 backed by a wire test. Re-verified:
        `dotnet test tests/Services/ChatAgent.App.Tests` →
        `Passed!  - Failed: 0, Passed: 274, Skipped: 0, Total: 274`; `dotnet build MangoAspire.sln`
        → `107 Warning(s)`, `0 Error(s)`, the same normalised list as before, and a
        `--no-incremental` ChatAgent rebuild → `0 Warning(s)`; `dotnet format --verify-no-changes
        --include <the 14 changed .cs files>` → exit 0; `sync-agent-harness.ps1 -Check` → OK
  - [x] Lead code review — approved; round 1 findings applied (task above)
  - [x] Lead e2e (AC-15, AC-16) — `pnpm --dir tests/e2e test` → `47 passed (1.2m)`, exit 0;
        AC-15 ticked (concurrency case live through the gateway, window case by unit test);
        AC-16 not verifiable on the lead's machine, see blk-1
  - [ ] Ship: spec `shipped`, ticket `completed` — waits on AC-16 against a reachable Azure OpenAI
        deployment (blk-1) and the lead's PR

## Links
- Branch: `fix/SEC-CHAT-001-chat-limits` (from `origin/master` at `2237ea0`)
- Commits: `cfac3ba` docs(specs): add chat-limits spec for SEC-CHAT-001,
  `f3f89a3` fix(chat-agent): rate-limit chat per customer and enforce the window,
  `7392d04` fix(chat-agent): bound chat history in memory and in the prompt,
  `7579a51` fix(chat-agent): limit guard fail-open to a missing model reply,
  `76417d4` test(chat-agent): pin the decided chat history and output limits,
  `f6deb5c` docs(chat-agent): document chat limits and guard fail-open,
  `d2bb7f1` chore(harness): record SEC-CHAT-001 evidence, ticket and memory;
  review round 1: `7904a42` fix(chat-agent): treat an empty guard reply as an unusable verdict,
  `4a7ff83` fix(chat-agent): fall back on a capped draft and guard the cached history,
  `140054c` test(chat-agent): pin the in-flight limiter's scope and release,
  `041638e` docs(chat-agent): document the guard and output-cap review fixes,
  plus the spec/ticket commit that records this
- PRs: none (the lead opens it after review and e2e)
- Files: `src/Services/ChatAgent.App/Extensions/RateLimitingExtensions.cs`,
  `src/Services/ChatAgent.App/Routes/ChatRoute.cs`,
  `src/Services/ChatAgent.App/Services/{AgentService,ChatHistoryMemoryStorage,ChatHistoryWindow}.cs`,
  `src/Services/ChatAgent.App/Guards/{GuardChatClient,RelevanceGuard,ResponseGuard}.cs`,
  `src/Services/ChatAgent.App/Configurations/{AIAgentConfiguration,ChatHistoryOptions,GuardOptions}.cs`,
  `src/Services/ChatAgent.App/appsettings.json`;
  tests in `tests/Services/ChatAgent.App.Tests/{Extensions/RateLimitingExtensionsTests,Configurations/ChatHistoryOptionsTests,Services/ChatHistoryWindowTests,Services/ChatHistoryMemoryStorageTests,Services/AgentServiceHistoryTests,Guards/RelevanceGuardTests,Guards/ResponseGuardTests}.cs`
- Docs: `specs/chat-limits/` (spec, acceptance criteria, test plan, open questions),
  `docs/CHAT_AGENT_RAG.md`
- Memory: `.agent/memory/domains/identity.md`, `.agent/memory/index.md`,
  `.agent/memory/ops/commands.md`

## Decisions
- **The in-flight bound is the global limiter, scoped to endpoints whose policy is `chat`; the
  window stays the `chat` endpoint policy.** An endpoint gets one policy, so two
  `RequireRateLimiting` calls cannot work. Rejected: `RateLimiter.CreateChained` per partition (it
  does not dispose the limiters it wraps, so every sliding window's replenishment timer would leak
  as partitions come and go); a custom composite limiter (more code for the same result). The
  middleware takes the global lease first and releases it when the window rejects, so a
  concurrency rejection spends no window permit (tested). `ChatConcurrencyPolicyName` is removed.
- **Partition key: `NameIdentifier`, then raw `sub`, then the client IP, as `user:` / `ip:` keys.**
  `NameIdentifier` matches `CurrentUserContextMiddleware`; `sub` covers a scheme with mapping off;
  the prefixes keep a subject-less caller out of every customer bucket (OQ-6). The old
  `Identity.Name` fallback is dropped: a display name is not a unique key. The JWT setup is
  untouched (SEC-AUTH-002).
- **History cache: a dedicated `MemoryCache` owned by `ChatHistoryMemoryStorage`, sized in
  conversations (`Size = 1`).** Not `HybridCache` (copies mutable values; the agent appends in
  place) and not the shared `IMemoryCache` (a `SizeLimit` there forces a size on every other
  entry, HybridCache's L1 included). Each conversation is trimmed to `2 x PromptTurns` messages, so
  the count bounds memory. The storage became `sealed` and `IDisposable`.
- **Prompt window: newest first, stop at the first message that does not fit** (`ChatHistoryWindow`),
  so the window is contiguous. The new message is always sent and is not counted.
- **Output cap via `AzureOpenAIPromptExecutionSettings` with `SetNewMaxCompletionTokensEnabled`,
  under a local `#pragma warning disable SKEXP0010`**, the same pattern the embedding generator
  registration uses. `MaxOutputTokens` is an `int` with `0` = no cap, matching the other integer
  options rather than a nullable that binds awkwardly from JSON.
- **`TimeProvider` is an optional constructor parameter of `ChatHistoryMemoryStorage`**, adapted
  to the cache's `ISystemClock`, so sliding expiry is tested without waiting. MS DI fills the
  default; a test resolves the class from a validating container.
- **An unusable guard verdict blocks as `GuardCategory.OffTopic`** (the off-topic refusal), the
  same category the existing fail-closed path uses. `GuardChatClient.ReadString` reads verdict
  fields tolerantly, so a non-string value no longer throws and fails the turn.
- **Rate limiter tests drive `UseRateLimiter()` on an `ApplicationBuilder` without a server**, so
  no TestHost package is needed; the route test reads the real endpoint built by `MapChatRoutes`
  on `WebApplication.CreateSlimBuilder()`. Principals come from `new JwtBearerOptions().TokenHandlers`.
- Tests go in the existing `tests/Services/ChatAgent.App.Tests` project.
- **Review round 1:**
  - **`GuardChatClient.CompleteAsync` returns null only from its failure and timeout handlers**, and
    `""` for a successful empty reply; both guards apply `FailOpen` to null alone (OQ-9).
  - **A capped or empty draft returns null from `GenerateDraftAsync`** and the turn answers with
    `UnverifiedMessage` (review verdict left null, as on the error path) without calling the
    response guard. The stop cause is read from the connector's `FinishReason` metadata,
    compared case-insensitively to `length`; a test through the real
    `AzureOpenAIChatCompletionService` pins the key and value.
  - **The per-conversation lock is `lock (chatHistory)` on the cached instance.** Only
    `AgentService` and the storage touch it, and the storage builds it before caching. Each turn
    takes the lock twice (append the question and snapshot the prompt; append the answer and
    trim), and never across a model call or guard call. Turns of one customer can interleave
    when the concurrency limit is off, but a read never races a change and the last step of any
    turn is a trim.
  - **The cache stores the column-width text** (`storedQuestion`, and the answer truncated to
    `ChatMessageConfiguration.MaxContentLength`); the customer still receives the full answer.
  - **AC-10 is backed by the request body**, not just the settings flag: the real connector over a
    capturing `HttpClient`. The live deployment's acceptance stays with AC-16 (manual).
  - Negative `MaxOutputTokens` means no cap, documented rather than rejected: the existing options
    have no validation layer, and `> 0` is the only branch that sends the parameter.

## Gotchas
- The rate limiter middleware applies one `EnableRateLimitingAttribute` per endpoint (the last
  added); a second `RequireRateLimiting` silently replaces the first.
- `RateLimiter.CreateChained` does not dispose its inner limiters (probed: the inner limiter still
  acquires after the chain is disposed).
- `AzureOpenAIPromptExecutionSettings.SetNewMaxCompletionTokensEnabled` is SKEXP0010 (an error
  until suppressed).
- `dotnet format --verify-no-changes MangoAspire.sln` already fails on master with 25 findings in
  untouched files (`CHARSET` in OpenIdentity.App and three ChatAgent files, `ASP0019` in
  Identity.API); verify with `--include`. A new `.cs` file needs a UTF-8 BOM.
- Parallel agents share the session scratchpad: a sibling overwrote `baseline-warnings.txt`
  mid-run. The comparison still held (107 before and after, identical lists once worktree paths
  are stripped), but scratch files need ticket-prefixed names.
- `Paginate` (`Mango.Core.Pagination`) never returns fewer than 10 rows, so a smaller requested
  page silently gets 10.
- A `MemoryCache` over its `SizeLimit` refuses the new entry and compacts in the background, about
  5% of entries, least recently used first: other customers' conversations are evicted.
- `GetRecentMessagesAsync` is two queries (a count, then the page), not one.
- An incremental `dotnet build` does not re-report warnings for projects that are already up to
  date; use `--no-incremental` on the affected projects to see their warnings.

## Open Questions
See `specs/chat-limits/open-questions.md` (OQ-1..OQ-9, all decided 2026-12-05). OQ-1, OQ-6, OQ-7,
OQ-8 and OQ-9 are security calls whose Decides is the security lead; the lead raises them with the
user for explicit confirmation.

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

### blk-1 — AC-16 cannot be verified: the Azure OpenAI endpoint is unreachable (severity: low, opened: 2026-12-05, resolved: open)
- Environment, not code. On the lead's machine every model call fails with
  `HttpOperationException: No such host is known`: the configured AI endpoint's host does not
  resolve. The turn returns the unverified-answer fallback, so the failure path ends in the
  fallback text and not a blank stream.
- To close: run against a reachable deployment and ask an ordinary and a full-menu question. Check
  there is no `400`/`unsupported_parameter` for `max_completion_tokens` in the ChatAgent log and the
  answer is complete. If the deployment rejects the parameter, set `AIAgent:MaxOutputTokens` to `0`.
- The ticket stays `awaiting_approval` (lead's instruction); the request body itself is covered by
  `ChatStreamingAsync_When_SentThroughTheAzureConnector_Then_RequestCarriesMaxCompletionTokensAndNoMaxTokens`.

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Branch created from `origin/master` (`2237ea0`). Baseline `dotnet build MangoAspire.sln`:
  `107 Warning(s)`, `0 Error(s)`, none in ChatAgent.
- Confirmed the suspected limiter bug before any production change. New
  `tests/Services/ChatAgent.App.Tests/Extensions/RateLimitingExtensionsTests.cs`, run against the
  unchanged limiter (the in-flight test pointed at master's `chat-concurrency` policy):
  `Failed: 3, Passed: 1, Total: 4`.
  - Passed `JwtBearerDefaults_When_TokenCarriesSub_Then_SubjectArrivesAsNameIdentifier`:
    `JwtBearerOptions.MapInboundClaims` is `true` in .NET 11 and the principal has
    `NameIdentifier`, no `sub`.
  - Failed `ChatPolicy_When_TwoUsersShareTheGatewayIp_Then_EachUserHasItsOwnWindow`:
    `firstFromB should be 200 but was 429`.
  - Failed `ChatPolicy_When_AnotherUserHasATurnInFlight_Then_TheRequestIsNotRejected`:
    `fromB should be 200 but was 429`; with `ConcurrentTurns = 1` the whole service ran one chat
    turn at a time.
  - Failed `ChatRoute_When_OneUserExceedsThePermitLimit_Then_TheWindowLimitIsEnforced`:
    `[200, 200, 200]`; only the last `RequireRateLimiting` applies.
- Probed `RateLimiter.CreateChained`: it does not dispose its inner limiters, so a chained
  per-user limiter would leak each sliding window's replenishment timer (see Decisions).
- Spec and OQ-1..OQ-8 written; all decided under the user's blanket approval.
- Implemented in four commits; the limiter tests went green (7 of 7), and the new guard cases were
  red against master's guards (8 of 8 failed) before going green.
- Verification: ChatAgent tests 256 passed; `dotnet test MangoAspire.sln` 604 passed in 9 projects;
  build 107 warnings, identical to the baseline; format clean on the 17 changed files; harness
  check OK. AC-1..AC-14 and both non-functional items ticked with evidence.
- Status `awaiting_approval`: implementation done; waiting on lead review + e2e (AC-15, AC-16).
- Lead code review, round 1: approved with 2 important, 6 minor and 5 nit findings, all applied.
  The important two: an empty guard reply still failed open (new OQ-9, decided under the same
  blanket approval), and a draft cut off at the output cap reached the customer blank or truncated.
  ChatAgent tests 224 → 256 → 274; build still 107 warnings, none in ChatAgent; spec lint OK with
  AC-17..AC-22 ticked.
- Lead e2e on this branch (AppHost from this worktree, Duende): `pnpm --dir tests/e2e test` →
  `47 passed (1.2m)`, exit 0.
  - AC-15, live through the gateway (`POST https://localhost:7000/api/chat`, both callers on one
    client IP): the seed customer's turn #1 in flight, then 3 s later the customer's turn #2 and
    the seed admin's turn sent together → customer #1 `200`, customer #2 `429` in 13 ms, admin
    `200`. The ChatAgent log shows
    `Chat rate limit rejected a request from user:c2222222-2222-2222-2222-222222222222.` twice:
    keyed by user, not IP. The window burst was not run live; the unit test against the real route
    covers it. AC-15 ticked.
  - AC-16 blocked on environment (blk-1): the configured Azure OpenAI host does not resolve, so
    every model call fails and the turn returns the fallback text.
  - No Duende signing-key churn in the worktree; `git status` clean before recording.
- Status stays `awaiting_approval`: implementation, review and e2e done; AC-16 blocked on
  environment.
