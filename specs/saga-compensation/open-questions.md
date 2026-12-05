# Open questions — Saga compensation, timeouts and consumer health

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — When a checkout saga fails, should ShoppingCart restore the cart from a `CheckoutFailedEvent`, or should checkout soft-delete the cart until the saga completes?

**Owner:** PO (Dang Phan) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — restore the cart from a `CheckoutFailedEvent`)

**Traced to:** AC-6, AC-7, AC-8, AC-9, AC-10

### Problem statement
Checkout deletes the cart before the saga knows whether the order will go through, so a failed
checkout leaves the customer with nothing to retry. We must pick how the cart survives a failure;
the restore scope item and its acceptance criteria wait on it.

### Background & business context
- Fact: checkout removes the cart and writes `CartCheckedOutEvent` in one save (`ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:113-116`).
- Fact: the saga stores the whole `CartCheckedOutEvent` (user, coupon, cart lines) as `ContextData` (`Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs`, `StartAsync`).
- Fact: one cart per user, enforced by the unique index `ix_cart_headers_user_id` that every cart query relies on (`ShoppingCart.API/Data/ShoppingCartDbContext.cs`, `Features/Carts/UpsertCart.cs`).
- Fact: `CartStatusTypes.Open/Closed` exist as constants but no column stores a cart status (`ShoppingCart.API/Enums/CartStatusTypes.cs`).
- Fact: ShoppingCart consumes only the CDC stream and has no processed-message store (`ShoppingCart.API/Program.cs`).
- Goal: a failed checkout never costs the customer their cart.

### Business impact
- Users / UX: every failed checkout today empties the cart; the customer must find and add every item again.
- Business process & revenue: abandoned retries after stock or payment failures.
- Technical & data: either a new event, subscription and processed-message table, or a cart status column plus changes to every cart query and the one-cart index.
- Operations & support: support cannot rebuild a cart for a customer today.
- Compliance & risk: None: neither design carries card data (the saga context holds a token only).
- Downstream: ShoppingCart.API, Mango.Orchestrators, `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`.
- Cost of delay: every failed checkout keeps losing its cart.

### Assumptions & constraints
- Constraint: new columns must be nullable or have a database default; the dev database is shared across branches (lead brief, 2026-12-05).
- Constraint: new messages go through the outbox with deterministic ids (REL-OUTBOX-001, REL-SAGA-001).
- Assumption: the customer wants the same items and coupon back; prices are re-read from the catalogue at the next checkout anyway — confirm with PO.

### Available options
- **A — Restore from `CheckoutFailedEvent`:** the saga publishes the event on every failure; ShoppingCart rebuilds the cart from it. Pros: checkout is unchanged; cart queries and the unique index are untouched; the event can serve other consumers (e.g. an email). Cons: a new subscription and processed-message table; the cart comes back asynchronously; the restored cart is a new row.
- **B — Soft-delete until the saga ends:** checkout marks the cart closed; a failure reopens it, a completion deletes it. Pros: the very same row comes back. Cons: needs a status column and a completion event as well; every cart query and the one-cart unique index must ignore closed carts (a partial index; code on the shared database without the filter still sees the closed cart as the user's); a customer cannot open a new cart while a checkout runs unless the index changes.
- **C — Leave it:** the customer rebuilds the cart. Pros: no work. Cons: the bug stays.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: no failed checkout loses its cart | High: same | Low: the loss stays |
| User experience | High: cart back within seconds; shopping is never blocked | Medium: exact row back, but no new cart while a checkout runs | Low: rebuild by hand |
| Technical feasibility | High: outbox, `IdentifiedBehavior` and processed messages already exist | Medium: touches every cart query and the unique index | High: nothing to build |
| Operational impact (lower is better) | Low: one queue binding, one new table | Medium: an index change on a shared, live table | Low: nothing changes |
| Development effort (lower is better) | Medium: event, consumer slice, migration | High: column, index, queries, a second event | Low: nothing to build |
| Risk / compliance (lower is better) | Low: additive only | High: a cart-index change that branches without the filter misread | Low: no technical change, though the customer harm stays |

**Trade-off:** A wins on user experience, effort and risk; B wins only on returning the identical
row; C wins only on effort. Risk decides it: B changes the one-cart index that every cart read and
the shared dev database depend on.

### PO recommendation & rationale
**Recommend A.** It gives every failed checkout its cart back without touching how carts are read,
and it builds on the outbox and processed-message patterns the services already use. Trade-off
accepted: the cart reappears asynchronously and as a new cart row.

### Risks & dependencies
- A restore racing the customer's first add-to-cart hits the one-cart index and is dead-lettered — mitigation: the restore is idempotent, so a replay from the dead-letter queue completes it; documented.
- What happens when the customer already has a new cart — held in OQ-7.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Restore the cart from a `CheckoutFailedEvent` (A)? · **Needed by:** before Step 2
- **Until then:** completion confirmation, the sweeper and consumer health, which no answer changes.

### Information gaps
- None.

## OQ-2 — How long may a saga wait in a middle state before it times out, and how often does the sweeper look?

**Owner:** PO (Dang Phan) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — 15-minute timeout, 1-minute sweep, configurable)

