# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

Suite run for the evidence below:
`dotnet test tests/Services/ChatAgent.App.Tests/ChatAgent.App.Tests.csproj` ->
`Passed!  - Failed: 0, Passed: 256, Skipped: 0, Total: 256`.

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
    `EvaluateAsync_When_ModelFailsAndFailOpenIsFalse_Then_BlocksTheQuestion`,
    `EvaluateAsync_When_ModelReplyIsEmptyAndFailOpenIsTrue_Then_AllowsTheQuestion`
    (`GuardChatClient.CompleteAsync` returns null for both a failure and a timeout).
- [x] AC-9: Given no `AIAgent:History` configuration, when a customer with more than 6 earlier turns sends a message, then the model receives the 6 most recent earlier turns (12 messages) within 12,000 characters. (OQ-3)
  - Evidence: xUnit `ChatStreamingAsync_When_HistoryOptionsAreNotConfigured_Then_ModelReceivesTheLastSixTurns`,
    `ChatStreamingAsync_When_EarlierTurnsAreLong_Then_TheDefaultTwelveThousandCharBudgetApplies`,
    `Defaults_When_HistoryIsNotConfigured_Then_MatchTheDecidedLimits`.
- [x] AC-10: Given no `AIAgent:MaxOutputTokens` configuration, when the agent drafts an answer, then the cap is 4,096 tokens sent as `max_completion_tokens`; and given `AIAgent:MaxOutputTokens = 0`, then no cap is sent. (OQ-4)
  - Evidence: xUnit `ChatStreamingAsync_When_MaxOutputTokensIsNotConfigured_Then_CapIs4096SentAsMaxCompletionTokens`,
    `ChatStreamingAsync_When_MaxOutputTokensIsZero_Then_NoCapIsSent`.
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

## Running stack (lead e2e / manual)
- [ ] AC-15: Given the running stack with a live model, when two signed-in customers chat through the gateway at the same time, then both receive answers; and when one sends more than `PermitLimit` messages within a minute, only that customer sees the "sending messages a bit fast" message.
  - Evidence: pending lead e2e/manual — two browser sessions (two seed accounts) chatting through
    the gateway at once both get answers; a burst of 13+ messages in a minute from one session gets
    the `429` message there only; ChatAgent logs `Chat rate limit rejected a request from user:<id>`.
- [ ] AC-16: Given the configured Azure OpenAI chat deployment, when a customer asks an ordinary menu question, then the draft call succeeds with `max_completion_tokens` (no `400` unsupported-parameter error in the ChatAgent log) and the answer is complete. (OQ-4)
  - Evidence: pending lead manual check — ask "what's on the menu?" and a full-menu question; no
    `400`/`unsupported_parameter` in the ChatAgent log and the answer is not cut off. If the
    deployment rejects the parameter, set `AIAgent:MaxOutputTokens` to `0`.

## Non-functional
- [x] Security: no new unauthenticated surface; `POST /api/chat` still requires the `ApiScope` policy and carries exactly one rate-limiting policy.
  - Evidence: xUnit `ChatRoute_When_Mapped_Then_RequiresTheApiScopePolicyAndOneRateLimitPolicy`.
- [x] Performance: no extra database query on a cached turn; an evicted or rejected conversation costs one indexed `chat_messages` read.
  - Evidence: xUnit `GetChatHistoryAsync_When_CalledTwiceForOneCustomer_Then_ReadsTheDatabaseOnce`,
    `GetChatHistoryAsync_When_IdleLongerThanTheSlidingExpiry_Then_ReloadsFromTheDatabase`.

## Out of scope (reminder)
- The JWT bearer configuration (SEC-AUTH-002).
- A daily per-user token quota (OQ-2, follow-up ticket).
- Settings on the guard model calls, and forwarded-headers handling.
