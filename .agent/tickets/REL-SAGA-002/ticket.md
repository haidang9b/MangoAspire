---
id: REL-SAGA-002
kind: bug
status: awaiting_approval
priority: normal
createdUtc: 2026-12-05T06:22:20Z
updatedUtc: 2026-12-05T08:01:03Z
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
OQ-1 … OQ-9 in `specs/saga-compensation/open-questions.md`, all decided under the user's blanket
approval (OQ-8 and OQ-9 added for the code review). Residual risks (also in the spec's Risks):
- A payment that succeeds after its saga timed out is charged for a cancelled order (Error log; no
  refund command exists).
- A lost `PaymentSucceededEvent` (Payments publishes directly; REL-PAY-001 adds its outbox on
  another branch): the StockReserved timeout cancels a paid order. Logged at **Error**, "payment
  outcome unknown; check Payments for correlation id X".
- An OrderCreated timeout when Products reserved but its `StockReservedEvent` outbox row ended
  Failed leaves the stock reserved. Remedy: retry Products' Failed row (the late event releases).
  Follow-up: a reservation record in Products keyed by correlation id.
- A saga stuck in `CompletingOrder` needs an operator.
- Checkout-health "order created" / "stock reserved" can go down when a running saga times out.
- A downstream service (e.g. Payments) down longer than the timeout processes its queued command
  after the compensation. Follow-up: Payments rejects a `CreatePaymentCommand` whose `CreationDate`
  is older than the saga timeout minus a margin and replies with `PaymentFailedEvent`.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write `specs/saga-compensation/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
  - [x] ~~set activeTicketId~~ — skipped: parallel run
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s)
  - [x] Add or update a regression test that fails before the fix and passes after
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — `dotnet test MangoAspire.sln`: 629 passed, 0 failed; SPA lint + build clean; e2e typecheck clean
  - [x] Zero compiler warnings (fix-warnings) — no new warnings: 107 before, 107 after (`--no-incremental`)
  - [x] Code-review fixes (C1, W1, W2, M1–M5, N1–N4) applied and verified — 2026-12-05
  - [x] Round-2 review fixes (I1, I2, M-a … M-f, N-a … N-e) applied and verified — 2026-12-05
  - [x] Lead review + e2e on the running stack — review approved at `615a16f`; `pnpm --dir tests/e2e test` 47 passed; AC-5, AC-10, AC-24 (temporary 30 s timeout), AC-28 verified live by the lead, 2026-12-05
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`, `tests/e2e/README.md` (update-docs preview step covered by the user's blanket approval)
  - [x] Conventional commit created
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious — `.agent/memory/domains/checkout-saga.md` (Flow, Compensation, Timeouts, Read side, Consumer health)
  - [ ] Spec shipped and ticket completed — waiting on the user's confirmations (OQ-3/OQ-8: refunds and the sweeper; OQ-9: the restore bound and event field) and the PR merge

## Links
- Branch: `fix/REL-SAGA-002-saga-compensation`
- Commits: `de4b51e` docs(specs) spec; `9101417` fix(eventbus) consumer health; `55c22ad` feat(orders)
  `OrderCompletedEvent`; `04612ae` feat(cart) restore; `ffbf479` fix(checkout-saga) compensation,
  completion, timeouts; `62f9941` feat(checkout-health) timed-out bucket + e2e; `38a8c2a` docs.
  Code-review fixes: `3438299` fix(eventbus) consumer uptime + set-up retry; `6212a7a`
  fix(checkout-saga) sweep gate + unsent-command discard; `231c506` fix(cart) stale restores + race
  merge; `c245c38` test(e2e) tolerant step counts; `6e029ed` docs. Round 2: `08788ef` fix(eventbus)
  consuming period + delivering-channel acks; `0f6c48b` fix(checkout-saga) attempted commands; the
  docs/spec/ticket commit follows them.
- PRs:
- Files: `src/Services/Mango.Orchestrators/Sagas/`, `src/Services/Mango.Orchestrators/Repositories/`,
  `src/Services/Mango.Orchestrators/Features/CheckoutHealth/GetCheckoutHealth.cs`,
  `src/Services/Orders.API/Features/Orders/CompleteOrder.cs`,
  `src/Services/ShoppingCart.API/Features/Carts/RestoreCart.cs`,
  `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`, `src/Shared/Mango.Events/Orders/`
- Docs: `specs/saga-compensation/`, `docs/CHECKOUT_SAGA.md` (Cart restore, Timeouts, state guards,
  Before deploying REL-SAGA-002), `docs/EVENT_BUS.md` (Consumer health), `tests/e2e/README.md`
- Memory: `.agent/memory/domains/checkout-saga.md`
- Migrations: `Mango.Orchestrators` `20261205063207_AddSagaTimeout` (partial index filter);
  `ShoppingCart.API` `20261205063340_AddProcessedMessages` (new table)

## Decisions
OQ-level decisions are in `specs/saga-compensation/open-questions.md`. Design choices made here:

- **New statuses appended, not reused:** `CompletingOrder` (9) for "paid, waiting for Orders" and
  `TimedOut` (10). Reusing `PaymentInitiated`/`Failed` would have muddled the dashboard and the
  legacy `Failed` meaning. Stored as int, so no column change.
- **Late replies live in `TransitionAsync`** (`afterTimeout` delegate) instead of a second load per
  event: the existing REL-SAGA-001 concurrency tests (exact `GetAsync` counts) keep their meaning and
  the retry-on-`xmin` loop is shared.
- **No stuck-state column:** where a saga timed out is logged, not stored; a late
  `StockReservedEvent` always enqueues the release under the saga's `release-stock` id, which the
  outbox and Products' processed-message store make idempotent. Avoids a new column on the shared
  database.
- **`TimeOutAsync` re-checks `UpdatedDate` against the sweep's cut-off** on every attempt, so a
  paid saga reported by one instance is not re-reported by another in the same sweep, and a saga a
  reply moved on is left alone.
- **`CompletingOrder` escalation refreshes `UpdatedDate`** (a save with no other change) to report
  once per timeout instead of once per sweep.
- **Restored cart gets a new id**, not the checked-out cart id: no interplay with the saga's per-cart
  unique index, and the failed saga keeps the old id for tracing.
- **`processed_messages` (plural, via a `DbSet`)** in ShoppingCart, like Orders (Products uses the
  singular default); table names are plural by convention.
- **`RestoreCart` caps lines with `UpsertCart.MaxLineQuantity`:** a public constant, not a call into
  the other slice; one source for the cart's line limit.
- **Restore validation is light** (id, user, non-null lines): bad lines are skipped by the handler,
  because a validation error would dead-letter the whole restore.
- **`OrderCompletedEvent` keeps Orders' random event id:** the handler runs once per order under
  `IdentifiedBehavior`, like `OrderCreatedEvent`/`OrderCancelledEvent`; the saga's guard absorbs
  replays. Deterministic ids are for the orchestrator's messages (`checkout-failed`).
- **Consumer start-up stays in the background** (`Task.Run`, observed) rather than awaited in
  `StartAsync`: its connection wait retries for ever and would hold host start-up and `/health`.
- **Health-check registration test lives in `Mango.Orchestrators.Tests`:** that project has the host
  builder (ASP.NET framework); adding `Microsoft.Extensions.Hosting` to `Directory.Packages.props`
  (a hotspot) just for the EventBus test project was not worth it.
- **Docs:** corrected `OrderCreatedEvent`'s exchange in `docs/CHECKOUT_SAGA.md` to `orders.events`
  (what `Program.cs` subscribes) while adding `OrderCompletedEvent` next to it.
- **`dotnet format`:** clean for every changed file; the 20 remaining findings (CHARSET,
  FINALNEWLINE) are in untouched files and exist on `origin/master`.

### Code-review fixes (2026-12-05)
- **C1 part 1 — sweep gate:** new `IEventBusConsumerStatus` (`EventBus/Abstractions`) with
  `ConsumingSince`, implemented by `RabbitMQEventBus` (set when consuming starts, reset by the
  channel's shutdown, read lazily so a closed channel reads null and a reopened one starts a new
  period). An interface rather than a health-check lookup, because the sweeper needs a time, not a
  status. The sweeper logs pause/resume once each.
- **C1 part 2 — unsent command:** `ISagaRepository.DiscardUnsentCommandAsync` (Pending/Failed →
  delete in the next save; InProgress → skip) and `FindCommandStateAsync`. Kept in the sanctioned
  saga repository; the outbox row's existing concurrency stamp makes a relay claim in between a lost
  race (no new locking). Compensation itself is unchanged by a discard (a discarded `reserve-stock`
  means no reservation, which the no-release rule already assumes).
- **OQ-8** (citing OQ-3) records the outage/restart decision; **OQ-9** (citing OQ-7) the stale-restore
  bound. ACs appended as AC-32 … AC-40; none renumbered.
- **W1:** a StockReserved timeout logs Error when the payment command went out, Warning when it was
  discarded unsent (no charge possible).
- **M2 — e2e:** kept the existing tests but made the "order created" / "stock reserved" asserts
  tolerant: `expectStepDelta` allows one less per saga that timed out during the test
  (`failedByTimeout` delta). Checked out, payment succeeded and the failure buckets stay exact (they
  never go down). Asserting the run's own saga would need a per-saga endpoint, which is out of scope.
- **M3 / OQ-9:** a 1-hour constant (`RestoreCart.MaxRestoreAge`), not a setting: one bound, decided
  by the PO; `CheckedOutAt` is nullable and a null does not block a restore.
- **M4:** the first-cart race takes a savepoint and merges, like `UpsertCart` (detaching a copy of
  the lines: detaching while enumerating the navigation throws, found by the new test).
- **M5:** implemented, not deferred: connection-level failures during the declares
  (`OperationInterruptedException` other than 403/404/405/406, `BrokerUnreachableException`, socket,
  IO) go back to the connection wait with a capped backoff; channel refusals and anything unexpected
  stay Failed.
- **N1:** the late-reservation handler returns false when `release-stock` is already stored.
- **N2:** follow-up only — a partial index on `(status_id, updated_date)` for `FindStuckAsync`; no
  migration now.
- **N3:** `CartDetails.MaxCount` is the shared line limit; `UpsertCart.MaxLineQuantity` now aliases it.
- **N4:** `docs/CHECKOUT_SAGA.md` lists `orders-domain.events` for every orchestrator command.
- **W2:** the operator query is `WHERE status_id = 9`; spec and memory describe `UpdatedDate` as the
  last save time.

### Round-2 review fixes (2026-12-05)
- **N-e, process waiver:** OQ-8, OQ-9 and AC-32 … AC-42 were specified in the same review round as,
  and after, the code commits they describe, rather than spec-first. The lead noted this as a waiver
  for review-round fixes.
- **I1:** `RabbitMQEventBus` takes an optional `TimeProvider` (registered with `TryAddSingleton` in
  `AddRabbitMQEventBus`), so `ConsumingSince` and the sweeper share one clock and the tests can prove
  a period restarts (a later timestamp), not just that it is non-null. Timers (the set-up retry
  delay) use the same provider.
- **I2:** `DiscardUnsentCommandAsync` returns `UnsentCommandResult` (outcome, attempts, last error);
  `DiscardedAfterAttempts` covers Pending-with-attempts and Failed rows. Deleting is still right (it
  stops further publishes); the orchestrator logs the attempts and last error first and treats the
  command as possibly delivered.
- **M-a:** consuming requires the consumer to be registered (`IsRunning`); the consumer's
  `UnregisteredAsync` and `ShutdownAsync` reset `ConsumingSince` like the channel's shutdown.
- **M-c:** ack and dead-letter on `((IAsyncBasicConsumer)sender).Channel`; `basic.consume` moved
  after the bindings, so a set-up that fails part way has delivered nothing.
- **M-d:** the retry classification is narrowed (320/541, library-initiated closes, socket, I/O,
  broker unreachable, continuation `TimeoutException`); everything else goes Failed. No cap on
  consecutive transient failures: those errors close the connection, so the next attempt waits in
  the connection wait, and an untestable cap was not worth its code. Cancellation tokens are passed
  to every declare, bind and consume.
- **M-e:** AC-35 and AC-40 evidence states what InMemory proves; the PostgreSQL halves (the saga's
  rollback with a lost outbox-row race, the savepoint rollback) are Manual / pending live check.
- **M-f, coupling of `RestoreCart.MaxRestoreAge` (1 h) with `SagaTimeout:Timeout` (15 min):** a
  timeout restore arrives about `Timeout` + `SweepInterval` after the saga's last update, so at a
  timeout of 45 minutes or more (plus queue and relay delays) restores are largely, and from about
  60 minutes all, skipped. After an orchestrator restart the gate waits a whole timeout of consuming
  first, so a saga stuck just before the restart is compensated up to about 2 × `Timeout` (plus the
  outage) after its checkout: with a timeout of 30 minutes or more, those restores are skipped too.
  Raising the timeout past about 25 minutes needs `MaxRestoreAge` raised with it. OQ-9's Outcome is
  now `needs-decision` (an event contract consumed by another service; double orders).
- **N-a:** the `ConsumingSince` getter re-checks consuming after starting a period.
- **N-c / N-d:** every OQ evaluation-matrix cell has a reason; OQ-8 and OQ-9 list their pending
  confirmations with the Authority line.

## Gotchas
- `SagaRepository` stamps `UpdatedDate` with `DateTime.UtcNow`, not the injected `TimeProvider`:
  tests that use the real repository need cut-offs relative to the real clock.
- `BindConfiguration` needs `IConfiguration` registered in DI; a bare `ServiceCollection` in tests
  must add it.
- EF InMemory has no transactions: a save that fails on the outbox row's concurrency token still
  applies the saga's half in InMemory (Postgres rolls the whole `SaveChanges` back). Tests assert
  the row, not the saga, for that race.
- `dotnet ef migrations remove` tries to connect through the design-time factory's dummy connection
  string and fails; delete the files and restore the snapshot from git instead. Pass
  `--startup-project` too, or the tool picks up `docker-compose.dcproj`.
## Open Questions
Tracked in `specs/saga-compensation/open-questions.md` (OQ-1 … OQ-7, all decided 2026-12-05).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Branch from `origin/master` `2237ea0`. Baseline `dotnet build MangoAspire.sln`: 107 warnings, 0 errors.
- Spec, OQ analysis (7 blocks) and plan written; approved under the user's blanket approval.
- Implemented: `OrderCompletedEvent` (Orders), `CompletingOrder`, `CheckoutFailedEvent` on every
  failure, `RestoreCart` (ShoppingCart, processed messages), `SagaTimeoutSweeper` + `TimeOutAsync`,
  late replies, `TimedOut` in `FailedStatuses`, consumer health check, dashboard "Timed out" bucket.
- Verified: `dotnet test MangoAspire.sln` 629 passed; warnings 107 → 107; SPA lint/build and e2e
  typecheck clean; spec lint clean. 27 of 31 ACs ticked; AC-5, AC-10, AC-24, AC-28 wait for the
  lead's run. Status `awaiting_approval`: implementation done; waiting on lead review + e2e.

### 2026-12-05 (code-review fixes)
- Applied C1 (sweep gate on consumer uptime; delete the saga's unsent awaited command), W1, W2,
  M1–M5, N1–N4; added OQ-8 and OQ-9 and AC-32 … AC-40.
- Verified: see the commit message of the review-fix commits and the final report (tests, warnings,
  format, harness).

### 2026-12-05 (round-2 review fixes)
- Applied I1, I2, M-a … M-f, N-a … N-e; appended AC-41 (broker-cancelled consumer) and AC-42 (ack on
  the delivering channel); AC-36 and AC-37 reworded, AC-35 and AC-40 evidence narrowed.

### 2026-12-05 (lead e2e)
- Lead e2e on `615a16f` (AppHost from this worktree, Duende default), with a temporary, uncommitted
  `SagaTimeout: { Timeout: 00:00:30, SweepInterval: 00:00:10 }` in the orchestrator's
  `appsettings.Development.json`, reverted afterwards: `pnpm --dir tests/e2e test` -> 47 passed
  (1.1m), including AC-5 (completion through `OrderCompletedEvent`) and AC-10 (restored cart); the
  tolerant step-delta asserts held with the short timeout.
- AC-28: `/health` on mango-saga-orchestrators -> Healthy. AC-24: a `CartCheckedOutEvent` with a NUL
  in `FirstName` left saga `998f0598-be66-4d61-acdf-ef6a21268f7d` in Started; after the gate it was
  TimedOut (status 10) and the customer's cart got the product back about 40 s after publishing.
- All 42 ACs ticked. The PostgreSQL halves of AC-35 (relay-claim race) and AC-40 (savepoint
  rollback) stay pending TEST-INT-001 / a live check. Status stays `awaiting_approval`: waiting on
  the user's confirmations (OQ-3/OQ-8 refunds and the sweeper, OQ-9) and the PR merge.
