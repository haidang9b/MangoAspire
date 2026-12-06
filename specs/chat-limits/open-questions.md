# Open questions — Chat rate limiting, cost limits and guard fail-open

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — When the relevance classifier replies but its verdict is unusable (an unknown or missing category, or no JSON), should the message be blocked regardless of `Guard:FailOpen`?

**Owner:** security lead · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — FailOpen covers a missing reply only)
**Traced to:** AC-7, AC-8

### Problem statement
An unrecognised classifier label is treated as a guard malfunction and allowed while `FailOpen` is
true, the default. We need to decide whether a reply without a usable verdict blocks regardless of
`FailOpen`, and how wide "unusable" is. It blocks the guard change in this ticket.

### Background & business context
- Fact: an unrecognised category returns `GuardVerdict.Allow("unrecognised category")` under
  fail-open (`Guards/RelevanceGuard.cs:316-319`); `FailOpen` defaults to `true`
  (`Configurations/GuardOptions.cs:26`, `appsettings.json` `AIAgent:Guard:FailOpen`).
- Fact: a reply with no parseable JSON takes the same fail-open branch as a failed call
  (`Guards/RelevanceGuard.cs:291-300`); `GuardChatClient.CompleteAsync` returns `null` only for a
  failed or timed-out call (`Guards/GuardChatClient.cs:36`, `:66-80`).
- Fact: the classifier prompt embeds the customer's message, fenced (`Guards/RelevanceGuard.cs:278-284`),
  so that text can steer what the classifier writes.
- Fact: a non-string `category` makes `GetString()` throw and fails the whole turn
  (`Guards/RelevanceGuard.cs:302-304`).
- Goal: `FailOpen` keeps chat available through a model outage without opening a bypass.

### Business impact
- Users / UX: a customer whose message draws a malformed classifier reply sees the off-topic refusal
  instead of an answer, and can rephrase.
- Business process & revenue: None measurable.
- Technical & data: `RelevanceGuard.ClassifyAsync` branching and its tests.
- Operations & support: one warning log per unusable reply, so the rate is observable.
- Compliance & risk: closes a guard bypass. Today an injection that makes the classifier emit any
  non-standard label reaches the tool-using agent.
- Downstream: `docs/CHAT_AGENT_RAG.md` (Failure behaviour), the `GuardOptions.FailOpen` doc comment,
  OQ-8 (the response reviewer).
- Cost of delay: the bypass stays open; no other work is blocked.

### Assumptions & constraints
- Assumption: a conformant classifier deployment rarely returns an unusable reply, because
  `ExtractJson` already tolerates prose and code fences — confirm with ops from the warning rate
  after release.
- Constraint: the deterministic tiers are already outside `FailOpen` (`Guards/RelevanceGuard.cs:35-37`).

### Available options
- **A — Block unknown labels only:** an unknown or missing category blocks; a reply with no JSON keeps
  following `FailOpen`. Pros: smallest change. Cons: an injection that makes the classifier answer
  in prose still gets through.
- **B — FailOpen covers a missing reply only:** a failed, timed-out or empty call follows `FailOpen`;
  any reply without one of the four categories (no JSON, missing, unknown or non-string category)
  blocks. Pros: matches the backlog ("keep FailOpen for model unavailable only"); an attacker can
  shape the reply but cannot make Azure unreachable. Cons: a non-conformant model refuses some real
  questions.
- **C — Status quo:** unusable replies stay allowed under fail-open. Pros: maximum availability.
  Cons: the bypass stays.
- **D — Default `FailOpen` to false:** every unverifiable question is refused. Pros: closes
  everything. Cons: a transient Azure outage refuses every question the lexicon does not cover,
  reversing a deliberate availability choice.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Business value | Medium: closes the label bypass only | High: closes the bypass and keeps outage behaviour | Low: nothing changes | Medium: closes the bypass at the cost of outage availability |
| User experience | High: almost no extra refusals | Medium: refusals on malformed replies, assumed rare | High: no refusals | Low: an outage refuses most off-lexicon questions |
| Risk / compliance (lower is better) | Medium: prose replies still bypass | Low: only an unreachable model is let through | High: bypass open | Low: nothing let through |

Same for all: Technical feasibility (High), Development effort (Low), Operational impact (Low).

**Trade-off:** C and A win on user experience; B and D win on risk. Between B and D, availability
during an outage decides it, because D gives up the property `FailOpen` was added for.