**Traced to:** AC-12

### Problem statement
The sweeper needs a timeout after which a waiting saga counts as stuck, and a sweep interval. Too
short times out sagas that are only slow; too long holds stock and carts hostage.

### Background & business context
- Fact: a healthy saga completes in seconds; the e2e suite allows 90 s for a whole checkout (`tests/e2e/tests/checkout-health.spec.ts`).
- Fact: the outbox retries a publish for about an hour (`MaxAttempts` 20, `RetryMaxDelay` 5 min) before marking it `Failed`, and retries an unroutable publish every 5 minutes for ever (`Mango.Infrastructure/Outbox/OutboxOptions.cs`, `docs/EVENT_BUS.md`).
- Fact: a payment that lands after its saga timed out charges a cancelled order, and Payments.API has no refund (`docs/CHECKOUT_SAGA.md` → Payments; OQ-3).
- Goal: free stuck stock and carts quickly without timing out sagas that are merely delayed.

### Business impact
- Users / UX: how long a customer waits for a stuck checkout's cart to come back.
- Business process & revenue: how long stuck stock is unsellable.
- Technical & data: three settings; one indexed-by-status query per sweep.
- Operations & support: shorter timeouts mean more late replies and manual refunds during outages.
- Compliance & risk: None.
- Downstream: `docs/CHECKOUT_SAGA.md`, orchestrator configuration.
- Cost of delay: the sweeper cannot ship without a default.

### Assumptions & constraints
- Assumption: an Orders, Products or Payments outage rarely lasts longer than 15 minutes — confirm with operations.
- Constraint: the values must be configurable per environment (repo convention: options bound from `appsettings.json`, validated at start-up, like `Outbox`).

### Available options
- **A — 5 minutes, sweep every 30 s:** carts and stock come back fast. Cons: a routine restart of a service can time out live sagas, and some get charged after cancellation.
- **B — 15 minutes, sweep every minute, 50 per sweep:** a stuck checkout is released within about 16 minutes. Cons: needs an outage over 15 minutes to time out a live saga.
- **C — 60 minutes, sweep every 5 minutes:** matches the outbox's give-up window. Cons: stock and carts held for up to 65 minutes.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: stock back within minutes | High: stock back within ~16 min | Medium: stock held up to ~65 min |
| User experience | High: the cart is back within minutes | Medium: the cart returns after a quarter-hour | Low: an hour without the cart |
| Risk / compliance (lower is better) | High: short outages time out live sagas; late charges | Medium: only outages over 15 min | Low: only outages over an hour time out a live saga |
| Operational impact (lower is better) | High: manual refunds after routine restarts | Low: refunds only after long outages | Low: refunds only after hour-long outages |

Same for all: technical feasibility (High: configuration only), development effort (Low).

**Trade-off:** A wins on speed, C on safety against late replies, B balances both. The late-charge
risk rules out A; the hour-long cart and stock hold rules out C.

### PO recommendation & rationale
**Recommend B.** Fifteen minutes is far beyond a normal checkout yet short enough that a stuck one
frees its stock and cart the same session; a one-minute sweep adds at most a minute. Trade-off
accepted: an outage longer than 15 minutes can time out sagas that would have finished.

### Risks & dependencies
- Outages over the timeout produce late replies — mitigation: OQ-3's late-reply handling, logged for an operator.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** 15-minute timeout, 1-minute sweep, 50 per sweep, all configurable (B)? · **Needed by:** before Step 2
- **Until then:** the sweeper's code and tests, which take the values from options.

### Information gaps
- None.

## OQ-3 — What does the sweeper do with a saga stuck in each state (Started, OrderCreated, StockReserved, CompletingOrder)?

**Owner:** PO (Dang Phan) · **Outcome:** needs-decision · **Depends on:** OQ-1 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — compensate by state, never a paid order; undo late replies)

**Traced to:** AC-13, AC-14, AC-15, AC-16, AC-17, AC-18, AC-19, AC-20, AC-21, AC-22, AC-23, AC-24

