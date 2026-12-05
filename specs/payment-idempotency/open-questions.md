# Open questions — Idempotent payments

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — How does Payments.API get durable state to recognise a repeated payment command?

**Owner:** Dang Phan · **Outcome:** needs-decision · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — own PostgreSQL database with a payments table keyed by checkout)

**Traced to:** AC-7, AC-8, AC-9, AC-14

### Problem statement
Payments.API must remember which checkouts it has charged, durably and across replicas, so a
repeated `CreatePaymentCommand` never charges again. Today it remembers nothing, which blocks the
backlog's step 4 ("a unique constraint on `CorrelationId`/`OrderId`; a repeat returns the earlier
result").

### Background & business context
- Fact: Payments.API has no database; `payments-api` references only RabbitMQ
  (`src/Mango.AppHost/AppHost.cs:136`), and the handler keeps no state
  (`src/Services/Payments.API/Features/ProcessPayment.cs:65-68`).
- Fact: every other service with state has its own PostgreSQL database in the AppHost
  (`src/Mango.AppHost/AppHost.cs:36-43`; database-per-service in
  `docs/infrastructure/database-schema.md`), and shared infrastructure for a transactional outbox
  and a processed-message store exists (`src/Shared/Mango.Infrastructure/Outbox/`,
  `ProcessedMessages/`, `Behaviors/IdentifiedBehavior.cs`).
- Fact: `IdentifiedBehavior` de-duplicates on the message `Id` and answers a duplicate with the
  command's default result, not the earlier one
  (`src/Shared/Mango.Infrastructure/Behaviors/IdentifiedBehavior.cs:46`); commands queued before
  REL-SAGA-001 carried random ids (`specs/saga-idempotency/spec.md`, Problem).
- Goal: one charge per checkout (backlog step 4), with the earlier result returned on a repeat.

### Business impact
- Users / UX: none visible; shoppers stop being exposed to double charges.
- Business process & revenue: removes a double-charge path, and the refunds and chargebacks that
  would follow it.
- Technical & data: Payments.API becomes a stateful service with a schema and migrations.
- Operations & support: one more database to back up and migrate; payment outcomes become
  queryable for support.
- Compliance & risk: payment records must hold no card data (SEC-PCI-001).
- Downstream: `src/Mango.AppHost/AppHost.cs`, `docker-compose*.yml`, `docs/ARCHITECTURE.md`,
  `docs/infrastructure/database-schema.md`, `docs/CHECKOUT_SAGA.md`, OQ-2 (the outbox needs this
  database).
- Cost of delay: the backlog's P1 step 4 stays open; every relay retry or dead-letter replay can
  charge again.

### Assumptions & constraints
- Assumption: the dev and deployment environments can host one more PostgreSQL database on the
  existing server — confirm with the repo owner.
- Constraint: new databases and tables are allowed on the shared dev volume; no column may be added
  to an existing table unless nullable or defaulted (lead's brief, 2026-12-05).
- Constraint: Vertical Slice, `DbContext` in handlers, no repository layer (`AGENTS.md`).

### Available options
- **A — Own PostgreSQL database with a payments table keyed by checkout:** `paymentdb` in the
  AppHost; a `payments` row per checkout, unique on `correlation_id` and `order_id`, inserted before
  the charge; it records the outcome, so a repeat returns it. Pros: the same pattern as every other
  service; catches a repeat under any message `Id`; transactional with the outbox (OQ-2). Cons: a new
  database and migration.
- **B — Own database with the shared processed-message store only:** `IdentifiedBehavior` keyed on
  the message `Id`. Pros: reuses existing code unchanged. Cons: misses a re-publish under a new `Id`
  (pre-REL-SAGA-001 messages, a manual re-publish); a duplicate gets the default `false`, not the
  earlier result; no unique key per order or correlation as the backlog asks.
- **C — Distributed cache (Redis) idempotency keys:** Pros: no schema. Cons: new infrastructure and
  package; keys expire, which reopens double charges; not transactional with an outbox.
- **D — Stay stateless and rely on the provider's idempotency key:** Pros: no change. Cons: the
  simulation has no provider, so it still charges twice; no record of outcomes.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Business value | High: one charge per checkout under any message id, earlier result returned | Medium: misses re-publishes under a new id | Medium: protection lapses when keys expire | Low: the simulation still charges twice |
| Technical feasibility | High: shared outbox and EF patterns exist | High: code exists unchanged | Medium: new client, no transaction with the outbox | High: nothing to build |
| Operational impact (lower is better) | Medium: one more database and migration | Medium: one more database and migration | High: a new Redis to run | Low: none |
| Development effort (lower is better) | Medium: table, handler, migration | Low: wiring only | Medium: new infrastructure | Low: none |
| Risk / compliance (lower is better) | Low: unique constraint enforces it in the database | Medium: depends on stable message ids | High: expiry and cache loss | High: double charges remain |

Same for all: User experience (none visible).

**Trade-off:** A wins on business value and risk; B and D win on effort; D on operations. Business
value decides it: the backlog's goal is one charge per checkout under any delivery path, which only
A guarantees in the database.

### PO recommendation & rationale
**Recommend A.** It is the only option that enforces "one charge per checkout" in the database and
returns the earlier result, and it follows the pattern every other service already uses. Trade-off
accepted: one more database and migration to operate.

### Risks & dependencies
- Commands charged by the previous build have no row, so their redelivery after the deploy charges
  once more — mitigation: drain `payments.queue` before deploying (documented in
  `docs/CHECKOUT_SAGA.md`).
- Concurrent copies racing on PostgreSQL are not covered by an automated test here — mitigation:
  TEST-INT-001 follow-ups.

### Stakeholder decision / confirmation
- **Decides:** Tech lead with the security lead for SEC-PCI-001 (repo owner) · **Question:** Does
  Payments.API get its own PostgreSQL database with a payments table keyed by checkout (A)? ·
  **Needed by:** before REL-PAY-001 Step 2
- **Until then:** the spec, acceptance criteria and the claim-race tests that do not depend on the
  storage choice.

### Information gaps
- None.

## OQ-2 — Are Payments' result events published through the transactional outbox?

**Owner:** Dang Phan · **Outcome:** recommended · **Depends on:** OQ-1 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — transactional outbox)