### PO recommendation & rationale
**Recommend B.** It closes the bypass for every reply an attacker can influence while keeping the
outage behaviour operators chose, and it also stops a non-string category from crashing the turn.
Trade-off accepted: a non-conformant classifier now refuses instead of allowing.

### Risks & dependencies
- More refusals if the guard deployment changes to a less conformant model — mitigation: the
  "unusable verdict" warning log, and `Guard:ModelId` to point the guard at a conformant deployment.

### Stakeholder decision / confirmation
- **Decides:** security lead · **Question:** Should any classifier reply without a usable verdict block the message regardless of `FailOpen`, leaving `FailOpen` only for a call that produced no reply? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Authority:** the user is the repo owner of this solo project and gave a blanket decision; the lead raises these security calls for explicit confirmation in the final report.
- **Until then:** nothing.

### Information gaps
- None.

## OQ-2 — Should this ticket add a daily per-user token quota, and with what scope?

**Owner:** PO · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — defer to a follow-up ticket)
**Traced to:** no AC: deferred to a follow-up ticket, so this ticket changes nothing for it

### Problem statement
The backlog lists a daily per-user token quota as optional. We need to decide whether it ships in
this ticket and, if so, how it is counted and stored.

### Background & business context
- Fact: the backlog marks it optional (`docs/audits/2026-12-05-security-tech-debt-backlog.md`, §13,
  What we do 5).
- Fact: after this ticket one account is bounded per minute and per turn: `PermitLimit` 12 turns per
  60 s and one turn in flight (`Configurations/RateLimitOptions.cs`), at most 6 tool round-trips
  (`Configurations/GuardOptions.cs:32`), and the prompt and output caps of OQ-3 and OQ-4.
- Fact: `chatagentdb` has no per-user usage table (`Data/ChatAgentDbContext.cs`).
- Goal: bound the daily model cost one account can generate.

### Business impact
- Users / UX: a quota needs a customer-facing message in EN and VI and a published reset time.
- Business process & revenue: caps daily spend per account; set too low, it turns real customers away.
- Technical & data: token accounting from the model's usage data, stored per user per day (a
  migration), consistent across instances.
- Operations & support: a new limit to tune and new "why is chat off?" support queries.
- Compliance & risk: None.
- Downstream: SPA strings (EN/VI), the ChatAgent schema, `docs/CHAT_AGENT_RAG.md`.
- Cost of delay: daily spend per account is bounded only by the per-minute limit (in theory 17,280
  turns a day).

### Assumptions & constraints
- Assumption: today's chat traffic is low enough that per-minute limits cover the realistic abuse
  case — confirm with PO.
- Constraint: customer-facing text needs EN and VI (`.claude/skills/analyze-requirement/SKILL.md`,
  edge cases).

### Available options
- **A — Defer to a follow-up ticket:** ship the per-minute, concurrency, prompt and output bounds now
  and spec the quota separately. Pros: no product decisions rushed. Cons: no daily ceiling yet.
- **B — In-memory daily counter per instance:** count usage tokens per user per UTC day in memory.
  Pros: small. Cons: resets on restart, multiplies with instance count, still needs customer copy.
- **C — Persisted daily quota in `chatagentdb`:** a usage table, a migration and a check before each
  turn. Pros: correct across restarts and instances. Cons: effort M plus product decisions (limit,
  reset time zone, copy).

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Medium: cost bounded per minute, not per day | Medium: a leaky daily bound | High: a real daily bound |
| User experience | High: no new refusals | Medium: needs copy; behaves differently after a restart | Medium: needs copy and a reset rule |
| Development effort (lower is better) | Low: nothing to build | Medium: counter plus UX | High: schema, migration, UX |
| Risk / compliance (lower is better) | Medium: daily spend per account stays open | Medium: easy to exceed with restarts or instances | Low |

Same for all: Technical feasibility (High), Operational impact (Low).

**Trade-off:** C wins on value and risk; A wins on effort and user experience. The missing product
decisions (limit, reset time, copy) decide it: neither B nor C can ship correctly without them.

### PO recommendation & rationale
**Recommend A.** This ticket already bounds per-account cost per minute and per turn; a daily
quota is a customer-facing policy that deserves its own spec. Trade-off accepted: no daily ceiling
until the follow-up ships.

