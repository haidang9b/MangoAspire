---
id: REL-SAGA-002
kind: bug
status: in_progress
priority: normal
createdUtc: 2026-12-05T06:22:20Z
updatedUtc: 2026-12-05T06:22:20Z
completedUtc: null
tags: [checkout-saga, compensation, timeout, rabbitmq, health-checks, reliability]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REL-SAGA-002 — Saga compensation, timeouts and consumer health

## Plan
*Approved by the user before Step 2 starts.* Approved under the user's blanket instruction in the
lead session (2026-12-05: "make sure all OQ are answered by skill, auto approved … auto choice").

### Requirement
Spec: `specs/saga-compensation/` — the failure, the acceptance criteria for the fix and the test plan live there.

Backlog source: `docs/audits/2026-12-05-security-tech-debt-backlog.md`, section "14. REL-SAGA-002"
(P2, severity medium, depends on REL-SAGA-001), plus follow-up row 6.

**Description (backlog)**
1. **The cart is lost.** Checkout deletes the cart straight away and never restores it if the saga
   fails, so the customer loses the cart.
2. **"Completed" too early.** The saga is marked Completed before the order's completion is
   confirmed.
3. **No timeout.** A saga stuck in a middle state, such as the zero-total coupon case, stays there
   forever.
4. **Silent consumer failure.** A RabbitMQ consumer is started fire-and-forget, so if its setup
   fails it only logs and the service still looks healthy.

**Evidence (backlog, re-confirmed on `origin/master` at `2237ea0`)**
- `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:113`: `dbContext.CartHeaders.Remove(cartHeader)`
  in the same save as the outbox event; nothing ever recreates the cart.
- `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs:157-176`: `OnPaymentSucceededAsync`
  moves `StockReserved` → `Completed` while it enqueues `CompleteOrderCommand`. Orders.API's
  `CompleteOrder` handler publishes nothing back.
- The only `BackgroundService`s are ChatAgent's and the outbox relay; there is no saga sweeper.
- `EventBus.RabbitMQ/RabbitMQEventBus.cs:215-316` (`StartNew` at 218, the catch at 308-311): `StartAsync` runs the consumer setup through
  `Task.Factory.StartNew(async …)` (the returned `Task<Task>` is dropped) and its catch only logs.
  `Mango.ServiceDefaults` registers only the `self` liveness check plus Aspire's broker connection
  check.

**What we do (backlog)**
1. A saga timeout sweeper: a `BackgroundService` that compensates sagas left in a non-final state
   for more than N minutes (release stock, cancel the order), safe with several orchestrator
   instances and with REL-SAGA-001's `xmin` token and state guards.
2. On saga failure, publish `CheckoutFailedEvent` so ShoppingCart restores the cart (alternative:
   soft-delete the cart until the saga completes; decided through an OQ).
3. Mark the saga Completed only after the order-completed event arrives; Orders publishes one
   through the outbox.
4. Await the consumer setup at startup; if it fails, crash or report unhealthy, through the
   existing health-check wiring in ServiceDefaults.
5. Tests for each failure path.

**Done when (backlog)**
- Every failure path restores the cart and releases the stock.
- Stuck sagas time out.
- A broken consumer fails the health check.

**Parallel run (lead brief).** Siblings in other worktrees: REL-PAY-001 (Payments idempotency) and
BUG-COUPON-001 (business-invalid saga commands publish failure events; discount check in
`CheckoutHandler`). Not done here. Hotspot files shared with them, edited small and local:
`CheckoutHandler.cs` (not touched), `CheckoutSagaOrchestrator.cs`, `src/EventBus*/**`,
`Mango.AppHost/AppHost.cs` (not touched), `Directory.Packages.props` (not touched),
`docs/CHECKOUT_SAGA.md`, `.agent/memory/domains/checkout-saga.md`.

### Repro
Read on `origin/master` at `2237ea0` (no AppHost run: the lead runs e2e per branch).
1. Check out a cart for more than the stock (the e2e over-stock case publishes the event directly).
   The saga ends `StockReservedFailed` and the order is cancelled, but the customer's cart is gone
   (deleted at checkout). Expected: the cart is back.
2. Check out normally. The saga is `Completed` as soon as `PaymentSucceededEvent` arrives, while
   `CompleteOrderCommand` is still in the outbox; if Orders never completes the order the saga
   still says Completed. Expected: Completed only after Orders confirms.