### Problem statement
A timed-out saga must give back what it holds, but what it holds depends on where it stopped, and
the step it is waiting for may still complete later. We must decide the action per state; the
sweeper's behaviour waits on it.

### Background & business context
- Fact: the order is created before stock is reserved (`.agent/memory/domains/checkout-saga.md` → Flow).
- Fact: `ReleaseProductStock` is an unconditional increment; Products cannot tell whether it reserved stock for this saga, so releasing stock that was never reserved inflates the stock (`.agent/memory/domains/checkout-saga.md` → Stock concurrency).
- Fact: Orders and Products drop a command whose id they have processed, and the processed-message table is never pruned (`Mango.Infrastructure/Behaviors/IdentifiedBehavior.cs`, `ProcessedMessages/`).
- Fact: Orders assigns the order id; the saga learns it only from `OrderCreatedEvent` (`Orders.API/Features/Orders/CreateOrder.cs`).
- Fact: Payments.API publishes its result directly (no outbox) and has no refund operation (`docs/CHECKOUT_SAGA.md` → Payments).
- Goal: free stuck stock and carts without inflating stock or cancelling an order that was paid.

### Business impact
- Users / UX: a stuck checkout returns the cart (OQ-1) instead of hanging; a paid order is never cancelled by a timer.
- Business process & revenue: stuck stock becomes sellable; a payment landing after a timeout needs a manual refund.
- Technical & data: per-state compensation and handling of late replies in the orchestrator.
- Operations & support: paid-but-unconfirmed sagas and late payments reach an operator through Error logs.
- Compliance & risk: refunds — a customer charged for a cancelled order must be refunded.
- Downstream: Mango.Orchestrators, `docs/CHECKOUT_SAGA.md`, finance/support (manual refunds).
- Cost of delay: stuck sagas keep holding stock and carts.

### Assumptions & constraints
- Assumption: finance accepts manual refunds for the rare payment that lands after a timeout until Payments gets a refund operation — confirm with finance.
- Constraint: compensation goes through the outbox with deterministic ids and the saga's state guards (REL-SAGA-001).

### Available options
- **A — Compensate by state, undo late replies:** `Started` → fail and restore the cart; `OrderCreated` → cancel the order and restore the cart, release only if a late `StockReservedEvent` proves a reservation; `StockReserved` → release, cancel, restore; `CompletingOrder` (paid) → no compensation, report to an operator. A late `OrderCreatedEvent` cancels its order, a late `StockReservedEvent` releases, a late `PaymentSucceededEvent` is reported for a refund. Pros: no inflated stock, no cancelled paid orders. Cons: the most logic; late payments need a human.
- **B — Uniform full compensation:** release, cancel and restore in every state. Pros: simplest. Cons: releases stock never reserved (inflates it, risks overselling); cancels paid orders.
- **C — Escalate only:** log and flag stuck sagas, never compensate automatically. Pros: never wrong. Cons: stock and carts stay held until an operator acts; the bug stays for operators.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: frees stock and carts correctly | Medium: frees them but corrupts stock | Low: nothing freed automatically |
| User experience | High: carts back, paid orders kept | Low: paid orders cancelled | Low: carts held until someone acts |
| Operational impact (lower is better) | Low: only paid-but-unconfirmed sagas and late payments | High: refunds and stock audits | High: every stuck saga by hand |
| Development effort (lower is better) | High: per-state logic and late replies | Low: one compensation for every state | Low: a log line and a flag |
| Risk / compliance (lower is better) | Medium: a late payment after a timeout needs a manual refund | High: overselling and refunds for cancelled paid orders | Low: no wrong action, but stuck stock |

Same for all: technical feasibility (High: the guards and deterministic ids already exist).

**Trade-off:** B wins on effort but corrupts stock and cancels paid orders; C wins on never acting
wrongly but leaves the problem; A costs the most code. Stock integrity and paid orders decide it.

### PO recommendation & rationale
**Recommend A.** It frees exactly what each state holds, never invents stock and never cancels a
paid order, and it turns the remaining edge cases into explicit operator work. Trade-off accepted:
more orchestrator logic, and manual refunds for payments that land after a timeout.

### Risks & dependencies
- Depends on OQ-1: the restore is the "give the cart back" half of every compensation.
- A payment processed after its saga timed out charges a cancelled order — mitigation: Error log naming the saga and order; a refund command is a follow-up (with REL-PAY-001's Payments work).
- A saga stuck in `CompletingOrder` stays in progress — mitigation: Error log, repeated once per timeout until someone finishes it.

### Stakeholder decision / confirmation
- **Decides:** PO, with finance for the refund handling · **Question:** Adopt the per-state table (A), accepting manual refunds for payments that land after a timeout? · **Needed by:** before Step 2
- **Until then:** the sweeper loop, options and the stuck-saga query, which every option needs.

### Information gaps
- None.

## OQ-4 — When a service's RabbitMQ consumer cannot start, should the service crash or report unhealthy?

**Owner:** tech lead (Dang Phan) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — report unhealthy through a health check, keep serving)

