# Open questions — Validate configuration at startup; pass the cancellation token through

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — Which settings become required at startup, in particular ChatAgent's model settings?

**Owner:** lead (acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, pre-authorised under the user's 2026-12-06 instruction to orchestrate these tickets end to end, 2026-12-06, REFACTOR-CONFIG-001 brief ("decide for yourself … the lead pre-authorises your choice"): adopt the recommendation (B — require what the code cannot work without; ChatAgent's three model settings included)
**Traced to:** AC-1, AC-2, AC-3, AC-5, AC-6, AC-7, AC-8

### Problem statement
"A missing setting stops the service at startup" needs a list of which settings are required. A
setting marked required that some environment does not supply stops that service from starting, so
the list decides what breaks and where.

### Background & business context
- Fact: every consuming service's `appsettings.json` sets `EventBus:DomainName` and
  `EventBus:SubscriptionClientName` (the seven files under `src/Services/*/appsettings.json`).
- Fact: `ServiceUrlsOptions` defaults every URL to `https://<resource name>`
  (`Mango.Core/Options/ServiceUrlsOptions.cs:11-16`); the AppHost sets `ServiceUrls__IdentityApp` to
  an endpoint (`Mango.AppHost/AppHost.cs`).
- Fact: `AIAgent:ApiKey`, `ApiUrl` and `ModelId` are `""` in `ChatAgent.App/appsettings.json`;
  docker-compose sets none. A blank `ModelId` makes Semantic Kernel 1.78 throw
  `ArgumentException (Parameter 'deploymentName')` during registration (verified with a scratch
  program), so ChatAgent does not start without it today. A blank `ApiUrl` or `ApiKey` fails only
  when the Azure OpenAI client is first built (`IServiceCollectionExtensions.cs:191-205`).