3. Check out with a NUL in the first name (follow-up 6) or a zero-total coupon: `CreateOrderCommand`
   / `CreatePaymentCommand` is dead-lettered and the saga stays `Started` / `StockReserved` forever,
   holding the stock. Expected: it times out and is compensated.
4. Make the consumer setup fail after the connection opens (e.g. a queue declared with other
   arguments → `PRECONDITION_FAILED`). The service logs one error and `/health` stays Healthy.
   Expected: the health check fails.

### Root cause
- Checkout's only cart write is the delete; no message ever reaches ShoppingCart after checkout.
- The saga treats "command enqueued" as "step done" for the last step, and Orders has no event to
  confirm completion.
- Nothing watches sagas over time; every transition is driven by a reply that may never come.
- The consumer setup task is fire-and-forget and its outcome is not exposed to health checks.

### Fix
See `specs/saga-compensation/spec.md` (Scope, Constraints) for the full design. In short:
1. New events `OrderCompletedEvent` (Orders → saga) and `CheckoutFailedEvent` (saga → cart), both
   through the outbox; the saga's has a deterministic id (`checkout-failed`).
2. Saga: `PaymentSucceededEvent` → new status `CompletingOrder`; `OrderCompletedEvent` → `Completed`.
   Every failure transition also enqueues `CheckoutFailedEvent`.
3. ShoppingCart: new `RestoreCart` slice (identified command, processed-message store + migration)
   behind a `CheckoutFailedEvent` subscription.
4. `SagaTimeoutSweeper` (`BackgroundService`) + `ICheckoutSagaOrchestrator.TimeOutAsync`: per-state
   compensation to the new status `TimedOut`; late replies to a timed-out saga undo what arrived.
   `TimedOut` joins `FailedStatuses` (migration for the partial index).
5. `RabbitMQEventBus` tracks its consumer setup; a `rabbitmq-consumer` health check reports it on
   `/health`.
6. Checkout health counts `CompletingOrder` as in progress and `TimedOut` as a new failure bucket.

### Regression test
xUnit in `tests/Services/Mango.Orchestrators.Tests` (orchestrator, sweeper, repository, health
handler), `tests/Services/Orders.API.Tests` (`CompleteOrder` enqueues the event),
`tests/Services/ShoppingCart.API.Tests` (`RestoreCart`, pipeline registration, model) and
`tests/EventBus.RabbitMQ.Tests` (consumer health). Playwright: the over-stock case asserts the cart
comes back (`tests/e2e/tests/checkout-health.spec.ts`), typechecked only.

### Risks and open questions
OQ-1 … OQ-7 in `specs/saga-compensation/open-questions.md`, all decided under the user's blanket
approval. Residual risks: a payment that succeeds after its saga timed out is charged for a
cancelled order (logged at Error; no refund command exists); a saga stuck in `CompletingOrder`
needs an operator.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write `specs/saga-compensation/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
  - [x] ~~set activeTicketId~~ — skipped: parallel run
- [ ] **Step 2 — Fix**
  - [ ] Implement the fix in the affected slice(s)
  - [ ] Add or update a regression test that fails before the fix and passes after
- [ ] **Step 3 — Verification and quality**
  - [ ] Affected `dotnet test` / `pnpm lint`+`build` passing
  - [ ] Zero compiler warnings (fix-warnings)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` with the fix, if applicable
  - [ ] Conventional commit created
  - [ ] Promote the root cause below to `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `fix/REL-SAGA-002-saga-compensation`
- Commits:
- PRs:
- Files: `src/Services/Mango.Orchestrators/Sagas/`, `src/Services/Mango.Orchestrators/Repositories/`,
  `src/Services/Mango.Orchestrators/Features/CheckoutHealth/GetCheckoutHealth.cs`,
  `src/Services/Orders.API/Features/Orders/CompleteOrder.cs`,
  `src/Services/ShoppingCart.API/Features/Carts/RestoreCart.cs`,
  `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`, `src/Shared/Mango.Events/Orders/`
- Docs: `specs/saga-compensation/`
- Memory: `.agent/memory/domains/checkout-saga.md`

## Decisions
## Gotchas
## Open Questions
Tracked in `specs/saga-compensation/open-questions.md` (OQ-1 … OQ-7, all decided 2026-12-05).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Branch from `origin/master` `2237ea0`. Baseline `dotnet build MangoAspire.sln`: 107 warnings, 0 errors.
- Spec, OQ analysis (7 blocks) and plan written; approved under the user's blanket approval.