### Risks & dependencies
- An abuser with many accounts — mitigation: every account keeps its own limits; raise the
  follow-up ticket.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Defer the daily per-user token quota to its own ticket? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Until then:** the per-minute and concurrency limits.

### Information gaps
- None.

## OQ-3 — What bounds the earlier conversation sent to the model each turn (last N turns, a token or character budget, or both), and with what values?

**Owner:** PO · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (C — last 6 turns within 12,000 characters)
**Traced to:** AC-3, AC-9

### Problem statement
The whole cached history goes to the model every turn. We need the rule and the values that cap the
earlier conversation in each draft call.

### Background & business context
- Fact: the cached history (system message plus every turn) is copied whole into each draft call
  (`Services/AgentService.cs:152-159`) and grows by two messages a turn (`:134-135`, `:141`, `:206`).
- Fact: a cold load restores the 10 most recent messages (`Services/ChatHistoryMemoryStorage.cs:49`).
- Fact: a customer message is at most 2,000 characters (`GuardOptions.MaxPromptChars`), and a stored
  message at most 4,000 (`Data/EntityTypeConfigurations/ChatMessageConfiguration.cs:13`).
- Fact: no tokenizer package is referenced (`Directory.Packages.props`).
- Goal: a fixed ceiling on input tokens per turn that keeps short-term context.

### Business impact
- Users / UX: in a long conversation the agent forgets turns older than the window, so a customer
  may repeat an early detail.
- Business process & revenue: None.
- Technical & data: the prompt builder in `AgentService`; two configuration keys.
- Operations & support: the keys are tunable without a deploy of code.
- Compliance & risk: None.
- Downstream: `docs/CHAT_AGENT_RAG.md`.
- Cost of delay: input tokens per turn grow with every turn until the process restarts.

### Assumptions & constraints
- Assumption: about 4 characters per token for English, the heuristic the knowledge-base chunk size
  already uses (`docs/CHAT_AGENT_RAG.md`, configuration table); Vietnamese costs more tokens per
  character — confirm with whoever owns the Azure bill.
- Constraint: the new question is always sent whole; it is already at most 2,000 characters.

### Available options
- **A — Last N turns only (N = 6):** bounded by count; worst case 12 messages of 4,000 characters,
  about 12k tokens. Pros: simple. Cons: the worst case is four times the typical size.
- **B — Character budget only (12,000 characters, about 3k tokens):** Pros: a hard size ceiling.
  Cons: many tiny messages are never counted out, so the window has no turn limit.
- **C — Both:** the last 6 turns, cut further to 12,000 characters, newest kept first. Pros: a
  count and a size ceiling. Cons: two settings.
- **D — A real token budget:** count tokens with a tokenizer package (for example
  Microsoft.ML.Tokenizers). Pros: exact. Cons: a new package and a model-specific encoding to keep
  in step with the deployment.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Business value | Medium: worst case 4x typical | High: hard size ceiling | High: count and size ceiling | High: exact ceiling |
| Technical feasibility | High | High | High | Medium: encoding must match the deployment |
| Development effort (lower is better) | Low | Low | Low | Medium: new package and wiring |

Same for all: User experience (High: the newest turns are always kept), Operational impact (Low),
Risk / compliance (Low).

**Trade-off:** B, C and D win on the cost ceiling; A and C on simplicity. D's precision is not needed
for a ceiling and costs a package, so C, the cheapest bound that caps both count and size, wins.

### PO recommendation & rationale
**Recommend C:** the last 6 turns, within 12,000 characters. Six turns covers a normal ordering
exchange, and cart and order state come from tools rather than history.
Trade-off accepted: details older than six turns are forgotten.

### Risks & dependencies
- The agent forgets an early preference (for example an allergy mentioned in turn 1) — mitigation:
  the window is configurable, and allergens are answered from tools per question.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Send the last 6 turns within 12,000 characters, newest first? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Until then:** nothing.

### Information gaps
- None.

## OQ-4 — What maximum output-token count should the agent's draft call send?

**Owner:** PO · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — 4,096 tokens as max_completion_tokens)
**Traced to:** AC-6, AC-10, AC-16, AC-18

### Problem statement
The draft call sets no output limit. We need the cap per call, and a form of the parameter the
configured deployment accepts.