**Traced to:** AC-10, AC-11, AC-14

### Problem statement
Once Payments records each payment, its result (`PaymentSucceededEvent` / `PaymentFailedEvent`)
can either commit with the record through the outbox or be published directly by the handler. The
choice decides whether the saga can lose or double a payment result.

### Background & business context
- Fact: the handler publishes directly with `IEventBus.PublishAsync`, bounded to 60 s
  (`src/Services/Payments.API/Features/ProcessPayment.cs:50-79`); a throw dead-letters the command
  (`src/EventBus.RabbitMQ/RabbitMQEventBus.cs:392`).
- Fact: every other saga hop writes its message to the outbox in the business transaction and a
  relay publishes it at least once (`docs/EVENT_BUS.md` → Transactional outbox;
  `docs/CHECKOUT_SAGA.md` → Reliable Publishing). The backend rule forbids `PublishAsync` from a
  handler in a service with a database (`.claude/rules/backend.md` → Events).
- Goal: the saga hears every payment result, and a result is never sent without its record.

### Business impact
- Users / UX: a lost result leaves the checkout hanging in `StockReserved` with stock held.
- Business process & revenue: a result sent without a committed record allows a second charge.
- Technical & data: Payments gains `outbox_messages` and a relay.
- Operations & support: unsent results become visible as outbox rows (`docs/EVENT_BUS.md` →
  Operating it).
- Compliance & risk: None.
- Downstream: `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`; OQ-4 depends on this.
- Cost of delay: Step 2 cannot pick a publishing path.

### Assumptions & constraints
- Constraint: OQ-1 A gives Payments a database, which the outbox needs.
- Constraint: event contracts stay unchanged (spec Scope → Out).

### Available options
- **A — Transactional outbox:** the result is enqueued before the save that records the outcome;
  both commit together; the relay publishes and retries until the broker confirms. Pros: no result
  without a record and no record without a result; same as every other hop; the consumer no longer
  waits up to 60 s on a publish. Cons: a relay per service; delivery a moment after the commit.
- **B — Direct publish after the commit:** save the record, then publish; a repeat re-publishes the
  stored result to recover a lost publish. Pros: no outbox table. Cons: a crash or failed publish
  after the commit loses the result until a redelivery happens; breaks the backend rule; keeps the
  60 s publish inside the consumer.
- **C — Direct publish before the commit (today's order):** Pros: smallest change. Cons: a result
  can go out for a payment whose record then fails to commit, and the redelivery charges again.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: every result delivered, none without a record | Medium: a lost publish waits for a redelivery | Low: allows a second charge |
| Technical feasibility | High: shared outbox exists | High | High |
| Operational impact (lower is better) | Low: standard outbox operations | Medium: lost results need a manual replay | Medium: same as B |
| Development effort (lower is better) | Low: register and enqueue | Low | Low |
| Risk / compliance (lower is better) | Low: atomic | Medium: gap between commit and publish | High: result before commit |

Same for all: User experience (none visible).

**Trade-off:** A wins on business value, operations and risk; B and C only save an outbox table.
Risk decides it: a payment result must commit atomically with its record.

### PO recommendation & rationale
**Recommend A.** The outbox makes the result and the payment record one commit and guarantees
delivery, as on every other hop of the saga. Trade-off accepted: a relay in Payments.API.

### Risks & dependencies
- Depends on OQ-1 (a database in Payments.API).
- A result row that ends `Failed` after `OutboxOptions.MaxAttempts` waits for an operator —
  mitigation: the existing outbox runbook (`docs/EVENT_BUS.md` → Operating it).

### Stakeholder decision / confirmation
- **Decides:** Tech lead (repo owner) · **Question:** Are Payments' result events written to the
  transactional outbox (A)? · **Needed by:** before REL-PAY-001 Step 2
- **Until then:** the payment record and the claim (OQ-1).

### Information gaps
- None.

## OQ-3 — What does a repeat do when its amount or order differs from the recorded payment?

**Owner:** Dang Phan · **Outcome:** needs-decision · **Depends on:** OQ-1 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — reject the repeat to the dead-letter queue)

