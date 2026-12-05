# Saga compensation, timeouts and consumer health

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-05 (code-review fixes: OQ-8, OQ-9, AC-32 … AC-42)

## Problem
Backlog item 14 (REL-SAGA-002, P2, severity medium) in
`docs/audits/2026-12-05-security-tech-debt-backlog.md`, plus follow-up row 6. Re-confirmed on
`origin/master` at `2237ea0`:

1. **The cart is lost.** `CheckoutHandler` deletes the cart in the same save that writes
   `CartCheckedOutEvent` (`ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:113`). When
   the saga then fails (stock reservation, payment, missing token), the order is cancelled and the
   stock released, but nothing gives the cart back. *Observed:* the customer's cart is empty after a
   failed checkout. *Expected:* the cart holds what they tried to buy.
2. **"Completed" too early.** `OnPaymentSucceededAsync` moves the saga `StockReserved` →
   `Completed` while it only enqueues `CompleteOrderCommand`
   (`Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs:157-176`); Orders.API's `CompleteOrder`
   publishes nothing back. *Observed:* a saga is Completed while its order may still be Processing.
   *Expected:* Completed only once Orders confirms the order is completed.
3. **No timeout.** Every transition waits for a reply. A command that is dead-lettered (a NUL in a
   checkout name breaks the Orders insert, follow-up 6; a zero-total coupon fails Payments'
   validation) or an outbox row that ends `Failed` leaves the saga in `Started`, `OrderCreated` or
   `StockReserved` forever, holding reserved stock. *Expected:* a stuck saga times out and is
   compensated.
4. **Silent consumer failure.** `RabbitMQEventBus.StartAsync` runs the consumer setup through
   `Task.Factory.StartNew(async …)` (`EventBus.RabbitMQ/RabbitMQEventBus.cs:218`); the catch only
   logs (`:310`). *Observed:* a service whose consumer never started still reports Healthy on
   `/health`. *Expected:* the health check fails.

## User & outcome
- **Shopper:** a checkout that fails, for any reason and at any step, gives the cart back and
  never keeps the stock; a checkout counts as completed only when the order really is.
- **Operator / admin:** a checkout stuck behind a lost or dead-lettered message is compensated
  after a bounded time instead of holding stock forever; the checkout-health dashboard shows how
  many timed out; a service whose RabbitMQ consumer could not start fails its health check.

## Scope
### In
- **Events** (`Mango.Events/Orders`): `OrderCompletedEvent(CorrelationId, OrderId)`, published by
  Orders.API through its outbox when it completes an order; `CheckoutFailedEvent` (correlation id,
  cart id, user id, coupon code, cart lines, reason), published by the orchestrator through its
  outbox with the deterministic id `SagaCommandId.For(sagaId, "checkout-failed")`.
- **Orchestrator — completion:** `PaymentSucceededEvent` moves `StockReserved` → `CompletingOrder`
  (new status, appended) and enqueues `CompleteOrderCommand`; `OrderCompletedEvent` moves
  `CompletingOrder` → `Completed`. Both are guarded like every other step (REL-SAGA-001).
- **Orchestrator — failure:** every failure transition (stock reservation failed, payment failed,
  no payment token, timeout) also enqueues `CheckoutFailedEvent`, in the same save as the status
  and the other compensation commands (OQ-1).
- **ShoppingCart — restore (OQ-1, OQ-7):** a `RestoreCart` identified command behind a
  `CheckoutFailedEvent` subscription rebuilds the cart from the event: a new cart when the customer
  has none, otherwise merged into their current one. ShoppingCart gains `IdentifiedBehavior` and a
  `processed_messages` table, so a redelivered event restores once. A checkout more than 1 hour old
  (`CheckoutFailedEvent.CheckedOutAt`) is not restored (OQ-9). A restore that collides with the
  customer's concurrent first add-to-cart merges into the cart that won (savepoint, as `UpsertCart`).