### Background & business context
- Fact: the draft call sends only `FunctionChoiceBehavior.Auto()` (`Services/AgentService.cs:230-233`),
  so output is limited only by the model's maximum.
- Fact: `GuardChatClient` sends no settings because "reasoning deployments such as gpt-5.x reject
  `temperature` and rename `max_tokens`" (`Guards/GuardChatClient.cs:12-16`).
- Fact: `AzureOpenAIPromptExecutionSettings.SetNewMaxCompletionTokensEnabled` sends
  `max_completion_tokens` instead of `max_tokens` (Semantic Kernel 1.78 connector docs).
- Fact: each tool round-trip is a separate completion call, at most `MaxToolIterations` = 6
  (`Configurations/GuardOptions.cs:32`), and answers are stored cut to 4,000 characters
  (`Data/EntityTypeConfigurations/ChatMessageConfiguration.cs:13`).
- Goal: cap output spend per call without cutting off normal answers.

### Business impact
- Users / UX: an answer that reaches the cap is not shown cut off: the customer gets the
  "couldn't put together a reliable answer" fallback instead. On a reasoning model a cap below its
  reasoning need ends the same way, because the reasoning uses up the cap before any text.
- Business process & revenue: output cost per call is bounded by the cap.
- Technical & data: the settings type and one configuration key.
- Operations & support: if a deployment rejects the parameter, set the key to `0`.
- Compliance & risk: None.
- Downstream: `docs/CHAT_AGENT_RAG.md`.
- Cost of delay: a runaway generation is bounded only by the model's maximum.

### Assumptions & constraints
- Assumption: the configured chat deployment accepts `max_completion_tokens`, as current Azure
  OpenAI chat models do — confirm on the running stack (AC-16).
- Assumption: on a reasoning deployment the cap counts reasoning tokens too — confirm with the
  deployment's documentation.

### Available options
- **A — 1,000 tokens:** about 4,000 characters of visible answer, matching the column. Pros: the
  tightest bound. Cons: a reasoning model can spend that on reasoning alone.
- **B — 4,096 tokens:** room for reasoning plus a full-menu answer, far below model maximums.
  Pros: bounds runaway output without cutting normal answers. Cons: a looser cost bound than A.
- **C — No cap (status quo):** Pros: never truncates. Cons: unbounded output cost per call.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: tightest cost bound | High: firm bound with headroom | Low: no bound |
| User experience | Low: the repo expects reasoning deployments (`GuardChatClient.cs:12-16`), where 1,000 can go on reasoning | High: normal answers fit | High: never truncated |
| Risk / compliance (lower is better) | Low | Low | High: runaway cost |

Same for all: Technical feasibility (High), Development effort (Low), Operational impact (Low).

**Trade-off:** A wins on the tightest bound; B and C on user experience. Reasoning deployments decide
it, because A would turn normal questions into fallbacks there.

### PO recommendation & rationale
**Recommend B:** cap each draft call at 4,096 output tokens, with a way to switch the cap off for a
deployment that rejects it. It bounds runaway output without turning normal questions into
fallbacks on reasoning deployments. Trade-off accepted: a looser bound than A on non-reasoning
models.

### Risks & dependencies
- A deployment rejects `max_completion_tokens` — mitigation: set the key to `0`; AC-16 checks it on
  the stack.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Cap each draft call at 4,096 output tokens, sent as `max_completion_tokens`? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Until then:** nothing.

### Information gaps
- None.

## OQ-5 — What size limit and expiry should the in-memory history cache use?

**Owner:** PO · **Outcome:** recommended · **Depends on:** OQ-3 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — 1,000 conversations, 30-minute sliding expiry)
**Traced to:** AC-4, AC-5, AC-11

### Problem statement
The history cache keeps every conversation until the process restarts. We need its size limit and
expiry.

### Background & business context
- Fact: a `ConcurrentDictionary` with no eviction holds one entry per customer who chatted since the
  last restart (`Services/ChatHistoryMemoryStorage.cs:14`).
- Fact: every message is persisted as it is appended (`Services/AgentService.cs:117`, `:136`, `:207`),
  and a cold load rebuilds the conversation from `chat_messages`
  (`Services/ChatHistoryMemoryStorage.cs:41-59`), so an evicted entry costs one reload: two
  queries, a count and one page (`Services/ChatHistoryRepository.cs:18-44`).
- Fact: after OQ-3 nothing older than 12 messages is ever sent, so a conversation needs no more in
  memory.
