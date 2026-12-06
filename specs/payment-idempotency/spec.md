# Idempotent payments

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-05

## Problem
Backlog item 6 (REL-SAGA-001), step 4, in `docs/audits/2026-12-05-security-tech-debt-backlog.md`
(P1, severity high), and its follow-up 1. The saga side shipped (`specs/saga-idempotency/`): the
orchestrator enqueues one `CreatePaymentCommand` per saga, with a deterministic id. Delivery is
still at least once, and Payments.API has no database, so it cannot recognise a repeat.

Repro, read from `origin/master` at `2237ea0`:

1. A checkout reaches `StockReserved`; the orchestrator's outbox relay publishes
   `CreatePaymentCommand`.
2. The same command arrives again: a relay retry after a lost publisher confirm, a relay whose
   claim expired mid-publish, or an operator replaying `payments.queue.dlx`.
3. **Observed:** `ProcessPayment.Handler` runs the simulated charge again (a second
   `Charging order … with idempotency key …` log line) and publishes a second result event with a
   new random `Id`. A real provider call would charge the shopper twice unless the provider
   de-duplicated on the key. The result is also published directly from the handler, so a publish
   that fails after the charge dead-letters the command, and replaying it charges again.
4. **Expected:** one charge per checkout. A repeat for the same checkout returns the earlier result
   and never charges again.

## User & outcome
- **Shopper:** charged at most once per checkout, however often the payment command is delivered.
- **Saga (orchestrator):** receives the payment result at least once, from Payments' outbox relay.
- **Operator:** a duplicate payment command is logged and acknowledged; a command that reuses a
  checkout with different payment details lands in `payments.queue.dlx` for investigation, never as
  a second charge. Every payment outcome is recorded in `paymentdb.payments`.

## Scope
### In
- Payments.API gets its own PostgreSQL database, `paymentdb`, declared in the AppHost beside the
  other databases, migrated on start (EF Core migration `Init`), and set in `docker-compose*.yml`.
- A `payments` table: one row per checkout, with unique indexes on `correlation_id` and `order_id`;
  amount, status, failure reason, creation time.
- `ProcessPayment`: claim the checkout by inserting its payment before charging; record the outcome;
  write the result event to the shared transactional outbox in the same transaction (OQ-2); a repeat
  returns the recorded result and enqueues nothing (OQ-4); a repeat with different details is
  rejected (OQ-3).
- `TxBehavior`, the outbox and its relay registered in Payments.API (Logging → Validation → Tx).
- Unit tests for duplicate delivery, a lost claim race, mismatched repeats, the model and the
  pipeline.
- Docs (`docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`, `docs/ARCHITECTURE.md`,
  `docs/infrastructure/database-schema.md`) and project memory.

### Out
- `ProcessPayment.Validator` and how a business-invalid command is declined (BUG-COUPON-001).
- Saga timeouts, cart restore and consumer health (REL-SAGA-002).
- A real payment provider, refunds and partial charges.
- `IdentifiedBehavior` and a processed-message table in Payments.API: the payment row is the
  idempotency record (OQ-1).
- Postgres-backed race tests (TEST-INT-001; listed as follow-ups in the ticket).
- Any change to the orchestrator, Orders.API, Products.API, the shared outbox or the event
  contracts (`CreatePaymentCommand`, `PaymentSucceededEvent`, `PaymentFailedEvent`).

## Constraints & assumptions
- **Persistence:** a new database and a new table only; no column on any existing table, so master
  and sibling branches still run against the shared dev volume `mango-postgres-data`.
  `payments.amount` is `numeric` without a scale, so the repeat comparison is exact. No card data
  and no payment token are stored (SEC-PCI-001).
- **Idempotency key:** the saga's `CorrelationId` (one per checkout). The message `Id` plays no
  part, so a re-publish under a new `Id` is recognised too. `OrderId` is unique as well: one order is
  charged once.
- **Claim before charge:** the handler inserts the payment as `Pending` before the simulated charge,
  inside `TxBehavior`'s transaction, after a savepoint. On PostgreSQL a concurrent copy's insert
  waits on the unique index until the first copy commits, then fails with 23505; the copy rolls back
  to the savepoint, reads the winner's row and returns its result without charging. Only the two
  payment indexes count as a lost race; any other error propagates.
- **One commit:** the payment's outcome and its result event's outbox row commit together, so a
  `Pending` row is never committed. The result event's `Id` is the payment's `Id`.
- **Charge inside the transaction:** a real provider call there would hold the transaction for its
  duration. A rolled-back attempt runs the charge again, both in-process (`AddPostgresDbContext`
  enables `EnableRetryOnFailure(5)`, so `TxBehavior`'s execution strategy re-runs the handler after
  a transient failure of the outcome save or the commit) and by redelivery. With a real provider,
  "charged once" therefore depends on passing `CorrelationId` as the provider's idempotency key on
  every one of those rollback paths.
- **Repeat (OQ-3, OQ-4):** the same `CorrelationId`, `OrderId` and amount → the recorded result,
  nothing enqueued; any difference → `DataVerificationException`, which dead-letters the command
  with nothing charged or written.
- **Deploy:** a command charged by the previous build has no row, so its redelivery after the
  deploy charges once more; drain `payments.queue` first (documented in `docs/CHECKOUT_SAGA.md`).
- No new endpoint, frontend change, package version or configuration key (`Outbox` settings keep
  their defaults).

## Open questions
- [x] OQ-1: How does Payments.API get durable state to recognise a repeated payment command? — owner: Dang Phan
- [x] OQ-2: Are Payments' result events published through the transactional outbox? — owner: Dang Phan
- [x] OQ-3: What does a repeat do when its amount or order differs from the recorded payment? — owner: Dang Phan
- [x] OQ-4: Does an exact repeat send the earlier result event again? — owner: Dang Phan

## Related
- Ticket: `.agent/tickets/REL-PAY-001/ticket.md`
- Saga side: [specs/saga-idempotency/](../saga-idempotency/spec.md), `.agent/tickets/REL-SAGA-001/ticket.md`
- Docs: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md) → Idempotency → Payments;
  [docs/EVENT_BUS.md](../../docs/EVENT_BUS.md) → Transactional outbox
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