**Traced to:** AC-25, AC-26, AC-27, AC-28

### Problem statement
Today a consumer whose setup fails only logs, and the service looks healthy while it ignores its
queue. We must decide whether that failure stops the process or fails its health check.

### Background & business context
- Fact: the setup runs via `Task.Factory.StartNew(async …)` and its catch only logs (`EventBus.RabbitMQ/RabbitMQEventBus.cs:218`, `:310`).
- Fact: the connection wait inside it retries for ever, so awaiting the whole setup in `StartAsync` would hold host start-up (no HTTP, no `/health`) until the broker answers (same method, `MaxRetryAttempts = int.MaxValue`).
- Fact: ServiceDefaults maps `/health` (every check) and `/alive` (checks tagged `live`) (`Mango.ServiceDefaults/Extensions.cs`).
- Fact: the services that consume also serve HTTP (ShoppingCart's cart API, the orchestrator's checkout-health endpoint) (`Program.cs` of each).
- Goal: a dead consumer is visible to whoever watches the service, without needless outages.

### Business impact
- Users / UX: with a crash, the HTTP API of that service goes down too.
- Business process & revenue: a silent dead consumer stalls checkouts until someone reads the logs.
- Technical & data: a health check in the shared event bus, or a fail-fast path in its start-up.
- Operations & support: health dashboards and probes show the failure.
- Compliance & risk: None.
- Downstream: every service using `AddRabbitMQEventBus`, `docs/EVENT_BUS.md`.
- Cost of delay: dead consumers stay invisible.

### Assumptions & constraints
- Assumption: setup failures after the connection opens (access refused, a queue declared with other arguments) are configuration errors, not transient — confirm with the tech lead.
- Constraint: use the existing health-check wiring in ServiceDefaults (backlog).

### Available options
- **A — Crash:** stop the application when the setup fails. Pros: impossible to miss. Cons: takes the service's HTTP API down; a supervisor restart loops on a configuration error; the Aspire host does not restart it.
- **B — Report unhealthy:** a `rabbitmq-consumer` health check on `/health` (not on `/alive`): Healthy while consuming, Degraded while starting, Unhealthy on failure or a closed channel. Pros: visible, HTTP keeps working. Cons: needs someone watching health.
- **C — Unhealthy and retry the setup in the background:** B plus a retry loop. Pros: heals a transient fault. Cons: retries a deterministic failure for ever; more code in a shared hotspot.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Medium: visible, but the HTTP API goes down with it | High: visible, HTTP stays up | High: visible and may heal |
| Operational impact (lower is better) | Medium: restart loops on a configuration error | Low: one health check to watch | Low: heals transient faults on its own |
| Development effort (lower is better) | Low: throw from start-up | Low: a state and a health check | Medium: a retry loop on top of B |
| Risk / compliance (lower is better) | Medium: a start-up hiccup becomes an outage | Low: nothing is hidden or taken down | Medium: a loop hides a permanent error |

Same for all: technical feasibility (High), user experience is covered by business value.

**Trade-off:** A wins on simplicity, C on self-healing; B wins on keeping HTTP up at low risk. The
realistic post-connection failures are configuration errors, which decides against C's retries and
A's outage.

### PO recommendation & rationale
**Recommend B.** The failure becomes visible where operators already look, without taking down the
service's HTTP side; liveness stays up so nothing restart-loops on a configuration error. Trade-off
accepted: someone has to watch readiness.

### Risks & dependencies
- The AppHost does not probe `/health` yet — mitigation: documented; `WithHttpHealthCheck` is a follow-up.

### Stakeholder decision / confirmation
- **Decides:** tech lead · **Question:** Report a failed consumer as unhealthy on `/health` and keep serving (B)? · **Needed by:** before Step 2
- **Until then:** replacing the fire-and-forget task with an observed one, which every option needs.

### Information gaps
- None.

## OQ-5 — Is follow-up 6 (control characters accepted at checkout) in scope for this ticket?

**Owner:** PO (Dang Phan) · **Outcome:** recommended · **Depends on:** OQ-3 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — out of scope; the Started timeout is the safety net)

