# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

Suite run for the evidence below:
`dotnet test tests/Services/ChatAgent.App.Tests/ChatAgent.App.Tests.csproj` ->
`Passed!  - Failed: 0, Passed: 274, Skipped: 0, Total: 274`.

- [x] AC-1: Given two customers whose JwtBearer-validated tokens carry different subjects and whose requests reach ChatAgent from the same gateway IP, when the first customer uses up the chat window, then the second customer's chat request is still accepted and the first customer's next request is rejected with `429`.
  - Evidence: xUnit `ChatPolicy_When_TwoUsersShareTheGatewayIp_Then_EachUserHasItsOwnWindow` (red on
    master `2237ea0`: `firstFromB should be 200 but was 429`) and
    `JwtBearerDefaults_When_TokenCarriesSub_Then_SubjectArrivesAsNameIdentifier`.
- [x] AC-2: Given one customer with a chat turn in flight, when a different customer sends a chat turn from the same gateway IP, then it is accepted, and a second concurrent turn from the first customer is rejected with `429`.
  - Evidence: xUnit `ChatPolicy_When_AnotherUserHasATurnInFlight_Then_TheRequestIsNotRejected` (red on
    master: `fromB should be 200 but was 429`).
- [x] AC-3: Given a conversation longer than the configured prompt window, when the customer sends a new message, then the model receives the system message, at most the configured number of most recent earlier turns within the configured character budget (newest kept first), and the new message in full; older messages are not sent.
  - Evidence: xUnit `ChatStreamingAsync_When_HistoryIsLongerThanTheWindow_Then_ModelReceivesOnlyTheRecentTurns`,
    `ForPrompt_When_ConversationExceedsTheTurnLimit_Then_KeepsOnlyTheMostRecentTurns`,
    `ForPrompt_When_EarlierMessagesExceedTheCharBudget_Then_DropsTheOldestFirst`,
    `ForPrompt_When_TheLatestEarlierMessageAloneExceedsTheBudget_Then_SendsNoEarlierMessages`,
    `ForPrompt_When_TheNewMessageIsLongerThanTheBudget_Then_ItIsStillSent`.
- [x] AC-4: Given a conversation that keeps growing, when turns are appended (answered or refused), then the cached in-memory history holds at most twice the configured prompt turns of messages besides the system message, and a cold load reads the same number from the database.
  - Evidence: xUnit `ChatStreamingAsync_When_ConversationKeepsGrowing_Then_CachedHistoryStaysWithinTheWindow`,
    `ChatStreamingAsync_When_QuestionIsRefused_Then_CachedHistoryIsStillTrimmed`,
    `GetChatHistoryAsync_When_ColdLoading_Then_ReadsOnlyThePromptWindowFromTheDatabase`,
    `TrimToRecent_When_HistoryExceedsTheLimit_Then_DropsTheOldestAndKeepsTheSystemMessage`.
- [x] AC-5: Given the history cache already holds its configured number of conversations, when another customer's history is loaded, then it is served from the database without growing the cache, and loading it again reads the database again.
  - Evidence: xUnit `GetChatHistoryAsync_When_CacheIsFull_Then_AnotherCustomerIsServedWithoutBeingCached`.
- [x] AC-6: Given a configured output-token cap, when the agent drafts an answer, then the execution settings sent to the model carry that cap.
  - Evidence: xUnit `ChatStreamingAsync_When_MaxOutputTokensIsConfigured_Then_TheDraftCallCarriesTheCap`.