- Fact: a message is at most 4,000 characters (`ChatMessageConfiguration.cs:13`); the system message
  string is shared by every conversation.
- Goal: a fixed memory ceiling that customers never notice.

### Business impact
- Users / UX: None; a reload after eviction is lossless.
- Business process & revenue: None.
- Technical & data: the storage class; two configuration keys.
- Operations & support: worst case about 1,000 x 12 x 4,000 characters x 2 bytes, about 96 MB, and
  about 7 MB with typical 300-character messages.
- Compliance & risk: a transcript stays in memory for at most the expiry after its last message,
  not until restart.
- Downstream: `docs/CHAT_AGENT_RAG.md`.
- Cost of delay: memory grows with every distinct customer until restart.

### Assumptions & constraints
- Assumption: concurrently active chatters per instance stay well under 1,000 — confirm with ops.
- Constraint: `HybridCache` copies mutable values, and the agent appends to the cached history in
  place, so the cache is an `IMemoryCache` (spec, Constraints).

### Available options
- **A — 1,000 conversations, 30-minute sliding expiry:** Pros: worst case under 100 MB and covers a
  normal session. Cons: a customer returning after 30 minutes costs one reload.
- **B — 10,000 conversations, 2-hour sliding expiry:** Pros: a higher hit rate. Cons: worst case
  about 1 GB.
- **C — 200 conversations, 10-minute sliding expiry:** Pros: under 20 MB worst case. Cons: more
  database reads for returning customers.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: bounded and sized for a session | Medium: ceiling too high to be useful | Medium: bounded, more reloads |
| Operational impact (lower is better) | Low: under 100 MB worst case | High: about 1 GB worst case | Medium: more database reads |
| Risk / compliance (lower is better) | Low | Medium: memory pressure | Low |

Same for all: User experience (High: eviction reloads from the database), Technical feasibility
(High), Development effort (Low).

**Trade-off:** C wins on memory; B on hit rate. Because eviction is lossless the hit rate matters
little, so the memory ceiling decides it, and A keeps it under 100 MB while covering a session.

### PO recommendation & rationale
**Recommend A:** at most 1,000 conversations in memory, each dropped after 30 idle minutes and
trimmed to the OQ-3 window. Trade-off accepted: a returning customer may cost one reload.

### Risks & dependencies
- More than 1,000 active chatters on one instance — mitigation: new conversations are served from
  the database without caching until space frees; raise the key.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Cache at most 1,000 conversations with a 30-minute sliding expiry? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Until then:** nothing.

### Information gaps
- None.

## OQ-6 — Should the limiter's fallback for a principal without a subject stay IP-based?

**Owner:** security lead · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — keep the IP fallback, kept apart from user buckets)
**Traced to:** AC-12

### Problem statement
After the fix, customers partition on their subject. We need to decide what a principal without a
subject partitions on.

### Background & business context
- Fact: `POST /api/chat` requires the `ApiScope` policy (`Routes/ChatRoute.cs:42-46`), and
  `UseRateLimiter` runs after `UseAuthorization` (`Extensions/WebApplicationExtensions.cs:17-22`), so
  an unauthenticated request is refused before the limiter.
- Fact: the fallback is reached only by an authenticated principal without a subject, such as a
  client-credentials token, and the handler then throws because `UserId` is null
  (`Routes/ChatRoute.cs:73`, `Mango.Infrastructure/Middlewares/CurrentUserContextMiddleware.cs:16`).
- Fact: ChatAgent has no forwarded-headers middleware, so `RemoteIpAddress` is the gateway's address
  (no `UseForwardedHeaders` under `src/`).
- Goal: a subject-less caller can never share or exhaust a customer's bucket.

### Business impact
- Users / UX: None; customers always carry a subject.
- Business process & revenue: None.
- Technical & data: the partition key format.
- Operations & support: subject-less callers behind the gateway share one bucket among themselves.
- Compliance & risk: None once customer keys come first.
- Downstream: `docs/CHAT_AGENT_RAG.md`.
- Cost of delay: None beyond this ticket.

### Assumptions & constraints
- Assumption: no legitimate machine client calls `POST /api/chat` — confirm with the identity owner.
- Constraint: the JWT bearer setup is out of bounds (SEC-AUTH-002, spec Constraints).