**Traced to:** AC-24 (the `Started` timeout is the safety net); no validator AC: descoped to its own follow-up

### Problem statement
A checkout whose name or phone holds a control character passes validation, breaks the Orders
insert and strands the saga in `Started`. We must decide whether this ticket also rejects such input
at checkout.

### Background & business context
- Fact: follow-up 6 — `CheckoutRequestValidator` accepts control characters; a NUL fails the Orders insert and the saga stays `Started` (`docs/audits/2026-12-05-security-tech-debt-backlog.md`, follow-ups, row 6).
- Fact: the validator only checks emptiness and the e-mail format (`ShoppingCart.API/Features/Carts/Checkout/CheckoutRequestValidator.cs`).
- Fact: with OQ-3, such a saga times out in `Started` and the cart is restored.
- Goal: no checkout strands a saga; the customer learns quickly what went wrong.

### Business impact
- Users / UX: today the rare customer gets a 200, then a cart back after the timeout and no reason.
- Business process & revenue: negligible volume.
- Technical & data: a validator rule and its messages, in the checkout slice that BUG-COUPON-001 also edits.
- Operations & support: None once the sweeper exists.
- Compliance & risk: input hygiene (SEC-PCI-001 follow-up).
- Downstream: ShoppingCart.API checkout slice; the SPA shows the 400.
- Cost of delay: low: the sweeper releases the saga.

### Assumptions & constraints
- Constraint: keep changes in hotspot files small; the checkout slice is shared with BUG-COUPON-001 (lead brief).

### Available options
- **A — In scope:** reject control characters in names, phone and e-mail with a 400. Pros: immediate feedback. Cons: scope growth in a shared hotspot; new user-facing rule.
- **B — Out of scope:** keep follow-up 6 as its own ticket; the sweeper covers the stuck saga meanwhile. Pros: focused change, no extra conflict with siblings. Cons: the rare customer waits for the timeout.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| User experience | High: a 400 at once | Low: a late, unexplained cart restore for that rare customer |
| Development effort (lower is better) | Low: one validator rule and its messages | Low: none |
| Risk / compliance (lower is better) | Medium: a new rule in a slice a sibling branch edits | Low: no change to the shared slice |

Same for all: business value (Medium), technical feasibility (High), operational impact (Low).

**Trade-off:** A wins on user experience; B wins on risk and focus. Scope decides it: this ticket's
done-when is compensation, timeouts and health, and the sweeper already removes the harm.

### PO recommendation & rationale
**Recommend B.** The sweeper turns follow-up 6 from a stuck saga into a delayed restore, so the
input rule can ship on its own without crowding this ticket or the shared checkout slice.
Trade-off accepted: that rare customer waits for the timeout.

### Risks & dependencies
- Depends on OQ-3: the `Started` timeout is the safety net.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Leave follow-up 6 to its own ticket (B)? · **Needed by:** before Step 2
- **Until then:** nothing.

### Information gaps
- None.

## OQ-6 — How should the checkout-health dashboard count checkouts that timed out?

**Owner:** PO (Dang Phan) · **Outcome:** recommended · **Depends on:** OQ-3 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — a "Timed out" failure bucket)

**Traced to:** AC-29, AC-30, AC-31

### Problem statement
`TimedOut` is a new final status. The admin dashboard must count it somewhere, or its tiles stop
adding up; we must decide where.

### Background & business context
- Fact: the dashboard tiles are Checkouts, Completed (`paymentSucceeded`), In progress and Failed (the sum of the failure buckets) (`src/UI/mango-ui/src/pages/AdminCheckoutHealthPage/AdminCheckoutHealthPage.tsx`).
- Fact: a status not mapped in `GetCheckoutHealth` counts only as checked out (`.agent/memory/domains/checkout-saga.md` → Read side).
- Fact: the failure buckets are stock reservation, payment and unknown step (legacy `Failed`) (`Mango.Orchestrators/Dtos/CheckoutHealthDto.cs`).
- Fact: the e2e suite asserts the DTO's exact keys (`tests/e2e/tests/checkout-health.spec.ts`).
- Goal: admins see timeouts as their own signal and the tiles stay consistent.

### Business impact
- Users / UX: admins only.
- Business process & revenue: timeouts point at outages or dead-lettered commands.
- Technical & data: DTO field, SPA row, EN/VI strings, e2e key list.
- Operations & support: a visible timeout count.
- Compliance & risk: None.
- Downstream: Mango.Orchestrators, mango-ui, `tests/e2e`, `specs/checkout-health-dashboard/`.
- Cost of delay: tiles stop adding up once a saga times out.

