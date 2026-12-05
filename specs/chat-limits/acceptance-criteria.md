# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given two customers whose JwtBearer-validated tokens carry different subjects and whose requests reach ChatAgent from the same gateway IP, when the first customer uses up the chat window, then the second customer's chat request is still accepted and the first customer's next request is rejected with `429`.
- [ ] AC-2: Given one customer with a chat turn in flight, when a different customer sends a chat turn from the same gateway IP, then it is accepted, and a second concurrent turn from the first customer is rejected with `429`.
- [ ] AC-3: Given a conversation longer than the configured prompt window, when the customer sends a new message, then the model receives the system message, at most the configured number of most recent earlier turns within the configured character budget (newest kept first), and the new message in full; older messages are not sent.
- [ ] AC-4: Given a conversation that keeps growing, when turns are appended (answered or refused), then the cached in-memory history holds at most twice the configured prompt turns of messages besides the system message, and a cold load reads the same number from the database.
- [ ] AC-5: Given the history cache already holds its configured number of conversations, when another customer's history is loaded, then it is served from the database without growing the cache, and loading it again reads the database again.
- [ ] AC-6: Given a configured output-token cap, when the agent drafts an answer, then the execution settings sent to the model carry that cap.

## Decided by open questions
- [ ] AC-7: Given `Guard:FailOpen` is true and a question the lexicon does not cover, when the classifier replies with an unrecognised category, no category, a non-string category or no JSON, then the question is blocked and the agent never runs. (OQ-1)
- [ ] AC-8: Given the classifier call fails or times out (no reply), when `Guard:FailOpen` is true then the question is allowed, and when it is false then the question is blocked. (OQ-1)
- [ ] AC-9: Given no `AIAgent:History` configuration, when a customer with more than 6 earlier turns sends a message, then the model receives the 6 most recent earlier turns (12 messages) within 12,000 characters. (OQ-3)
- [ ] AC-10: Given no `AIAgent:MaxOutputTokens` configuration, when the agent drafts an answer, then the cap is 4,096 tokens sent as `max_completion_tokens`; and given `AIAgent:MaxOutputTokens = 0`, then no cap is sent. (OQ-4)
- [ ] AC-11: Given a cached conversation left idle for longer than `History:CacheSlidingExpirationMinutes` (default 30, with `History:CacheSizeLimit` default 1,000), when the customer returns, then the history is reloaded from the database. (OQ-5)
- [ ] AC-12: Given an authenticated principal with no subject claim, when it calls the chat endpoint, then it is partitioned by client IP, separately from every customer's bucket and from other IPs. (OQ-6)
- [ ] AC-13: Given the real `POST /api/chat` route, when one customer sends more sequential turns than `PermitLimit` within the window, then the extra turn is rejected with `429`; and a turn rejected for concurrency does not spend a window permit. (OQ-7)
- [ ] AC-14: Given `Guard:FailOpen` is true and a draft that passes the fact check, when the reviewer replies with an unknown verdict, `revised` without content, or no JSON, then the draft is rejected with the unverified-answer fallback; and when the reviewer gives no reply, the clean draft is still approved. (OQ-8)

## Running stack (lead e2e / manual)
- [ ] AC-15: Given the running stack with a live model, when two signed-in customers chat through the gateway at the same time, then both receive answers; and when one sends more than `PermitLimit` messages within a minute, only that customer sees the "sending messages a bit fast" message.
- [ ] AC-16: Given the configured Azure OpenAI chat deployment, when a customer asks an ordinary menu question, then the draft call succeeds with `max_completion_tokens` (no `400` unsupported-parameter error in the ChatAgent log) and the answer is complete. (OQ-4)

## Non-functional
- [ ] Security: no new unauthenticated surface; `POST /api/chat` still requires the `ApiScope` policy and carries exactly one rate-limiting policy.
- [ ] Performance: no extra database query on a cached turn; an evicted or rejected conversation costs one indexed `chat_messages` read.

## Out of scope (reminder)
- The JWT bearer configuration (SEC-AUTH-002).
- A daily per-user token quota (OQ-2, follow-up ticket).
- Settings on the guard model calls, and forwarded-headers handling.