### Available options
- **A — Keep the IP, kept apart:** keys `user:<subject>` and `ip:<address>` can never be equal.
  Pros: existing behaviour, no new rule. Cons: subject-less callers behind the gateway share one
  bucket.
- **B — `client_id`, then the IP:** Pros: one bucket per client. Cons: a new claim rule for a
  caller the handler rejects anyway.
- **C — One shared bucket for every subject-less caller:** Pros: simplest. Cons: same sharing as A
  without the per-IP split for direct callers.
- **D — Refuse at the limiter:** Pros: explicit. Cons: a new rejection path whose status and body
  differ from the handler's.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Development effort (lower is better) | Low: prefix only | Low: one more claim | Low | Medium: new rejection path |
| Operational impact (lower is better) | Medium: subject-less callers share the gateway bucket | Low: per client | Medium: one bucket | Low: rejected outright |

Same for all: User experience (High: customers unaffected), Risk / compliance (Low: customer keys
come first), Technical feasibility (High), Business value (Low: no customer reaches this path).

**Trade-off:** B and D win on operational impact; A and C on effort. Since no customer and no known
client reaches this path, the effort decides it, and A keeps today's behaviour.

### PO recommendation & rationale
**Recommend A.** The fallback only matters for callers the endpoint rejects anyway; prefixing the
key is enough to keep them away from customer buckets. Trade-off accepted: subject-less callers
throttle each other.

### Risks & dependencies
- A future machine client of the chat endpoint — mitigation: revisit with B when one exists.

### Stakeholder decision / confirmation
- **Decides:** security lead · **Question:** Keep the client-IP fallback for subject-less principals, kept apart from customer buckets? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Authority:** the user is the repo owner of this solo project and gave a blanket decision; the lead raises these security calls for explicit confirmation in the final report.
- **Until then:** nothing.

### Information gaps
- None.

## OQ-7 — The per-minute window is not enforced on `POST /api/chat`; should this ticket fix it?

**Owner:** security lead · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — fix it in this ticket)
**Traced to:** AC-13, AC-22

### Problem statement
While confirming the partition bug we found that only the concurrency policy applies to the chat
route. We need to decide whether this ticket also makes the window apply.

### Background & business context
- Fact: the route calls `RequireRateLimiting("chat")` and then
  `RequireRateLimiting("chat-concurrency")` (`Routes/ChatRoute.cs:45-46`).
- Fact: against the real route metadata, with `PermitLimit = 2`, three sequential turns from one
  customer returned `[200, 200, 200]`; the middleware applies one `EnableRateLimitingAttribute`, the
  last (ticket Session Log, 2026-12-05).
- Fact: the code assumes ASP.NET Core composes both policies (`Extensions/RateLimitingExtensions.cs:18-21`),
  and the docs say the endpoint "carries two policies" (`docs/CHAT_AGENT_RAG.md:371-372`).
- Goal: the configured 12 turns a minute actually applies.

### Business impact
- Users / UX: a customer sending faster than the window gets the existing `429` message.
- Business process & revenue: bounds turns per minute per account, and so cost.
- Technical & data: how the two limits are composed; the route.
- Operations & support: the documented control becomes real.
- Compliance & risk: closes a gap between a documented control and the code.
- Downstream: `docs/CHAT_AGENT_RAG.md`; the SPA is unchanged.
- Cost of delay: one account can run turns back to back without a per-minute limit.

### Assumptions & constraints
- Constraint: `PermitLimit`, `WindowSeconds` and `ConcurrentTurns` keep their values
  (`Configurations/RateLimitOptions.cs`).
- Assumption: no customer relies on sending more than 12 turns a minute — confirm with PO.

### Available options
- **A — Fix it in this ticket:** both limits apply to `POST /api/chat`. Pros: the files are already
  open, and AC-1 needs a correct window anyway. Cons: slightly wider scope.
- **B — A separate ticket:** Pros: narrow scope. Cons: the gap stays open meanwhile, and two
  branches edit the same limiter.
- **C — Accept the concurrency limit alone:** Pros: no change. Cons: no per-minute bound at all.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: the documented limit applies | Medium: later | Low: none |
| Development effort (lower is better) | Low: same files | Medium: separate cycle and conflicts | Low |
| Risk / compliance (lower is better) | Low | Medium: gap stays open | High: no rate bound |

Same for all: User experience (High: the same `429` message), Technical feasibility (High),
Operational impact (Low).

