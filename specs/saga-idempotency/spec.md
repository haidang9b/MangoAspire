# Idempotent checkout saga

**Status:** in-review
**Owner:** Dang Phan
**Last updated:** 2026-12-05 (review follow-ups)

> Written after implementation, from the ticket's Plan, Decisions and verification evidence, once
> the branch was merged with master's transactional outbox (REL-OUTBOX-001); the acceptance
> criteria record the behaviour as built.

## Problem
Backlog item 6 in `docs/audits/2026-12-05-security-tech-debt-backlog.md` (P1, severity high). The
checkout saga in `Mango.Orchestrators` assumed every message arrives exactly once and in order.
RabbitMQ delivers at least once, and a shopper can submit checkout twice. Before this change:

- every `CartCheckedOutEvent` delivery started a new saga with a new id, so a redelivery or a
  double submit created two orders, two stock reservations and two charges;
- every later step overwrote the saga's status without looking at it, so a redelivered event (for
  example `PaymentFailedEvent`) ran its step again;
- each command got a random message id, so the consumers' processed-message check (Orders.API,
  Products.API) never recognised a re-sent command;
- typing `throw-fake-exception` into any checkout field made `RabbitMQEventBus` throw for that
  message, so the checkout was dead-lettered.

Master's outbox (REL-OUTBOX-001, merged first) already commits each step's status and commands
together. Without deterministic ids and status guards it could not stop a redelivered
`OrderCreatedEvent` or `StockReservedEvent` from reserving stock or charging a second time; this
change closes that window.

## User & outcome
- **Shopper:** one checkout gives one order, one stock reservation and one charge per saga from the
  orchestrator (one `CreatePaymentCommand`), however often the broker redelivers a saga event or the
  checkout button is pressed. Payments.API itself does not de-duplicate yet (see Out).
- **Operator:** a redelivered, late or out-of-order saga event is logged and acknowledged with no
  side effect, and the dead-letter queue no longer fills with checkouts that contain a magic string.

## Scope
### In
- `Mango.Orchestrators`: the saga records the id of the event that started it; unique indexes on
  that id and on the cart for running or completed sagas; a status guard on every step; an `xmin`
  concurrency token with up to 3 attempts per transition; deterministic (RFC 4122 version 5)
  command ids from the saga's `CorrelationId` and a fixed step name.
- Composition with the outbox: commands are enqueued before the save that commits the new status;
  a replayed step enqueues nothing; a refused start or a lost race discards the commands it
  enqueued; a same-step race that collides on the outbox primary key counts as a lost race.
- One Orchestrator migration, `20261204172753_AddSagaIdempotency`.
- Payments.API logs the `CorrelationId` as the idempotency key a real provider call would pass.
- Removing the `throw-fake-exception` hook from `RabbitMQEventBus`.

### Out
- A processed-message store in Payments.API (it has no database): a re-delivered
  `CreatePaymentCommand` still charges again in the simulation. Follow-up.
- Postgres-backed automated tests (Testcontainers belongs to TEST-INT-001); the Postgres behaviour
  was checked by hand on a scratch database.
- Recovering sagas whose commands were lost by code from before the outbox (manual, see
  `docs/CHECKOUT_SAGA.md` → Before deploying).
- Any change to Orders.API, Products.API or the outbox itself.

## Constraints & assumptions
- **Persistence:** `checkout_saga_states` gains `source_event_id uuid NULL` (no backfill), a unique
  index `ix_checkout_saga_states_source_event_id`, and a partial unique index
  `ix_checkout_saga_states_cart_id WHERE status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL`,
  so rows from before the change never stop the index from building. `xmin` is a system column, so
  the migration adds no column for it.
- **Migration order:** `20261204172753_AddSagaIdempotency` sorts before master's
  `20261204181504_AddOutbox` although it merges after it. It keeps its timestamp: the branch was
  pushed, and the AppHost's Postgres is persistent, so a database may already have applied it. EF
  Core applies a pending migration that sorts before an applied one. Deploy with `MigrateAsync`
  (the orchestrator runs it on start) or `dotnet ef migrations script --idempotent`, never a delta
  script from `AddOutbox`: that one is empty and skips `AddSagaIdempotency`.
- **Outbox:** the orchestrator's commands and the saga state share the scoped `SagaDbContext`, so
  one `SaveChangesAsync` writes both. The outbox relay delivers each committed command at least
  once; consumers de-duplicate on the command id (`IdentifiedBehavior`, inside the transaction).
- **Architecture:** `Mango.Orchestrators` keeps its sanctioned saga repository; Postgres-specific
  error handling stays in it. It treats a unique violation as a lost race only on the constraints
  named in the EF model: `pk_outbox_messages` when saving a step, the saga's two unique indexes when
  starting a saga. Any other unique violation propagates.
- No new endpoint, no frontend change, no new configuration.

## Open questions
- [ ] Should Payments.API get a database and a processed-message store, so a re-delivered
  `CreatePaymentCommand` is not charged twice? — owner: Dang Phan
- [ ] Should a saga step stuck behind an outbox row that ended `Failed` be retried automatically
  (REL-SAGA-002 timeouts) instead of by hand? — owner: Dang Phan

## Related
- Ticket: `.agent/tickets/REL-SAGA-001/ticket.md`
- Docs: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md) → Idempotency, Reliable Publishing;
  [docs/EVENT_BUS.md](../../docs/EVENT_BUS.md) → Transactional outbox
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
