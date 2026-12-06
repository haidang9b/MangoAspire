# Chat rate limiting, cost limits and guard fail-open

**Status:** approved
**Owner:** ChatAgent (SEC-CHAT-001)
**Last updated:** 2026-12-05

## Problem
Security finding SEC-CHAT-001 (backlog `docs/audits/2026-12-05-security-tech-debt-backlog.md`,
section 13; P2, severity Medium). Three weaknesses in `ChatAgent.App` let one customer degrade chat
for everyone or run up model cost, and let a manipulated guard wave a message through:

1. **Shared rate-limit bucket.** The limiter partitions on the `sub` claim. JwtBearer maps `sub` to
   `ClaimTypes.NameIdentifier`, so the lookup misses and the key falls back to the client IP. Every
   request arrives through the YARP gateway, so every customer shares one bucket. Confirmed by test
   before the fix: a second customer got `429` after the first used the window, and with
   `ConcurrentTurns = 1` the whole service ran one chat turn at a time.
2. **Window limit not applied.** Found while confirming item 1: `POST /api/chat` calls
   `RequireRateLimiting` twice, but the middleware reads only the last policy, so the per-minute
   window never applied (OQ-7).
3. **Unbounded history and cost.** History lives in a process-wide dictionary that is never
   evicted, and the whole cached history goes to the model every turn with no output-token cap.
4. **Guard fail-open on an unusable verdict.** When the relevance classifier replies with an
   unrecognised category, the message is allowed while `Guard:FailOpen` is true, the default. The
   classifier reads customer-authored text, so an unusable reply is what a successful injection
   against it looks like. The response reviewer has the same shape (OQ-8).

## User & outcome
- **Customers:** one customer's burst or open tabs no longer throttle anyone else; a customer who
  floods chat is limited per minute and to one turn in flight.
- **Operators:** memory held by chat history and the tokens sent per turn have fixed upper bounds
  set in configuration; `FailOpen` means "the guard model is unreachable" and nothing wider.

## Scope
### In
- Limiter partition key: `ClaimTypes.NameIdentifier` (as `CurrentUserContextMiddleware` reads it),
  then a raw `sub`, then the client IP for subject-less principals (OQ-6).
- Both the per-minute window and the in-flight bound apply to `POST /api/chat` (OQ-7).
- The model receives the system message, at most the last `History:PromptTurns` turns of earlier
  conversation within `History:PromptCharBudget` characters, and the new question (OQ-3).
- The agent's draft call caps output at `AIAgent:MaxOutputTokens`, sent as
  `max_completion_tokens` (OQ-4).
- The in-memory history is a dedicated `MemoryCache` with a size limit of
  `History:CacheSizeLimit` conversations and a sliding expiry of
  `History:CacheSlidingExpirationMinutes`; each conversation keeps at most the prompt window
  (OQ-5).
- `Guard:FailOpen` covers only a guard call that produced no reply (failed or timed out). Any
  reply without a usable verdict, an empty reply from a successful call included (OQ-9), blocks the
  question (relevance guard, OQ-1) or rejects the draft (response guard, OQ-8).
- A draft that stops at the output cap or has no text is never verified or shown: the customer
  gets the unverified-answer fallback (OQ-4).
- Unit tests; `docs/CHAT_AGENT_RAG.md`; a memory note on JwtBearer claim mapping.

### Out
- The JWT bearer configuration (`MapInboundClaims`, audience): owned by SEC-AUTH-002.
- A daily per-user token quota: deferred to a follow-up ticket (OQ-2).
- Execution settings on the guard calls: `GuardChatClient` deliberately sends none.
- Forwarded-headers handling in ChatAgent: the IP fallback is reached only by subject-less tokens
  (OQ-6).
- SPA changes: the `429` body and `Retry-After` are unchanged.

## Constraints & assumptions
- Don't touch the JWT bearer setup in `Extensions/IServiceCollectionExtensions.cs` (parallel
  SEC-AUTH-002). The fix lives in the limiter's claim lookup.
- No new package: `Microsoft.Extensions.Caching.Memory` and `System.Threading.RateLimiting` ship in
  the ASP.NET Core shared framework; `AzureOpenAIPromptExecutionSettings` is in the already
  referenced `Microsoft.SemanticKernel.Connectors.AzureOpenAI`.
- `HybridCache` (already used for the guard lexicon) is unsuitable for history: it hands out copies
  of mutable values, and the agent appends to the cached `ChatHistory` in place.
- The database stays the source of truth for history (every message is persisted as it is
  appended), so evicting a cached conversation loses nothing; the next turn reloads the window.
- The rate limiter runs after authorization, so `POST /api/chat` never reaches it unauthenticated.
- **Technical impact (ChatAgent only):** no feature slice, endpoint, DTO, migration or integration
  event changes. Files: `Extensions/RateLimitingExtensions.cs`, `Routes/ChatRoute.cs`,
  `Services/{AgentService,ChatHistoryMemoryStorage,ChatHistoryWindow}.cs`,
  `Guards/{RelevanceGuard,ResponseGuard}.cs`,
  `Configurations/{AIAgentConfiguration,ChatHistoryOptions,GuardOptions}.cs`, `appsettings.json`.
  Auth works the same under Duende and OpenIddict: both put the subject in `sub`.
- **Decided values (OQ-3, OQ-4, OQ-5):** `History:PromptTurns = 6`, `History:PromptCharBudget =
  12000`, `AIAgent:MaxOutputTokens = 4096` (`0` sends no cap), `History:CacheSizeLimit = 1000`,
  `History:CacheSlidingExpirationMinutes = 30`.

## Open questions
- [x] OQ-1: When the relevance classifier replies but its verdict is unusable (an unknown or missing category, or no JSON), should the message be blocked regardless of `Guard:FailOpen`? — owner: security lead
- [x] OQ-2: Should this ticket add a daily per-user token quota, and with what scope? — owner: PO
- [x] OQ-3: What bounds the earlier conversation sent to the model each turn (last N turns, a token or character budget, or both), and with what values? — owner: PO
- [x] OQ-4: What maximum output-token count should the agent's draft call send? — owner: PO
- [x] OQ-5: What size limit and expiry should the in-memory history cache use? — owner: PO
- [x] OQ-6: Should the limiter's fallback for a principal without a subject stay IP-based? — owner: security lead
- [x] OQ-7: The per-minute window is not enforced on `POST /api/chat`; should this ticket fix it? — owner: security lead
- [x] OQ-8: Should the response reviewer follow the OQ-1 rule, so `FailOpen` covers only a missing reply and an unusable verdict rejects the draft? — owner: security lead
- [x] OQ-9: Does an empty reply from a successful guard call count as unusable? — owner: security lead

## Related
- Ticket: `.agent/tickets/SEC-CHAT-001/ticket.md`
- Open questions: [open-questions.md](open-questions.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md), [docs/CHAT_AGENT_RAG.md](../../docs/CHAT_AGENT_RAG.md)