### Assumptions & constraints
- Assumption: admins do not need, on the dashboard, the step a timed-out checkout stopped at (the logs have it) — confirm with PO.

### Available options
- **A — A "Timed out" bucket:** a `failedByTimeout` count, shown as its own failure row and in the Failed tile; a timed-out checkout counts as checked out in the funnel. Pros: a clear signal. Cons: a DTO, SPA and e2e change.
- **B — Fold into existing buckets by stuck state:** needs the stuck state stored (a column or three statuses); `Started` has no matching bucket. Pros: funnel exact. Cons: hides that the cause was a timeout; more schema.
- **C — Leave it unmapped:** Pros: no work. Cons: tiles no longer add up.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: timeouts visible on their own | Medium: cause hidden | Low: numbers inconsistent |
| User experience | High: a clearly labelled row | Medium: "unknown step" mislabels | Low: the tiles do not add up |
| Development effort (lower is better) | Medium: DTO, SPA, strings, e2e | High: schema plus mapping | Low: nothing to build |
| Risk / compliance (lower is better) | Low: an additive field | Medium: a schema change on a shared database | Medium: misleading dashboard |

Same for all: technical feasibility (High).

**Trade-off:** A wins on value and clarity, B on funnel precision, C on effort. Clarity decides: a
timeout says "something is stuck" and should stand out.

### PO recommendation & rationale
**Recommend A.** A separate timeout count is the operator's signal that a service or message is
stuck, and it keeps Checkouts = Completed + In progress + Failed. Trade-off accepted: a timed-out
checkout counts only as checked out in the steps chart.

### Risks & dependencies
- Depends on OQ-3: `TimedOut` exists only if the sweeper fails sagas to it.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Show a separate "Timed out" failure bucket (A)? · **Needed by:** before Step 2
- **Until then:** the in-progress mapping of `CompletingOrder`.

### Information gaps
- None.

## OQ-7 — When a cart is restored and the customer already has a new cart, what happens to the two?

**Owner:** PO (Dang Phan) · **Outcome:** recommended · **Depends on:** OQ-1 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — merge into the current cart)

**Traced to:** AC-11

### Problem statement
A restore can arrive after the customer has started a new cart, and a user has exactly one cart. We
must decide whether the restored items merge into it, replace it, or are dropped.

### Background & business context
- Fact: one cart per user (`ix_cart_headers_user_id`, `ShoppingCart.API/Data/ShoppingCartDbContext.cs`).
- Fact: a cart line holds at most 100 items (`UpsertCart.MaxLineQuantity`).
- Fact: a restore arrives seconds after a failure, or up to the timeout (15 minutes, OQ-2) after checkout.
- Fact: a cart has one coupon, re-verified at checkout (`CheckoutHandler.cs`, coupon check).
- Goal: the customer loses neither the failed cart nor what they added since.

### Business impact
- Users / UX: what the customer sees in the cart after a failed checkout.
- Business process & revenue: lost items mean lost sales.
- Technical & data: merge logic in the restore slice.
- Operations & support: None.
- Compliance & risk: None.
- Downstream: ShoppingCart.API, `docs/CHECKOUT_SAGA.md`.
- Cost of delay: the restore slice cannot be finished.

### Assumptions & constraints
- Assumption: combined quantities are less surprising than lost items — confirm with PO.

### Available options
- **A — Merge:** add restored quantities to matching lines (capped at 100), add missing products, keep the current coupon or take the restored one if the cart has none. Pros: nothing lost. Cons: quantities may combine.
- **B — Replace:** the restored cart replaces the current one. Pros: exact failed cart. Cons: silently drops what was added since.
- **C — Skip:** keep the current cart, drop the restore. Pros: no surprise. Cons: the failed cart is lost.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: nothing lost | Medium: newer items lost | Low: failed cart lost |
| User experience | High: may combine quantities | Low: silent loss | Low: silent loss |
| Risk / compliance (lower is better) | Low: nothing is lost | Medium: data loss | Medium: data loss |

Same for all: technical feasibility (High), development effort (Low to Medium).

**Trade-off:** A wins on value and experience; B and C each lose data silently. Avoiding silent loss
decides it.

### PO recommendation & rationale
**Recommend A.** Merging never loses an item the customer chose, and the 100-item cap keeps the
cart within its usual rules. Trade-off accepted: quantities can combine.

### Risks & dependencies
- Depends on OQ-1.

### Stakeholder decision / confirmation
- **Decides:** PO · **Question:** Merge a restored cart into the customer's current one (A)? · **Needed by:** before Step 2
- **Until then:** restoring into an empty cart.

### Information gaps
- None.