**Traced to:** AC-12

### Problem statement
A payment command for a checkout that already has a payment, but with a different amount or order
(or the same order under another correlation), cannot be a plain redelivery. Payments must decide
whether to treat it as a repeat, reject it, report a failure or charge the difference.

### Background & business context
- Fact: the orchestrator builds one `CreatePaymentCommand` per saga from the stored checkout and
  the relay re-sends the identical row (`docs/CHECKOUT_SAGA.md` → Command ids;
  `src/Services/Mango.Orchestrators/Sagas/SagaCommandId.cs:16`), so a legitimate repeat always
  carries the same details.
- Fact: a `PaymentFailedEvent` on a saga still in `StockReserved` releases the stock and cancels
  the order (`docs/CHECKOUT_SAGA.md` → State guards); the first result may still sit in the outbox
  when a repeat arrives.
- Fact: payment providers reject an idempotency key reused with different parameters rather than
  apply it (for example Stripe's idempotent requests); a thrown exception dead-letters a Payments
  message to `payments.queue.dlx` (`src/EventBus.RabbitMQ/RabbitMQEventBus.cs:392`).
- Goal: never charge twice, and surface anything that looks like a bug or a forged message.

### Business impact
- Users / UX: none for a legitimate checkout.
- Business process & revenue: touches what is charged, and whether a difference is charged or
  refunded.
- Technical & data: the recorded payment must stay unchanged.
- Operations & support: a rejected message is something an operator must look at.
- Compliance & risk: a mismatched amount on a payment key is an integrity or fraud signal.
- Downstream: `docs/CHECKOUT_SAGA.md` (dead-letter guidance); sibling BUG-COUPON-001 declines
  business-invalid first commands with `PaymentFailedEvent`, which this option must not copy for
  repeats.
- Cost of delay: the handler cannot finish its repeat path.

### Assumptions & constraints
- Assumption: a mismatch only arises from a bug or a message not sent by the orchestrator, never in
  normal operation — confirm with the repo owner.
- Constraint: a repeat never charges again (backlog step 4).

### Available options
- **A — Treat it as a repeat:** return the recorded result, log a warning, send nothing. Pros: no
  operator work. Cons: hides an integrity problem in a log line.
- **B — Reject it to the dead-letter queue:** `DataVerificationException`; nothing charged, nothing
  written, the recorded payment and its result stand. Pros: matches provider semantics; the anomaly
  is visible in `payments.queue.dlx`; a same-correlation repeat's saga already has (or will get)
  the first result. Cons: an operator must triage each one; a second saga for the same order gets
  no result (see Risks).
- **C — Publish `PaymentFailedEvent`:** Pros: the saga hears something. Cons: it can overtake the
  first result in the outbox and make the saga compensate (release stock, cancel the order) for an
  order that was charged.
- **D — Charge or refund the difference:** Pros: honours the new amount. Cons: needs refunds and
  partial charges, which do not exist; it changes what the shopper pays without a checkout.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Business value | Medium: safe but silent | High: safe and visible | Low: can cancel a paid order | Low: unasked price changes |
| Technical feasibility | High | High: the existing exception path | High | Low: no refunds exist |
| Operational impact (lower is better) | Low: none | Medium: triage per message, expected to be rare | Medium: paid orders to reconcile | High: refunds to reconcile |
| Development effort (lower is better) | Low | Low | Low | High |
| Risk / compliance (lower is better) | Medium: anomalies go unnoticed | Low: no payment changes, alert raised; a second saga for the same order is stranded (rare) | High: wrong compensation | High: charges without consent |

Same for all: User experience (none for a legitimate checkout).

**Trade-off:** A wins on operations; B on business value and risk; C and D lose on risk. Risk
decides it: on a payment path an unexplained mismatch must be visible and must change nothing.

### PO recommendation & rationale
**Recommend B.** A mismatched repeat changes no payment and lands where operators already look,
consistent with how payment providers treat a reused key; a `PaymentFailedEvent` instead (C) would
cancel an order already paid under the first checkout. Trade-off accepted: each such message needs a
manual look, which should be rare, and a second saga for the same order is left to the sweeper or
an operator (see Risks).

### Risks & dependencies
- Depends on OQ-1 (the recorded payment to compare with).
- Replaying the rejected message from the dead-letter queue rejects it again — mitigation:
  `docs/CHECKOUT_SAGA.md` says to investigate, not replay.
- A command for the same `OrderId` under a different `CorrelationId` (a second saga, C2) is
  dead-lettered, so C2 gets no payment result and stays `StockReserved`, holding its stock —
  mitigation: REL-SAGA-002's timeout sweeper (not merged yet) or manual clean-up by an operator.
  Unlikely in practice: Orders.API creates a new `OrderId` for every saga. Publishing a
  `PaymentFailedEvent` for C2 instead would cancel the order paid under the first saga.

### Stakeholder decision / confirmation
- **Decides:** PO with the payments owner (repo owner) · **Question:** Is a repeat with different
  payment details rejected to the dead-letter queue, leaving the first payment unchanged (B)? ·
  **Needed by:** before REL-PAY-001 Step 2
- **Until then:** the exact-repeat path (OQ-4) and the claim.

### Information gaps
- None.

## OQ-4 — Does an exact repeat send the earlier result event again?

**Owner:** Dang Phan · **Outcome:** recommended · **Depends on:** OQ-2 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — return the earlier result and send nothing)

