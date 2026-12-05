# Test plan

## Coverage strategy
All logic is in `ChatAgent.App`, so xUnit + Moq + Shouldly in `tests/Services/ChatAgent.App.Tests/`
covers it, mirroring the source folders:

- `Extensions/RateLimitingExtensionsTests.cs`: principals come from the token handler JwtBearer
  installs by default (`new JwtBearerOptions().TokenHandlers`), so the claim types are the real
  ones. Requests run through `UseRateLimiter()` on an `ApplicationBuilder` with no server. The
  route test reads the real `POST /api/chat` metadata from `MapChatRoutes`.
- `Services/ChatHistoryWindowTests.cs`: the prompt window and the per-conversation trim.
- `Services/AgentServiceHistoryTests.cs`: what the model receives (history and execution settings)
  and what stays cached. Two tests put the real `AzureOpenAIChatCompletionService` over an
  `HttpClient` with a capturing handler, to check the request body and how a `length` stop reaches
  the response metadata.
- `Services/ChatHistoryMemoryStorageTests.cs`: cache hits, the size limit and sliding expiry (a
  test `TimeProvider`), with the repository mocked behind a real `IServiceScopeFactory`.
- `Guards/RelevanceGuardTests.cs`, `Guards/ResponseGuardTests.cs`: the fail-open split.
- `Guards/GuardChatClientTests.cs`: null only for a failed or timed-out call, a string otherwise.
- `Configurations/ChatHistoryOptionsTests.cs`: the decided defaults.

A live model and the gateway are needed for AC-15 and AC-16; the lead checks them on the running
stack.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |             |            |        |
| AC-7  |      x       |             |            |        |
| AC-8  |      x       |             |            |        |
| AC-9  |      x       |             |            |        |
| AC-10 |      x       |             |            |        |
| AC-11 |      x       |             |            |        |
| AC-12 |      x       |             |            |        |
| AC-13 |      x       |             |            |        |
| AC-14 |      x       |             |            |        |
| AC-15 |      x       |             |            |   x    |
| AC-16 |              |             |            |   x    |
| AC-17 |      x       |             |            |        |
| AC-18 |      x       |             |            |        |
| AC-19 |      x       |             |            |        |
| AC-20 |      x       |             |            |        |
| AC-21 |      x       |             |            |        |
| AC-22 |      x       |             |            |        |

## Scenarios
- Priority 1 (main flow): two customers on one gateway IP keep separate window and concurrency
  buckets (AC-1, AC-2); the real route enforces the window (AC-13); the model receives a bounded
  window (AC-3, AC-9) and a capped output (AC-6, AC-10).
- Priority 2 (functional): the cached conversation is trimmed after answered and refused turns
  (AC-4); a cache hit does not touch the database; the cache refuses entries past its size limit
  (AC-5) and drops idle ones (AC-11).
- Priority 3 (unhappy / edge / permission): unusable classifier replies block under fail-open, a
  missing reply still follows `FailOpen` (AC-7, AC-8); unusable reviewer replies reject (AC-14); a
  subject-less principal partitions by IP (AC-12); a concurrency rejection spends no window permit
  (AC-13); a single earlier message larger than the budget is dropped; `MaxOutputTokens = 0` sends
  no cap; an empty guard reply blocks or rejects (AC-17); a draft cut off at the cap or without text
  falls back (AC-18); concurrent turns on one history (AC-19); an over-long answer is cached as
  stored (AC-20); a window smaller than a page (AC-21); non-chat requests and a window rejection
  leave the in-flight bound alone (AC-22).
- Priority 4 (runtime): AC-15 and AC-16 on the running stack.

## Risks
- The rate limiter tests drive the middleware without a server or authentication; authorization
  order (`UseAuthorization` before `UseRateLimiter`) is covered by reading the pipeline, not by a
  test.
- Whether the live deployment accepts `max_completion_tokens` is only observable on the stack
  (AC-16). The lead's 2026-12-05 run could not check it: the configured Azure OpenAI endpoint does
  not resolve from that machine (`No such host is known`), so AC-16 waits on a reachable deployment.
- AC-15 was run live for the concurrency case only (two users on one client IP through the
  gateway); its window case rests on the unit test against the real route metadata.