## OQ-8 — After an orchestrator restart or a broker outage, when replies (or the saga's own commands) may still be queued, when may the sweeper time sagas out?

**Owner:** PO (Dang Phan) · **Outcome:** needs-decision · **Depends on:** OQ-3 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — sweep only after a whole timeout of unbroken consuming, and delete the saga's unsent command with the compensation)

**Traced to:** AC-32, AC-33, AC-34, AC-35, AC-36

### Problem statement
OQ-3 decided what a timeout does per state, assuming a saga past the timeout is stuck. The code
review showed two cases where it is only delayed: replies queued while the orchestrator was down,
and the saga's own commands still waiting in the outbox during a broker outage. Timing those sagas
out cancels orders that then get paid. We must decide when the sweeper may act.

### Background & business context
- Fact: the sweeper's first sweep ran at start-up, in parallel with the consumer start-up, and needs only Postgres (code review C1, scenarios A and B; `Sagas/SagaTimeoutSweeper.cs` before this change).
- Fact: replies wait in the orchestrator's durable queue while it is down (`docs/EVENT_BUS.md` → Subscribing flow).
- Fact: the outbox relay publishes oldest first (`OrderBy(m => m.CreatedAt)`, `Mango.Infrastructure/Outbox/OutboxProcessor.cs`), so a Pending `create-payment` row goes out before the compensation rows written later.
- Fact: outbox rows carry a concurrency stamp that every relay claim changes (`OutboxMessage.ConcurrencyStamp`, `IsConcurrencyToken()`).
- Fact: Payments.API has no refund operation (OQ-3).
- Goal: do not compensate sagas whose replies, or own commands, are only held up by an orchestrator restart or a broker outage. Not covered: a downstream service (e.g. Payments) down for longer than the timeout still answers late, after the compensation (a follow-up: Payments rejecting stale payment commands).

### Business impact
- Users / UX: without a guard, a restart or an outage longer than the timeout turns paid checkouts into cancelled orders with restored carts, inviting a second purchase.
- Business process & revenue: refunds by hand, up to 50 per minute, after every such incident.
- Technical & data: the event bus exposes how long its consumer has consumed; the timeout reads and may delete the saga's own outbox row.
- Operations & support: no compensation for one timeout after each start; fewer incident clean-ups.
- Compliance & risk: refunds.
- Downstream: Mango.Orchestrators, EventBus.RabbitMQ, `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`.
- Cost of delay: every deploy or broker blip longer than 15 minutes risks bulk cancellations of paid orders.

### Assumptions & constraints
- Assumption: once the consumer has consumed without a break for a whole timeout, the replies queued during a restart or an outage have arrived — confirm with the tech lead (a backlog larger than a timeout's worth would break it).
- Constraint: no new column on the shared dev database (lead brief).

### Available options
- **A — Gate and discard:** the sweeper runs only after the consumer has consumed for a whole timeout without a break; a timeout deletes the saga's awaited command in the same save when it is Pending or Failed, and skips the saga while a relay is publishing it. Pros: covers restart and broker outage; a never-sent payment can never charge. Cons: no compensation for one timeout after each start; more code in the event bus and the repository.
- **B — Longer timeout only:** e.g. 60 minutes. Pros: no code. Cons: still wrong for any outage longer than the timeout; carts held an hour (rejected in OQ-2).
- **C — Manual pause:** a setting to disable the sweeper during incidents. Pros: simple. Cons: relies on someone remembering; nobody pauses for a routine restart.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: no bulk cancellations of paid orders | Low: only shifts the threshold | Medium: works when someone acts |
| Operational impact (lower is better) | Low: automatic | Medium: longer cart and stock holds | High: a manual step per incident |
| Development effort (lower is better) | Medium: a consumer status in the event bus and an outbox lookup in the repository | Low: configuration only | Low: one setting |
| Risk / compliance (lower is better) | Low: neither a restart nor a broker outage triggers a timeout | High: refunds after long outages | Medium: forgotten pauses |

Same for all: technical feasibility (High).

**Trade-off:** B and C are cheaper; A is the only one that holds without a person. Refund risk decides it.

### PO recommendation & rationale
**Recommend A.** The sweeper waits until the system has demonstrably been receiving again for a full
timeout, and a command that never went out is withdrawn with the compensation, so a timeout cannot
race its own payment. Trade-off accepted: after each start nothing is compensated for one timeout.

### Risks & dependencies
- Depends on OQ-3.
- A reply lost after it was sent (Payments' direct publish) still leads to a timeout — mitigation: logged at Error with the correlation id ("payment outcome unknown"); REL-PAY-001 adds Payments' outbox.

### Stakeholder decision / confirmation
- **Decides:** PO, with the tech lead · **Question:** Gate the sweeper on a whole timeout of consuming and discard unsent commands (A)? · **Needed by:** before merge
- **Until then:** nothing; this blocks the sweeper shipping.
- **Confirmations pending:** the tech lead's half of **Decides**, and the Assumption that a whole timeout of consuming drains the replies queued during a restart or an outage (a backlog larger than a timeout's worth would break it).
- **Authority:** the user decided as acting PO under the blanket approval; the lead raises these for explicit confirmation in the final report.

### Information gaps
- None.

## OQ-9 — Should a cart be restored from a checkout that failed long ago, when the customer may have moved on or bought again?

**Owner:** PO (Dang Phan) · **Outcome:** needs-decision · **Depends on:** OQ-7 · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — no restore for a checkout more than 1 hour old, from the checkout time carried in the event)