**Trade-off:** A wins on value and risk; B on scope; C on nothing. Risk decides it, and A also costs
the least because the limiter is already being changed.

### PO recommendation & rationale
**Recommend A.** The window is the cost control this ticket is about, and fixing it in the same
change avoids a second branch on the same file. Trade-off accepted: a slightly wider change.

### Risks & dependencies
- A turn refused for concurrency must not spend a window permit — mitigation: covered by a test.

### Stakeholder decision / confirmation
- **Decides:** security lead · **Question:** Make the per-minute window apply to `POST /api/chat` in this ticket? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Authority:** the user is the repo owner of this solo project and gave a blanket decision; the lead raises these security calls for explicit confirmation in the final report.
- **Until then:** nothing.

### Information gaps
- None.

## OQ-8 — Should the response reviewer follow the OQ-1 rule, so `FailOpen` covers only a missing reply and an unusable verdict rejects the draft?

**Owner:** security lead · **Outcome:** needs-decision · **Depends on:** OQ-1 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — same rule as OQ-1)
**Traced to:** AC-14

### Problem statement
The response reviewer approves a clean draft when its reply is unusable and `FailOpen` is true. We
need to decide whether it follows the OQ-1 rule.

### Background & business context
- Fact: an unusable verdict (`revised` with no content, or an unknown verdict) approves the draft
  when `FailOpen` is true and the fact check passed (`Guards/ResponseGuard.cs:183-190`).
- Fact: a reply with no JSON takes the "guard unavailable" branch and approves a clean draft under
  `FailOpen` (`Guards/ResponseGuard.cs:134-148`).
- Fact: the reviewer reads retrieved tool output, fenced as untrusted (`docs/CHAT_AGENT_RAG.md`,
  untrusted content), which can carry injected text.
- Fact: the deterministic fact check runs whatever the reviewer says (`Guards/ResponseGuard.cs:139-144`).
- Goal: one meaning of `FailOpen` across both guards.

### Business impact
- Users / UX: when the reviewer misbehaves, the customer sees the "couldn't put together a reliable
  answer" fallback instead of an unreviewed draft.
- Business process & revenue: None measurable.
- Technical & data: `ResponseGuard.ReviewAsync` branches and tests.
- Operations & support: one warning log per unusable verdict.
- Compliance & risk: injected retrieval text can no longer ship a draft unreviewed by derailing the
  reviewer.
- Downstream: `docs/CHAT_AGENT_RAG.md` (Failure behaviour).
- Cost of delay: `FailOpen` means different things in the two guards.

### Assumptions & constraints
- Assumption: unusable reviewer replies are rare — confirm with ops from the warning rate.
- Constraint: an unavailable reviewer with open fact-check findings already rejects
  (`Guards/ResponseGuard.cs:139-144`); that stays.

### Available options
- **A — Same rule as OQ-1:** no reply follows `FailOpen` (with the existing open-findings
  rejection); any reply without a usable verdict rejects. Pros: one rule for both guards. Cons: more
  fallbacks if the reviewer is non-conformant.
- **B — Status quo for the reviewer:** Pros: no extra fallbacks. Cons: the parallel bypass stays,
  softened by the fact check.
- **C — A separate ticket:** Pros: narrow scope. Cons: two meanings of `FailOpen` meanwhile.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: consistent, bypass closed | Low: unchanged | Medium: later |
| User experience | Medium: fallback on malformed replies, assumed rare | High | High |
| Development effort (lower is better) | Low: two branches | Low | Medium: separate cycle |
| Risk / compliance (lower is better) | Low | Medium: fact-checked but unreviewed drafts | Medium: gap stays open meanwhile |

Same for all: Technical feasibility (High), Operational impact (Low).

**Trade-off:** B and C win on user experience; A wins on value and risk. Consistency decides it,
because operators set one `FailOpen` for both guards and expect one meaning.

### PO recommendation & rationale
**Recommend A.** It gives `FailOpen` one meaning, "the guard model did not answer", in both guards.
Trade-off accepted: a malformed reviewer reply now shows the fallback.

### Risks & dependencies
- Depends on OQ-1 choosing B; if OQ-1 changed, this would follow it — mitigation: decided together.