## Decided by open questions
- [x] AC-7: Given `Guard:FailOpen` is true and a question the lexicon does not cover, when the classifier replies with an unrecognised category, no category, a non-string category or no JSON, then the question is blocked and the agent never runs. (OQ-1)
  - Evidence: xUnit `EvaluateAsync_When_ModelReplyHasNoUsableVerdictAndFailOpenIsTrue_Then_BlocksTheQuestion`
    (4 cases; all 4 red against master's guard), and
    `ChatStreamingAsync_When_QuestionIsRefused_Then_CachedHistoryIsStillTrimmed` (a blocked verdict
    never calls the model: `chatService.Received.ShouldBeNull()`).
- [x] AC-8: Given the classifier call fails or times out (no reply), when `Guard:FailOpen` is true then the question is allowed, and when it is false then the question is blocked. (OQ-1)
  - Evidence: xUnit `EvaluateAsync_When_ModelFailsAndFailOpenIsTrue_Then_AllowsTheQuestion`,
    `EvaluateAsync_When_ModelFailsAndFailOpenIsFalse_Then_BlocksTheQuestion`, and at the client
    `CompleteAsync_When_CallFails_Then_ReturnsNull`, `CompleteAsync_When_CallTimesOut_Then_ReturnsNull`
    (null is the "no reply" both guards hand to `FailOpen`).
- [x] AC-9: Given no `AIAgent:History` configuration, when a customer with more than 6 earlier turns sends a message, then the model receives the 6 most recent earlier turns (12 messages) within 12,000 characters. (OQ-3)
  - Evidence: xUnit `ChatStreamingAsync_When_HistoryOptionsAreNotConfigured_Then_ModelReceivesTheLastSixTurns`,
    `ChatStreamingAsync_When_EarlierTurnsAreLong_Then_TheDefaultTwelveThousandCharBudgetApplies`,
    `Defaults_When_HistoryIsNotConfigured_Then_MatchTheDecidedLimits`.
- [x] AC-10: Given no `AIAgent:MaxOutputTokens` configuration, when the agent drafts an answer, then the cap is 4,096 tokens sent as `max_completion_tokens`; and given `AIAgent:MaxOutputTokens = 0`, then no cap is sent. (OQ-4)
  - Evidence: xUnit `ChatStreamingAsync_When_SentThroughTheAzureConnector_Then_RequestCarriesMaxCompletionTokensAndNoMaxTokens`
    (the real `AzureOpenAIChatCompletionService` over a capturing `HttpClient`: the request body has
    `"max_completion_tokens": 4096` and no `max_tokens`),
    `ChatStreamingAsync_When_MaxOutputTokensIsNotConfigured_Then_SettingsCap4096WithTheNewParameterName`,
    `ChatStreamingAsync_When_MaxOutputTokensIsZero_Then_NoCapIsSent`. Whether the live deployment
    accepts it stays with AC-16.
- [x] AC-11: Given a cached conversation left idle for longer than `History:CacheSlidingExpirationMinutes` (default 30, with `History:CacheSizeLimit` default 1,000), when the customer returns, then the history is reloaded from the database. (OQ-5)
  - Evidence: xUnit `GetChatHistoryAsync_When_IdleLongerThanTheSlidingExpiry_Then_ReloadsFromTheDatabase`,
    `GetChatHistoryAsync_When_EachTurnFallsInsideTheSlidingExpiry_Then_StaysCached` (both on default
    options), `Defaults_When_HistoryIsNotConfigured_Then_MatchTheDecidedLimits`.
- [x] AC-12: Given an authenticated principal with no subject claim, when it calls the chat endpoint, then it is partitioned by client IP, separately from every customer's bucket and from other IPs. (OQ-6)
  - Evidence: xUnit `ChatPolicy_When_PrincipalHasNoSubject_Then_PartitionsByClientIpApartFromCustomers`.
- [x] AC-13: Given the real `POST /api/chat` route, when one customer sends more sequential turns than `PermitLimit` within the window, then the extra turn is rejected with `429`; and a turn rejected for concurrency does not spend a window permit. (OQ-7)
  - Evidence: xUnit `ChatRoute_When_OneUserExceedsThePermitLimit_Then_TheWindowLimitIsEnforced` (red on
    master: `[200, 200, 200]`) and
    `ChatPolicy_When_ATurnIsRejectedForConcurrency_Then_ItDoesNotSpendAWindowPermit`.
- [x] AC-14: Given `Guard:FailOpen` is true and a draft that passes the fact check, when the reviewer replies with an unknown verdict, `revised` without content, or no JSON, then the draft is rejected with the unverified-answer fallback; and when the reviewer gives no reply, the clean draft is still approved. (OQ-8)
  - Evidence: xUnit `ReviewAsync_When_ReviewerReplyHasNoUsableVerdictAndFailOpenIsTrue_Then_RejectsTheDraft`
    (4 cases; all 4 red against master's guard) and
    `ReviewAsync_When_GuardFailsAndFailOpenIsTrue_Then_SendsTheDraft`.

## Added in code review (2026-12-05)
- [x] AC-17: Given `Guard:FailOpen` is true, when a guard call succeeds but returns empty or whitespace content, then the relevance guard blocks the question and the response guard rejects the draft; only a failed or timed-out call returns no reply and follows `FailOpen`. (OQ-9)
  - Evidence: xUnit `EvaluateAsync_When_ModelReplyIsEmptyAndFailOpenIsTrue_Then_BlocksTheQuestion`,
    `ReviewAsync_When_ReviewerReplyIsEmptyAndFailOpenIsTrue_Then_RejectsTheDraft`,
    `CompleteAsync_When_CallSucceedsWithNoContent_Then_ReturnsAStringNotNull`,
    `CompleteAsync_When_CallFails_Then_ReturnsNull`, `CompleteAsync_When_CallTimesOut_Then_ReturnsNull`.
- [x] AC-18: Given the draft call stops at the output cap (finish reason `length`) or returns no text, when the agent answers, then the customer receives the unverified-answer fallback, a warning naming `AIAgent:MaxOutputTokens` is logged, the response guard is not called, and the saved assistant message is the fallback, never empty. (OQ-4)
  - Evidence: xUnit `ChatStreamingAsync_When_TheDraftStopsAtTheCapOrHasNoText_Then_TheFallbackIsShownAndSaved`
    (3 cases) and `ChatStreamingAsync_When_TheAzureConnectorReportsALengthStop_Then_AnswersWithTheFallback`
    (the real connector's `FinishReason` metadata for `"finish_reason": "length"`).
- [x] AC-19: Given turns for one customer run concurrently (the concurrency limit off or raised), when they read, append and trim the cached history, then no read races a change and the history stays within the window.
  - Evidence: xUnit `ChatStreamingAsync_When_TurnsForOneCustomerRunConcurrently_Then_CachedHistoryStaysConsistent`
    (40 parallel turns on one cached history).
- [x] AC-20: Given an answer longer than the 4,000-character column, when the turn completes, then the customer sees the whole answer and the cached assistant message is the same truncated text the database stores.
  - Evidence: xUnit `ChatStreamingAsync_When_TheAnswerIsLongerThanTheColumn_Then_TheCacheHoldsTheStoredText`.
- [x] AC-21: Given `History:PromptTurns` below 5, when a conversation is cold-loaded, then the cached history keeps only the prompt window, although a page read returns at least 10 messages.
  - Evidence: xUnit `GetChatHistoryAsync_When_PromptWindowIsSmallerThanAPage_Then_KeepsOnlyTheWindow`.
- [x] AC-22: Given the global in-flight limiter, when non-chat requests (`GET /api/chat-histories`) overlap, then none is rejected; and when the window rejects a chat turn, the in-flight permit is released. (OQ-7)
  - Evidence: xUnit `GlobalLimiter_When_NonChatRequestsOverlap_Then_NoneIsRejected`,
    `ChatPolicy_When_TheWindowRejects_Then_TheInFlightPermitIsReleased`.

## Running stack (lead e2e / manual)
- [x] AC-15: Given the running stack with a live model, when two signed-in customers chat through the gateway at the same time, then both receive answers; and when one sends more than `PermitLimit` messages within a minute, only that customer sees the "sending messages a bit fast" message.
  - Evidence: lead e2e, 2026-12-05, AppHost from this branch (Duende): `pnpm --dir tests/e2e test` ->
    `47 passed (1.2m)`, exit 0. Concurrency case verified live through the gateway
    (`POST https://localhost:7000/api/chat`), both callers on one client IP: the seed customer's
    turn #1 in flight, then 3 s later the customer's turn #2 and the seed admin's turn sent
    together -> customer #1 `200`, customer #2 `429` in 13 ms, admin `200`; the ChatAgent log shows
    `Chat rate limit rejected a request from user:c2222222-2222-2222-2222-222222222222.` (2
    occurrences, keyed by user, not IP). The two `200` turns carried the unverified-answer fallback,
    because the model endpoint is unreachable on that machine (see AC-16); the limiter behaviour is
    what this AC checks. Window case (more than `PermitLimit` turns a minute) verified by unit test
    `ChatRoute_When_OneUserExceedsThePermitLimit_Then_TheWindowLimitIsEnforced`, not live.
- [ ] AC-16: Given the configured Azure OpenAI chat deployment, when a customer asks an ordinary menu question, then the draft call succeeds with `max_completion_tokens` (no `400` unsupported-parameter error in the ChatAgent log) and the answer is complete. (OQ-4)
  - Evidence: blocked: the configured Azure OpenAI endpoint is unreachable from the lead's machine
    (`HttpOperationException: No such host is known` on every model call); verify against a
    reachable deployment — ask "what's on the menu?" and a full-menu question; no
    `400`/`unsupported_parameter` in the ChatAgent log and the answer is not cut off. If the
    deployment rejects the parameter, set `AIAgent:MaxOutputTokens` to `0`. Seen meanwhile: the
    failing call ended in the fallback text ("Sorry — I couldn't put together a reliable answer for
    that…"), not a blank stream.

## Non-functional
- [x] Security: no new unauthenticated surface; `POST /api/chat` still requires the `ApiScope` policy and carries exactly one rate-limiting policy.
  - Evidence: xUnit `ChatRoute_When_Mapped_Then_RequiresTheApiScopePolicyAndOneRateLimitPolicy`.
- [x] Performance: no extra database query on a cached turn; an evicted or rejected conversation costs one reload on its next turn: two queries on `chat_messages`, a count and one page.
  - Evidence: xUnit `GetChatHistoryAsync_When_CalledTwiceForOneCustomer_Then_ReadsTheDatabaseOnce`,
    `GetChatHistoryAsync_When_IdleLongerThanTheSlidingExpiry_Then_ReloadsFromTheDatabase`.

## Out of scope (reminder)
- The JWT bearer configuration (SEC-AUTH-002).
- A daily per-user token quota (OQ-2, follow-up ticket).
- Settings on the guard model calls, and forwarded-headers handling.