**Traced to:** AC-39

### Problem statement
OQ-7 merges a restored cart into the customer's current one. A saga that times out long after the
checkout (after an outage, or an old one swept on first deploy) would put old items back into a
cart the customer has since rebuilt or bought from, and they could buy twice. We must decide when a
restore is too late.

### Background & business context
- Fact: a failure restores within seconds, a timeout about 15 minutes after checkout, more after an outage (OQ-2, OQ-8).
- Fact: ShoppingCart deletes the cart at checkout and cart rows carry no timestamps (`ShoppingCart.API/Entities/CartHeader.cs`), so it cannot see whether the customer checked out again since.
- Fact: the saga's context is the `CartCheckedOutEvent`, whose `CreationDate` is the checkout time (`EventBus/Events/IntegrationEvent.cs`).
- Goal: give back carts that are still wanted, never resurrect stale ones.

### Business impact
- Users / UX: stale items reappearing in a live cart; a possible double purchase.
- Business process & revenue: double orders, refunds.
- Technical & data: one field on the event contract; a check in the restore slice.
- Operations & support: support can rebuild a skipped cart from the logged correlation id.
- Compliance & risk: None.
- Downstream: Mango.Events, ShoppingCart.API, Mango.Orchestrators, `docs/CHECKOUT_SAGA.md`.
- Cost of delay: the first deploy sweep could restore months-old carts.

### Assumptions & constraints
- Assumption: a customer whose checkout failed more than an hour ago has moved on — confirm with PO.
- Constraint: no new column on the shared dev database; an event-shape change only (lead brief).

### Available options
- **A — Age bound in ShoppingCart:** `CheckoutFailedEvent` carries `CheckedOutAt`; ShoppingCart skips, and logs, a restore older than 1 hour. Pros: ShoppingCart decides it alone; no schema change. Cons: a proxy for "bought again"; after a long outage some wanted carts are not restored.
- **B — Orchestrator checks for a later checkout:** skip when the same user started a later saga. Pros: precise. Cons: needs a saga start time (a new column, or querying the JSON context).
- **C — Always restore:** OQ-7 as is. Pros: no work. Cons: stale carts and double purchases.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: blocks stale restores | High: blocks exactly the restores that follow a later checkout | Low: stale restores continue |
| User experience | Medium: a late, still-wanted cart is not restored after a long outage | High: only restores that would duplicate a purchase are skipped | Low: stale items return |
| Development effort (lower is better) | Low: one event field and a check | High: schema or JSON queries | Low: nothing to build |
| Risk / compliance (lower is better) | Low: an additive event field | Medium: a column on a shared database | Medium: double orders |

Same for all: technical feasibility (High).

**Trade-off:** B is precise but needs schema; C is free but harmful; what ShoppingCart can know
without new state decides it for A.

### PO recommendation & rationale
**Recommend A, with a 1-hour bound.** It covers every normal failure and timeout, stops old sagas
from resurrecting carts, and needs only the checkout time in the event. Trade-off accepted: after
an outage of more than about half an hour, some carts are not restored (logged for support).

### Risks & dependencies
- Depends on OQ-7.

### Stakeholder decision / confirmation
- **Decides:** PO, with the ShoppingCart owner (the event contract it consumes changes) · **Question:** Skip restores of checkouts more than 1 hour old (A)? · **Needed by:** before merge
- **Until then:** nothing.
- **Confirmations pending:** the PO's confirmation of the 1-hour bound and its Assumption, and the ShoppingCart owner's acceptance of the new `CheckedOutAt` field.
- **Authority:** the user decided as acting PO under the blanket approval; the lead raises these for explicit confirmation in the final report.

### Information gaps
- None.