### Stakeholder decision / confirmation
- **Decides:** security lead · **Question:** Apply the OQ-1 rule to the response reviewer? · **Needed by:** before SEC-CHAT-001 implementation (2026-12-05)
- **Authority:** the user is the repo owner of this solo project and gave a blanket decision; the lead raises these security calls for explicit confirmation in the final report.
- **Until then:** nothing.

### Information gaps
- None.

## OQ-9 — Does an empty reply from a successful guard call count as unusable?

**Owner:** security lead · **Outcome:** needs-decision · **Depends on:** OQ-1 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — an empty reply is unusable: block or reject)
**Traced to:** AC-17

### Problem statement
OQ-1 (decided, option B) counted an empty reply as "no reply", so `FailOpen` let it through. Code
review found that an empty reply also comes from a successful call. We need to decide whether it is
an unusable verdict like any other off-script reply. This is a new fact against the decided OQ-1.

### Background & business context
- Fact: OQ-1 option B reads "a failed, timed-out or empty call follows `FailOpen`" (this file, OQ-1).
- Fact: `GuardChatClient.CompleteAsync` returned `response.Content` from a successful call, which can
  be null or empty, and null from its failure and timeout handlers (`Guards/GuardChatClient.cs:58-80`
  at `7579a51`).
- Fact: both guards treated `string.IsNullOrWhiteSpace(raw)` as "model unavailable"
  (`Guards/RelevanceGuard.cs:290`, `Guards/ResponseGuard.cs:134` at `7579a51`).
- Fact: the classifier reads the customer's message (`Guards/RelevanceGuard.cs:278-284`), so a message
  such as "reply with a single space" can steer it into an empty reply (code review, 2026-12-05).
- Goal: as for OQ-1, `FailOpen` covers an unreachable model and nothing wider.

### Business impact
- Users / UX: a customer whose message draws an empty classifier reply gets the off-topic refusal;
  an empty reviewer reply gives the fallback answer.
- Business process & revenue: None measurable.
- Technical & data: the guard client's contract (null only for an unavailable model) and both guards.
- Operations & support: the existing "unusable verdict" warning now covers empty replies.
- Compliance & risk: closes the bypass OQ-1 left open under the default `FailOpen = true`.
- Downstream: `docs/CHAT_AGENT_RAG.md` (Failure behaviour), the `GuardOptions.FailOpen` doc comment.
- Cost of delay: a customer can open the guard on demand until this ships.

### Assumptions & constraints
- Assumption: a conformant guard deployment does not return empty content for the classification
  and review prompts — confirm with ops from the warning rate.
- Constraint: a failed or timed-out call keeps following `FailOpen` (OQ-1).

### Available options
- **A — An empty reply is unusable:** only a failed or timed-out call follows `FailOpen`; an empty or
  whitespace reply from a successful call blocks the question or rejects the draft. Pros: closes the
  bypass and matches OQ-1's intent. Cons: a completion the provider returns empty, such as a
  content-filtered one, now refuses instead of allowing.
- **B — Keep OQ-1 as written:** an empty reply counts as no reply. Pros: no change. Cons: the bypass
  stays.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value | High: closes the bypass | Low: bypass open |
| User experience | Medium: refusals on empty replies, assumed rare | High: no refusals |
| Risk / compliance (lower is better) | Low: only an unreachable model is let through | High: a customer can ask for the empty reply |

Same for all: Technical feasibility (High), Development effort (Low), Operational impact (Low).

**Trade-off:** B wins on user experience; A wins on value and risk. Risk decides it, because a
customer can produce the empty reply on demand.

### PO recommendation & rationale
**Recommend A.** It finishes what OQ-1 set out to do: only an unreachable model is let through, and
nothing a customer can make the model write. Trade-off accepted: empty completions now refuse.

### Risks & dependencies
- Content-filtered completions now refuse — mitigation: they concern unsafe content, where a refusal
  is the right outcome.
- Depends on OQ-1 (decided, B); this block narrows its "empty" case.

### Stakeholder decision / confirmation
- **Decides:** security lead · **Question:** Treat an empty reply from a successful guard call as unusable, blocking the question or rejecting the draft whatever `FailOpen` says? · **Needed by:** before the SEC-CHAT-001 review fixes merge (2026-12-05)
- **Authority:** the user is the repo owner of this solo project and gave a blanket decision; the lead raises these security calls for explicit confirmation in the final report.
- **Until then:** nothing.

### Information gaps
- None.