**Traced to:** AC-13

### Problem statement
The goal allows a repeat to "return or re-publish the earlier result". With the outbox (OQ-2 A),
Payments must decide whether an exact repeat sends the result event again or only returns it.

### Background & business context
- Fact: an outbox row is relayed until the broker confirms it, then kept for
  `OutboxOptions.PublishedRetention` (1 day) and pruned
  (`src/Shared/Mango.Infrastructure/Outbox/OutboxOptions.cs:39`); `EnqueueAsync` skips a stored id
  and inserts it again once pruned (`docs/EVENT_BUS.md` → Transactional outbox).
- Fact: the orchestrator made the same choice for its own replays: a replayed step enqueues nothing,
  because re-enqueueing is a no-op while the row exists and re-sends an already-confirmed command
  once it is pruned (`docs/CHECKOUT_SAGA.md` → State guards; `.agent/memory/domains/checkout-saga.md`).
- Fact: the orchestrator ignores a payment result for a saga already past `StockReserved`
  (`docs/CHECKOUT_SAGA.md` → State guards).

### Business impact
- Users / UX: None.
- Business process & revenue: None; no option charges again.
- Technical & data: whether a repeat writes an outbox row.
- Operations & support: re-sent results are extra messages to read in logs.
- Compliance & risk: None.
- Downstream: `docs/CHECKOUT_SAGA.md` → Payments.
- Cost of delay: the repeat path in Step 2.

### Assumptions & constraints
- Constraint: OQ-2 A — the first result commits with the payment and is relayed at least once.

### Available options
- **A — Return the earlier result, send nothing:** Pros: simplest; matches the orchestrator; no
  extra messages. Cons: a result lost after the broker confirmed it (outside Payments) is recovered
  from the orchestrator's dead-letter queue, not by a repeat.
- **B — Re-enqueue the earlier result under the same `Id`:** Pros: a repeat after pruning re-sends
  the result. Cons: a no-op while the row exists; after pruning it re-sends a confirmed result that
  the saga ignores.
- **C — Publish the earlier result directly on every repeat:** Pros: always re-sends. Cons:
  bypasses the outbox (OQ-2) and the backend rule.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: one result per payment | Medium: extra re-sends with no effect | Low: breaks the outbox guarantee |
| Operational impact (lower is better) | Low: no extra messages | Medium: duplicate results in logs | Medium: same as B, outside the outbox |
| Risk / compliance (lower is better) | Low | Low | Medium: a publish outside the transaction |

Same for all: Technical feasibility (High), Development effort (Low), User experience (none).

**Trade-off:** A wins on business value, operations and risk; B only helps after pruning, when the
saga ignores the result anyway. Business value decides it: one result per payment is enough.

### PO recommendation & rationale
**Recommend A.** The outbox already delivers the first result at least once, so a repeat only
needs to return it, as the orchestrator does for its replays. Trade-off accepted: a result lost
downstream is recovered from the orchestrator's dead-letter queue.

### Risks & dependencies
- Depends on OQ-2 (results through the outbox).

### Stakeholder decision / confirmation
- **Decides:** Tech lead (repo owner) · **Question:** Does an exact repeat return the earlier
  result without sending it again (A)? · **Needed by:** before REL-PAY-001 Step 2
- **Until then:** nothing that depends on the repeat's side effects.

### Information gaps
- None.