- Fact: on the dev machine ChatAgent's user secrets set all three; `ApiUrl` is an absolute `https`
  URL whose host does not resolve, and chat answers with its fallback (lead's brief).
- Fact: both identity providers' `appsettings.json` set every seed-user field;
  `OpenIdentity.App/appsettings.json` sets both OpenIddict client secrets.
- Goal: fail fast with a clear message without stopping a service that works today.

### Business impact
- Users / UX: None while the dev stack supplies every value.
- Business process & revenue: None.
- Technical & data: which annotations each options type carries.
- Operations & support: a misconfigured deployment stops at startup with the key named, instead of
  failing on the first request or message.
- Compliance & risk: None; messages name keys, never values.
- Downstream: `docs/CHAT_AGENT_RAG.md` (configuration), `docs/EVENT_BUS.md`, the README's setup notes.
- Cost of delay: the implementation cannot pick its annotations.

### Assumptions & constraints
- Assumption: no environment relies on ChatAgent starting with a blank `ApiUrl` or `ApiKey` while
  `ModelId` is set — confirm with the lead's e2e on the dev stack.
- Constraint: no reachability or DNS check; validation stays offline (lead's brief).

### Available options
- **A — Presence only where code throws today:** require `ModelId` (already required in effect),
  the event-bus names, and the seed-user fields; leave `ApiUrl`/`ApiKey` and URL formats unchecked.
  Pros: smallest change. Cons: a malformed URL or a blank key still fails on first use.
- **B — Require what the code cannot work without:** A, plus `ApiUrl` (absolute `http`/`https`) and
  `ApiKey`, every `ServiceUrls` entry as an absolute `http`/`https` URL, positive event-bus and stream
  tuning, and the OpenIddict client secrets and URIs. Pros: every setting whose absence or malformed
  value breaks the service fails at startup. Cons: OpenIddict's secrets become required at every
  start, not only on first seeding.
- **C — Make chat optional:** B for everything else, but let ChatAgent start with blank model
  settings and disable chat. Pros: ChatAgent starts on a fresh clone. Cons: new product behaviour
  (chat off) that this refactor was not asked for.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Medium: half the late failures remain | High: all known late failures move to startup | High: same as B, plus a fresh clone starts ChatAgent |
| Risk / compliance (lower is better) | Low: nothing new is required | Low: every required value is supplied by the dev stack | Medium: changes what ChatAgent does when unconfigured |
| Development effort (lower is better) | Low | Low | Medium: a chat-disabled mode through the agent and its guards |

Same for all: Technical feasibility (High), User experience (unchanged on the dev stack).

**Trade-off:** A wins on effort; C wins on fresh-clone convenience; B wins on value without new
product behaviour, which decides it because the ticket is a refactor.

### PO recommendation & rationale
**Recommend B.** It turns every known late configuration failure into a startup failure that names
the key, and the dev stack already supplies every value it requires. Trade-off accepted: OpenIddict's
client secrets are checked at every start, and a fresh clone still needs ChatAgent's user secrets.

### Risks & dependencies
- An environment this ticket cannot see lacks a value — mitigation: the lead's e2e (AC-20); the
  message names the key.

### Stakeholder decision / confirmation
- **Decides:** lead (acting PO, pre-authorised by the user) · **Question:** Adopt B? · **Needed by:** before Step 2
- **Until then:** nothing.

### Information gaps
- None.

## OQ-2 — How far does "the token is passed through every async path" reach: HTTP route handlers and outbound HTTP calls too?

**Owner:** lead (acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, under the user's 2026-12-06 instruction to orchestrate these tickets end to end, 2026-12-06, plan-approval message: B, not the recommended A — "HTTP routes are in scope … have every minimal-API route take the request's `CancellationToken` and pass it to the mediator and to any direct async call. Outbound Refit calls in `src/Services` and `src/Shared` should take the caller's token too … use `CancellationToken.None` where that's the safe choice" for writes that a cancel could leave half-done outside their transaction. The `GlobalExceptionHandler` concern below turned out moot: ASP.NET Core's exception-handler middleware already answers an aborted request with 499 without calling it (checked on .NET 11).
**Traced to:** AC-14, AC-16, AC-17, AC-18, AC-19, AC-21, AC-22, AC-23, AC-24

### Problem statement
The backlog's evidence names the event bus and the EF calls; its "done when" says "every async
path". We need the boundary, because Minimal API routes and outbound HTTP calls are async paths too.

### Background & business context
- Fact: the backlog lists `IEventBus.PublishAsync` / `IIntegrationEventHandler.HandleAsync` and
  "EF calls without a token: about 17 in ChatAgent, plus `DeleteProduct.cs` and `GetProductById.cs`"
  (section 21).
- Fact: no business route binds a `CancellationToken` (`Products.API/Routes/ProductEndpoints.cs:20-62`
  and peers), and `GlobalExceptionHandler` has no case for `OperationCanceledException`, so binding
  `RequestAborted` would log a client disconnect as a 500 error.
- Fact: ChatAgent's chat route already passes its token down to the model call
  (`ChatAgent.App/Routes/ChatRoute.cs:61`).

### Business impact
- Users / UX: None either way.
- Business process & revenue: None.
- Technical & data: A touches the event bus, handlers, the orchestrator and EF calls; B also touches
  about 30 route lambdas, the exception handler, and the Refit interfaces.
- Operations & support: B changes the logged status of client disconnects.
- Compliance & risk: None.
- Downstream: a follow-up ticket for B's extra part.
- Cost of delay: Step 2 cannot be scoped.

### Assumptions & constraints
- Constraint: keep changes minimal; no new patterns unasked (`AGENTS.md`).

### Available options
- **A — Event bus and EF:** the consumer's token flows through every handler to the mediator, the
  orchestrator, the repositories, the outbox and EF; every EF call takes a token. Routes and outbound
  HTTP are recorded as a follow-up.
- **B — Everything:** A, plus `RequestAborted` in every route, a 499-style quiet path in
  `GlobalExceptionHandler`, and tokens on every Refit/HttpClient call.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value | High: covers the backlog's evidence, and shutdown now stops handlers | High: also stops work for disconnected clients |
| Risk / compliance (lower is better) | Low: no HTTP behaviour change | Medium: changes error handling and logs for every API |
| Development effort (lower is better) | Medium | High |

Same for all: Technical feasibility (High), User experience (unchanged).

**Trade-off:** B wins on completeness; A wins on risk and effort. Risk decides it: B changes HTTP
error behaviour across every API, which deserves its own spec.

### PO recommendation & rationale
**Recommend A.** It delivers what the backlog evidenced and what shutdown needs, without changing
HTTP behaviour. Trade-off accepted: HTTP routes keep passing `default` until the follow-up.

### Risks & dependencies
- Reviewers read "every async path" literally — mitigation: the spec's Out list names the follow-up.

### Stakeholder decision / confirmation
- **Decides:** lead (acting PO, pre-authorised by the user) · **Question:** Adopt A and record B as a follow-up? · **Needed by:** before Step 2
- **Until then:** nothing.

### Information gaps
- None.

## OQ-3 — What happens to a message whose handler is cancelled because the service is stopping?

**Owner:** lead (acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, pre-authorised under the user's 2026-12-06 instruction to orchestrate these tickets end to end, 2026-12-06, REFACTOR-CONFIG-001 brief: adopt the recommendation (A — leave it for redelivery)
**Traced to:** AC-15

### Problem statement
Once handlers receive the consumer's stopping token, a shutdown cancels the handler mid-way. Both
consumers today treat any exception as a failure: the classic consumer dead-letters the message, and
the stream consumer dead-letters the record and advances past it. That would turn every restart into
dead-lettered messages.

### Background & business context
- Fact: `RabbitMQEventBus.OnMessageReceived` dead-letters on any exception
  (`EventBus.RabbitMQ/RabbitMQEventBus.cs:557-567`).
- Fact: `RabbitMqStreamConsumer` dead-letters and acks after its retries, then counts the record as
  processed, which can checkpoint its offset (`RabbitMqStreamConsumer.cs:301-322`).
- Fact: commands are idempotent on redelivery (`IdentifiedBehavior`, the outbox's stored-id check,
  the saga's state guards; CDC handlers fence on the source LSN) — `docs/EVENT_BUS.md`,
  `docs/CHECKOUT_SAGA.md`.

### Business impact
- Users / UX: None.
- Business process & revenue: a dead-lettered checkout command strands a saga until its timeout.
- Technical & data: the consumers' catch blocks.
- Operations & support: no dead-letter noise from deployments.
- Compliance & risk: None.
- Downstream: `docs/EVENT_BUS.md`.
- Cost of delay: the token change cannot ship without it.

### Assumptions & constraints
- Constraint: an unacknowledged message is redelivered when its channel closes (RabbitMQ semantics).

### Available options
- **A — Leave it for redelivery:** on `OperationCanceledException` while stopping, neither ack nor
  dead-letter (queue), neither dead-letter nor count (stream). The broker redelivers it; the stream is
  re-read from the last checkpoint.
- **B — Don't cancel handlers:** pass a token that never fires. Pros: no catch changes. Cons: the
  token is hollow and the backlog's goal is not met.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Business value | High: shutdown stops work and loses nothing | Low: nothing changes |
| Risk / compliance (lower is better) | Low: relies on idempotency that already exists | Low |
| Development effort (lower is better) | Low | Low |

Same for all: Technical feasibility (High), User experience (unchanged).

**Trade-off:** B wins on nothing that matters here; A delivers the goal at the same effort.

### PO recommendation & rationale
**Recommend A.** A stopping service stops promptly and its in-flight message is handled again on the
next start, which the existing idempotency makes safe. Trade-off accepted: a handler interrupted at
shutdown runs again.

### Risks & dependencies
- A non-idempotent handler would repeat work — mitigation: every subscribed handler is idempotent
  today (Facts above); `docs/EVENT_BUS.md` states the rule.

### Stakeholder decision / confirmation
- **Decides:** lead (acting PO, pre-authorised by the user) · **Question:** Adopt A? · **Needed by:** before Step 2
- **Until then:** nothing.

### Information gaps
- None.

## OQ-4 — Rename the misspelt migration `AddIdempotanceConsumer`?

**Owner:** lead (acting PO) · **Outcome:** answered · **Depends on:** none · **Status:** decided — the lead, pre-authorised under the user's 2026-12-06 instruction to orchestrate these tickets end to end, 2026-12-06, REFACTOR-CONFIG-001 brief ("never change the ID of a migration that existing databases have already applied"): keep it as it is
**Traced to:** no AC: nothing changes

### Problem statement
Orders.API's migration `20260209085353_AddIdempotanceConsumer` is misspelt; renaming it could make
existing databases re-run it.

### Background & business context
- Fact: EF Core records the migration id string in `__EFMigrationsHistory`; a changed id is treated
  as a new, unapplied migration (EF Core migrations design).
- Fact: the id is `20260209085353_AddIdempotanceConsumer`
  (`Orders.API/Data/Migrations/20260209085353_AddIdempotanceConsumer.Designer.cs`), applied on every
  existing Orders database.
- Fact: the brief forbids changing an applied migration's id.

### Business impact
One misspelt file name stays; no database is touched.

### Assumptions & constraints
None.

### Available options
Not needed: the facts settle it.

### Evaluation matrix
Not needed: the facts settle it.

### PO recommendation & rationale
**Keep the id, class and file name.** Renaming only the class or file while keeping the id would
leave a name that no longer matches its id, which is worse than the typo.

### Risks & dependencies
None.

### Stakeholder decision / confirmation
- **Decides:** lead (confirms) · **Question:** Keep the migration as it is?

### Information gaps
None.