- **Timeout sweeper (OQ-2, OQ-3):** `SagaTimeoutSweeper`, a `BackgroundService` in
  `Mango.Orchestrators`, finds sagas waiting in `Started`, `OrderCreated`, `StockReserved` or
  `CompletingOrder` for longer than `SagaTimeout:Timeout` (default 15 minutes), every
  `SagaTimeout:SweepInterval` (default 1 minute), at most `SagaTimeout:BatchSize` (default 50) per
  sweep, and hands each to `ICheckoutSagaOrchestrator.TimeOutAsync`:

  | Stuck in | Status after | Enqueues |
  |---|---|---|
  | `Started` | `TimedOut` (new, appended) | `CheckoutFailedEvent` |
  | `OrderCreated` | `TimedOut` | `CancelOrderCommand`, `CheckoutFailedEvent` (no release: the reservation may never have happened) |
  | `StockReserved` | `TimedOut` | `ReleaseProductStockCommand`, `CancelOrderCommand`, `CheckoutFailedEvent` |
  | `CompletingOrder` | unchanged | nothing: the payment was taken. Logged at Error for an operator; reported again one timeout later |

  A late reply to a `TimedOut` saga undoes what it brought: a late `OrderCreatedEvent` cancels that
  order, a late `StockReservedEvent` releases the stock (once: nothing when the release is already
  in the outbox), a late `PaymentSucceededEvent` is logged at Error (charged for a cancelled order:
  refund by hand). `TimedOut` joins `CheckoutSagaState.FailedStatuses`, so the cart can check out
  again (migration for the partial index).

  After a restart or an outage (OQ-8): the sweeper runs only once the orchestrator's consumer has
  been consuming without a break for a whole timeout (`IEventBusConsumerStatus.ConsumingSince`);
  and a timeout deletes the saga's awaited command (`create-order`, `reserve-stock`,
  `create-payment`) in the same save when it is not confirmed published (Pending or Failed), and
  leaves the saga for the next sweep while a relay is publishing it. A row that had publish attempts
  may already have reached its consumer: its attempts and last error are logged. A `StockReserved`
  timeout whose payment command was published or attempted is logged at Error ("payment outcome
  unknown").
- **Consumer health (OQ-4):** `RabbitMQEventBus` keeps its consumer setup as an observed task and
  records its outcome; a `rabbitmq-consumer` health check, registered by `AddRabbitMQEventBus` and
  served on the existing `/health` endpoint, reports Healthy while consuming, Degraded while
  starting, Unhealthy when the setup failed or the consumer channel is closed. Startup is not
  blocked and the service is not stopped. A connection lost during the setup (320, 541, a
  library-initiated close, socket, I/O or continuation timeout) is retried after the connection
  wait; any other refusal (403/404/405/406, 503/530/540) is not. "Consuming" means the channel is
  open and the broker has the consumer registered; acks go to the channel that delivered the
  message.
- **Checkout health (OQ-6):** `CompletingOrder` counts as in progress (reached stock reserved);
  `TimedOut` counts as checked out and in a new `failedByTimeout` bucket, shown as "Timed out" on
  the admin page (EN and VI).

### Out
- Follow-up 6 itself (rejecting control characters in `CheckoutRequestValidator`): descoped by
  OQ-5; the `Started` timeout is its safety net.
- Refunds: Payments.API has no refund operation, so a payment that succeeds after its saga timed out
  is logged for an operator, not reversed.
- Payments idempotency (REL-PAY-001) and turning business-invalid saga commands into failure events
  (BUG-COUPON-001): sibling tickets.
- `RabbitMqStreamConsumer` (the CDC stream reader): it keeps its own start-up and logging; health
  reporting for it is a follow-up.
- Wiring `/health` into the AppHost (`WithHttpHealthCheck`): the check is served by the existing
  ServiceDefaults endpoint; no `AppHost.cs` change.
- Postgres-backed automated tests (TEST-INT-001).

## Constraints & assumptions
- **Outbox and idempotency (REL-OUTBOX-001, REL-SAGA-001):** every new message goes through the
  sender's outbox, enqueued before the save that commits the state change. The orchestrator's new
  messages have deterministic ids (`checkout-failed`; compensation reuses `cancel-order` and
  `release-stock`). `OrderCompletedEvent` is written by a handler that `IdentifiedBehavior` runs once
  per order, like Orders' other events. ShoppingCart de-duplicates `RestoreCart` on the event id.
- **Concurrency:** `TimeOutAsync` re-reads the saga on each attempt and acts only while its status is
  still one the sweeper watches and its `UpdatedDate` is older than the sweep's cut-off; a lost race
  (`xmin` or the outbox primary key) retries up to `MaxTransitionAttempts`. So two orchestrator
  instances, or the sweeper and a late reply, compensate at most once.
- **Persistence (shared dev database):** no new column. Orchestrator migration `AddSagaTimeout`
  rebuilds the partial unique index on `cart_id` with `TimedOut` (10) in its filter. ShoppingCart
  migration `AddProcessedMessages` creates the `processed_messages` table. Statuses are stored as
  integers and appended: `CompletingOrder` = 9, `TimedOut` = 10.
- **Configuration:** `SagaTimeout:Timeout` (`00:15:00`), `SagaTimeout:SweepInterval` (`00:01:00`),
  `SagaTimeout:BatchSize` (`50`), validated at start-up.
- **Deploy order:** Orders.API with `OrderCompletedEvent` before, or with, the orchestrator; until
  then sagas wait in `CompletingOrder` and the sweeper reports them. ShoppingCart before, or with,
  the orchestrator; until it binds its queue the outbox keeps `CheckoutFailedEvent` pending. The
  first sweep after deploy compensates every saga already stuck longer than the timeout.
- **Architecture:** Vertical Slice; `Mango.Orchestrators` keeps its saga repository (new
  `FindStuckAsync`); `RestoreCart` uses the `DbContext` directly. No new endpoint.
- **Frontend:** `CheckoutHealthDto` mirror and the failure list on `AdminCheckoutHealthPage`, EN/VI
  strings; strict TypeScript.
- Assumption: a saga's `UpdatedDate` is the time of its last save (`SagaRepository`). A transition
  sets it, and so do a `CompletingOrder` report and a late reply to a `TimedOut` saga, so for a saga
  still in a watched status it is the time it entered that status or was last reported.

## Risks
- **A lost or late payment reply** (Payments publishes directly today; REL-PAY-001 adds an outbox
  on another branch): the `StockReserved` timeout cancels an order whose payment may have gone
  through. Logged at Error with the correlation id ("payment outcome unknown"); a payment that
  arrives later is logged at Error too. No refund operation exists: refund by hand.
- **Stock left reserved after an `OrderCreated` timeout** when Products reserved but its
  `StockReservedEvent` outbox row ended `Failed`: the timeout releases nothing. Remedy: retry
  Products' Failed row; the late event releases the stock. Follow-up: a reservation record in
  Products keyed by correlation id, so a release can be decided there.
- **A saga stuck in `CompletingOrder`** (paid) needs an operator; it is reported at Error once per
  timeout.
- **Dashboard counts can go down:** a running saga that times out leaves "order created" and "stock
  reserved" (it counts as checked out only).
- **A downstream service down longer than the timeout** (e.g. Payments): its queued command is
  processed after the saga was compensated, so the customer can be charged for a cancelled order.
  The sweep gate covers only the orchestrator's own restarts and broker outages. Follow-up: Payments
  rejects a `CreatePaymentCommand` whose `CreationDate` is older than the saga timeout minus a
  margin and replies with `PaymentFailedEvent`.
- **Coupled settings:** `RestoreCart.MaxRestoreAge` (1 hour) must stay above the time a timeout
  restore can take, about 2 × `SagaTimeout:Timeout` after a restart (see the ticket's Decisions).
- Follow-ups (no migration now): a partial index on `(status_id, updated_date)` for
  `FindStuckAsync`; health reporting for `RabbitMqStreamConsumer`; `WithHttpHealthCheck` in the
  AppHost; a refund command in Payments; the stale-payment rejection above.

## Open questions
- [x] OQ-1: When a checkout saga fails, should ShoppingCart restore the cart from a `CheckoutFailedEvent`, or should checkout soft-delete the cart until the saga completes? — owner: PO (Dang Phan)
- [x] OQ-2: How long may a saga wait in a middle state before it times out, and how often does the sweeper look? — owner: PO (Dang Phan)
- [x] OQ-3: What does the sweeper do with a saga stuck in each state (Started, OrderCreated, StockReserved, CompletingOrder)? — owner: PO (Dang Phan)
- [x] OQ-4: When a service's RabbitMQ consumer cannot start, should the service crash or report unhealthy? — owner: tech lead (Dang Phan)
- [x] OQ-5: Is follow-up 6 (control characters accepted at checkout) in scope for this ticket? — owner: PO (Dang Phan)
- [x] OQ-6: How should the checkout-health dashboard count checkouts that timed out? — owner: PO (Dang Phan)
- [x] OQ-7: When a cart is restored and the customer already has a new cart, what happens to the two? — owner: PO (Dang Phan)
- [x] OQ-8: After an orchestrator restart or a broker outage, when replies (or the saga's own commands) may still be queued, when may the sweeper time sagas out? — owner: PO (Dang Phan)
- [x] OQ-9: Should a cart be restored from a checkout that failed long ago, when the customer may have moved on or bought again? — owner: PO (Dang Phan)

## Related
- Ticket: `.agent/tickets/REL-SAGA-002/ticket.md`
- Depends on: [specs/saga-idempotency/](../saga-idempotency/spec.md) (REL-SAGA-001); consistent with
  [specs/checkout-health-dashboard/](../checkout-health-dashboard/spec.md)
- Docs: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md), [docs/EVENT_BUS.md](../../docs/EVENT_BUS.md)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
