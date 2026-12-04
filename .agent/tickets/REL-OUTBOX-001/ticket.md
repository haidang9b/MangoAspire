---
id: REL-OUTBOX-001
kind: bug
status: awaiting_approval
priority: high
createdUtc: 2026-12-04T16:30:00Z
updatedUtc: 2026-12-04T18:00:00Z
completedUtc: null
tags: [eventbus, outbox, rabbitmq, reliability, checkout-saga]
---

# REL-OUTBOX-001 — Publish events only after commit (transactional outbox)

## Plan
*The user asked for this ticket to be implemented directly, so the plan below was written and
carried out without an approval pause (see Session Log). `awaiting_approval` now means: awaiting
PR review.*

Source: backlog section "5. REL-OUTBOX-001" in
`docs/audits/2026-12-05-security-tech-debt-backlog.md` (branch `docs/security-tech-debt-backlog`).

### Repro
Verified on master `194aba7` by reading the code paths:

- `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:113` published `CartCheckedOutEvent`
  **before** `Remove(cartHeader)` + `SaveChangesAsync` (`:116-118`). A failed save left a saga
  running for a cart that still existed; a failed publish lost the checkout. The TODO at `:84` was
  stale.
- `Mango.Infrastructure/Behaviors/TxBehavior.cs:49-52` runs the handler, then commits, while
  `Products.API/Features/Products/ReserveProductStock.cs:57,74,91` published inside it: a rollback
  or failed commit left a published `StockReservedEvent` for stock never reserved.
- `Orders.API/Services/IntegrationEventService.cs` wrote `integration_event_log_entry` rows in the
  transaction but published inline after commit (`Behaviours/TransactionBehavior.cs:68`): no state,
  relay, retry or pruning, no index on `transaction_id`. A failed publish was lost.
- `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs` saved saga state, then published the next
  command separately: a crash or broker error between the two stranded the saga.
- `EventBus.RabbitMQ/RabbitMQEventBus.cs` published without publisher confirms, and
  `_pipeline.Execute(async () => …)` (sync Polly overload with an async lambda) never retried a
  failed publish — the failure surfaced to the caller, but the retry policy was dead code.
- `Payments.API` has no database and registers no `TxBehavior`: `ProcessPayment` publishes
  directly, but not inside a DB transaction.

Expected: an event is published if and only if the change that produced it committed, and a publish
failure is retried until the broker confirms it.

### Root cause
Publishing was a side effect performed by handlers through `IEventBus.PublishAsync`, outside the
database's atomicity. Nothing persisted "this event still has to go out", so there was nothing to
retry from, and the broker never acknowledged receipt.

### Fix
1. **Shared outbox** `src/Shared/Mango.Infrastructure/Outbox/`: `OutboxMessage` +
   `OutboxMessageConfiguration` (`outbox_messages`, indexes `(state, created_at)` and
   `transaction_id`), `IOutbox.Enqueue` → `DbContextOutbox` (adds to the caller's `DbContext`),
   `OutboxProcessor<T>` (claim, publish, record outcome, prune), `OutboxRelay<T>`
   (`BackgroundService`), `OutboxInterceptor` + `OutboxSignal` (wake on commit), `OutboxOptions`,
   `AddOutbox<T>()` / `ApplyOutboxConfiguration()`.
2. **RabbitMQ**: publisher confirms with tracking on the publish channel; `basic.return` logged, not
   retried; `ExecuteAsync` so the retry policy actually retries; backoff capped at 30 s.
3. **Adopted** in ShoppingCart, Products, Orders (in-place table migration) and Mango.Orchestrators.
4. One migration per adopting context.

### Regression test
- `tests/Mango.Infrastructure.Tests/Outbox/*` (new project, 14 tests).
- `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusPublishTests.cs` (4 tests; the two retry tests are
  red with the old `Execute` call — see Session Log).
- Updated + new handler tests in ShoppingCart, Products, Orders and Orchestrators test projects.

### Risks and open questions
- **Parallel branches add migrations to the same contexts** (SEC-PCI-001: Orders, Orchestrators;
  REL-SAGA-001: Orchestrators; DATA-CONC-001: Products, ShoppingCart, Orders). The model snapshots
  will conflict at merge: take one side, then regenerate with `dotnet ef migrations add` on the
  merged model (or hand-merge both entity blocks) and check
  `dotnet ef migrations has-pending-model-changes` reports none. Migration timestamps
  (`20261204…`) may need to sort after the other branches' if they are merged first.
- **Card data in the outbox.** Until SEC-PCI-001 lands, `CartCheckedOutEvent` and
  `CreatePaymentCommand` carry card number and CVV, so their outbox rows do too (as the saga's
  `context_data` and Orders' `order_header` already do). Published rows are pruned after
  `PublishedRetention` (1 day); Failed rows are kept until someone acts on them.
- **Integration tests** for commit/rollback on real Postgres need TEST-INT-001's harness; a manual
  scratch-Postgres run is recorded below instead.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior
  - [x] Identify root cause
  - [x] Write the fix plan above
  - [x] ~~Fix plan approved by the user~~ — skipped: the user asked for direct implementation
- [x] **Step 2 — Fix**
  - [x] Shared outbox, relay and interceptor in `Mango.Infrastructure` (`21460c3`)
  - [x] RabbitMQ publisher confirms + `ExecuteAsync` retry fix (`21460c3`)
  - [x] ShoppingCart adoption + migration `20261204173902_AddOutbox` (`b4964c1`)
  - [x] Products adoption + migration `20261204173918_AddOutbox` (`1825f2d`)
  - [x] Orders adoption + in-place migration `20261204173938_MoveIntegrationEventLogToOutbox` (`ba08222`)
  - [x] Mango.Orchestrators adoption + migration `20261204173928_AddOutbox` (`c06220a`)
  - [x] Add or update regression tests (see Verification evidence)
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — 337 passed, 0 failed (no SPA change)
  - [x] Zero compiler warnings (fix-warnings) — no new warnings; per-project counts equal baseline
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/EVENT_BUS.md`, `docs/CHECKOUT_SAGA.md`
  - [x] Conventional commit created — see Links
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious — `checkout-saga.md`, `architecture.md`

## Verification evidence

- **Build** `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`.
  Per project (each warning printed twice in the log, halved here): Identity.API 82, Mango.Web 16,
  Products.API.Tests 5, Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1,
  Orders.API.Tests 1 — identical to the master baseline; Mango.Infrastructure(.Tests) and
  EventBus.RabbitMQ(.Tests) 0.
- **Tests** `dotnet test MangoAspire.sln` (baseline 312 → 337, all passing):
  - `Passed! - Failed: 0, Passed: 14, … Mango.Infrastructure.Tests.dll`
  - `Passed! - Failed: 0, Passed: 7, … EventBus.RabbitMQ.Tests.dll`
  - `Passed! - Failed: 0, Passed: 19, … ShoppingCart.API.Tests.dll`
  - `Passed! - Failed: 0, Passed: 15, … Products.API.Tests.dll`
  - `Passed! - Failed: 0, Passed: 7, … Orders.API.Tests.dll`
  - `Passed! - Failed: 0, Passed: 13, … Mango.Orchestrators.Tests.dll`
  - `Passed! - Failed: 0, Passed: 2, … Payments.API.Tests.dll`, `43 … Coupons.API.Tests.dll`,
    `217 … ChatAgent.App.Tests.dll`
- **Format** `dotnet format MangoAspire.sln --verify-no-changes --include <the 51 added/changed .cs files>`
  → exit 0, no diagnostics (after `dotnet format --include` added missing BOMs, `charset = utf-8-bom`).
- **Migrations** `dotnet ef migrations has-pending-model-changes` for ShoppingCart, Products, Orders,
  Orchestrators → `No changes have been made to the model since the last migration.` each.
- **Grep proof** `grep -rn "\.PublishAsync(\|IEventBus " src/Services src/Shared --include=*.cs` →
  only `Payments.API/Features/ProcessPayment.cs:48,54` (no DB, no `TxBehavior`) and
  `Mango.Infrastructure/Outbox/OutboxProcessor.cs:111` (the relay, after commit). No handler in the
  adopted services publishes.
- **Handler-level proofs (unit):**
  - "failed save → no event": `CheckoutHandlerTests.HandleAsync_When_SaveFails_Then_KeepsCartAndWritesNoEvent`,
    `OutboxInterceptorTests.SaveChangesAsync_When_SaveFails_Then_DoesNotWakeRelayAndWritesNothing`.
  - "failed publish → retried and delivered":
    `OutboxProcessorTests.PublishPendingAsync_When_RetryDelayElapses_Then_RetriesAndPublishes`,
    `…_When_BrokerDoesNotConfirm_Then_LeavesMessagePendingWithBackoff`,
    `…_When_MaxAttemptsReached_Then_MarksFailedAndStopsRetrying`,
    `RabbitMQEventBusPublishTests.PublishAsync_When_FirstAttemptFails_Then_RetriesAndSucceeds`.
  - Same-transaction writes: `CheckoutHandlerTests.HandleAsync_When_CheckoutSucceeds_Then_WritesEventToOutboxInTheCartRemovalSave`,
    `ReserveProductStockTests.HandleAsync_When_StockReserved_Then_CommitsEventWithTheStockChange`,
    `CancelOrderTests.HandleAsync_When_OrderCancelled_Then_SavesEventWithTheCancellation`,
    `CheckoutSagaOrchestratorTests.*_Then_Enqueues…BeforeSavingSaga`.
- **Scratch Postgres (manual, not committed)** — throwaway `pgvector/pgvector:pg18` container on a
  random port, removed afterwards; the AppHost was not started:
  - Orders: migrated to the old `AddOutbox`, inserted two legacy rows, applied
    `MoveIntegrationEventLogToOutbox` → both rows `state 2`, `attempts 1`, `published_at` set,
    `Guid.Empty` transaction id → NULL; PK and both indexes present. `Down` restored
    `integration_event_log_entry` with both rows, then re-applied cleanly.
  - ShoppingCart, Products, Orchestrators: all migrations applied to fresh databases.
  - A temporary test against that database (deleted before commit) passed, also with Orders'
    `Npgsql.EnableLegacyTimestampBehavior` switch on: no signal before commit and one after
    `CommitAsync`; rollback leaves no row and no signal; three relays racing over 41 rows published
    each exactly once; a failed publish's backoff round-trips through `timestamptz`; prune deleted
    only Published rows.

### Manual verification against the running AppHost (for the reviewer / lead)
1. `pnpm --dir tests/e2e test checkout-health.spec.ts` — "a checkout through the cart completes and
   counts as payment succeeded" and "a checkout for more than the stock stops at stock reservation"
   exercise every outbox hop; then the full e2e suite.
2. **Broker down mid-checkout:** stop the RabbitMQ container, check out a cart in the SPA. Expect
   HTTP 200, the cart cleared, and one `outbox_messages` row in `shoppingcartdb` with `state = 0`
   and `attempts` growing. Start RabbitMQ: within the retry delay the row turns `state = 2` and the
   saga runs to `Completed` (checkout-health dashboard count +1).
3. **Failed save → no event:** make the cart removal fail (e.g. `REVOKE DELETE ON cart_headers FROM
   <app user>` in `shoppingcartdb`), check out. Expect a 500, the cart intact, no `outbox_messages`
   row, and no new saga row in `sagaorchestratorsdb`. Re-grant afterwards.
4. Orders on an existing dev database: confirm `MoveIntegrationEventLogToOutbox` applies at startup
   and old rows show `state = 2` (they must not be republished).

## Links
- Branch: `fix/REL-OUTBOX-001-transactional-outbox`
- Commits: `21460c3` (shared outbox + event bus), `b4964c1` (ShoppingCart), `1825f2d` (Products),
  `ba08222` (Orders), `c06220a` (Orchestrators); docs, memory and this ticket in the commit after.
- PRs:
- Files: `src/Shared/Mango.Infrastructure/Outbox/*`, `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`,
  `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs`,
  `Products.API/Features/Products/ReserveProductStock.cs`,
  `Orders.API/Features/Orders/{CreateOrder,CancelOrder}.cs`, `Orders.API/Behaviours/TransactionBehavior.cs`,
  `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs`, each service's `Extensions/IServiceCollectionExtensions.cs`,
  `DbContext` and `Data/Migrations/`.
- Docs: `docs/EVENT_BUS.md` (Publishing Flow, Transactional outbox, Usage → Publishing),
  `docs/CHECKOUT_SAGA.md` (Reliable Publishing)
- Memory: `.agent/memory/domains/checkout-saga.md` (Publishing section), `.agent/memory/architecture.md`

## Decisions
- **One shared outbox in `Mango.Infrastructure`**, generalised from Orders' `IntegrationEventLogEntry`;
  every service uses the same `outbox_messages` table shape. Rejected: per-service outboxes (forbidden
  layers, duplicated code).
- **`IOutbox.Enqueue` only adds to the change tracker** (synchronous, no save). The handler's own
  `SaveChangesAsync` writes it, which is what makes it atomic and keeps "DbContext directly in
  handlers". Rejected: Orders' old `AddAndSaveEventAsync` style (hidden extra save that flushes the
  caller's unrelated changes).
- **Delivery is the relay's job only; a commit wakes it.** `OutboxInterceptor` (EF save-changes +
  transaction interceptor) signals `OutboxRelay` on `TransactionCommitted`, or after `SaveChanges`
  when no transaction is open (the saga repository). This deviates from the brief's "attempt
  immediate publish of that transaction's entries" in `TxBehavior`, on purpose: (1) the HTTP
  request / consumer callback is never held by broker retries (up to ~3 min with the bus's own
  policy); (2) one publishing path per process, so the request and the relay never race over the
  same rows and publish order stays `created_at`; (3) it covers commit points that do not go through
  `TxBehavior` (the orchestrator) and leaves `TxBehavior.cs` untouched (SEC-PCI-001 edits it).
  Latency is a channel write plus one indexed query — the relay test proves a 10-minute poll is not
  what wakes it.
- **Claim = optimistic compare-and-set on `concurrency_stamp`** (EF concurrency token) instead of
  `FOR UPDATE SKIP LOCKED`. Equally safe (one winner per row, verified with three racing relays on
  real Postgres), portable, and unit-testable on EF InMemory, which raw SKIP LOCKED SQL is not.
  Claims are leases (`next_attempt_at` = claim expiry while `InProgress`), so a crashed relay's rows
  are picked up again. Cost: a losing relay wastes one round trip — fine at this scale.
- **Debezium for the outbox: not used** (as briefed). It is a valid alternative — the Products
  Debezium server already streams WAL — but it would need a connector per database, an outbox event
  router, and a different consumer contract; recorded as an alternative only.
- **Row Id = event Id** so consumers' processed-message de-duplication keeps working across relay
  retries. Delivery is at least once.
- **Publisher confirms with tracking**; a `basic.return` (confirmed but unroutable) is logged and
  counted as published, not retried. Today `OrderCancelledEvent` has no subscriber; retrying it would
  only end in `Failed` rows. Before confirms the broker dropped such messages silently, so behaviour
  is unchanged apart from the warning. Rejected: `mandatory: false` (loses the warning).
- **`ExecuteAsync` instead of `Execute`** in `RabbitMQEventBus.PublishAsync` (added to scope by the
  lead from another branch's review). The sync overload with an async lambda returned the `Task` as
  its result, so the retry strategy never saw the exception: failures surfaced but were never retried.
  With retries live, the uncapped `2^n` s backoff could hold one publish for ~34 min at the default
  `RetryCount` 10, so the delay is capped at 30 s like the connection retry in `StartAsync` (~3 min
  worst case), and `OutboxOptions.ClaimDuration` defaults to 5 min, above that.
- **Orders' existing table migrated in place** (`MoveIntegrationEventLogToOutbox`, hand-edited from a
  scaffolded drop/create). Existing rows are marked Published: they were published inline already
  (or lost), and republishing them could replay old saga steps.
- **Orders keeps its own `TransactionBehavior`** (now without publishing). Merging it into the shared
  `TxBehavior` (backlog item 6) is left to REFACTOR-VSA-001: deleting the file would collide with
  SEC-PCI-001's edit of its log line.
- **Orchestrator: enqueue before `SagaRepository.SaveAsync`** rather than wrapping steps in explicit
  transactions or widening `ISagaRepository` — one `SaveChangesAsync` writes both because the outbox
  and the repository share the scoped `SagaDbContext`.
- **Payments.API keeps its direct publish** (no DB, not in a transaction — verified). Follow-up:
  "Payments outbox needs a DB".
- **New test project `tests/Mango.Infrastructure.Tests/`**: no existing project covers shared
  infrastructure, and `tests/EventBus.RabbitMQ.Tests/` sets the precedent for a shared project's
  tests at `tests/<Project>.Tests/`. Added to the `tests` solution folder.
- **`PublishedRetention` 1 day** because payloads carry card data until SEC-PCI-001; Failed rows are
  never pruned.

## Gotchas
- `Enqueue` must come before the `SaveChangesAsync` that should carry it. Enqueued after the last
  save, the row is never written (nothing throws). The orchestrator relies on this ordering.
- Outbox PK is the event Id: re-enqueuing the same event (e.g. REL-SAGA-001's deterministic command
  Ids on a redelivered step) fails that step's save with a duplicate key — the saga's state guard
  must run before enqueue.
- `ReserveProductStock`'s failure paths change no stock, so they call `SaveChangesAsync` themselves
  to write the failure event.
- EF InMemory has no transactions; the interceptor's transaction path is only exercised on a
  relational provider (scratch-Postgres run above).
- `dotnet ef` must be run with both `--project` and `--startup-project` from the repo root, or it
  picks up `docker-compose.dcproj` and fails.
- Regenerating the Orchestrator snapshot moved `CheckoutSagaState`'s entity name to its current
  namespace (`Mango.SagaOrchestrators` → `Mango.Orchestrators`): no schema change.

## Open Questions
- Follow-ups (not blocking): Payments outbox (needs a DB); merge Orders' `TransactionBehavior` into
  `TxBehavior` (REFACTOR-VSA-001); real-Postgres integration tests for commit/rollback and the claim
  (TEST-INT-001); orchestrator consumer de-duplication now that delivery is explicitly at least once
  (REL-SAGA-001).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Ticket created from the backlog. The user asked for direct implementation without an approval
  pause, and (via the lead) to decide open choices myself and record them under Decisions; the
  plan was written and work started immediately. `.agent/state/current.json` left untouched as
  instructed (parallel agents). AppHost and Playwright e2e not run, per the lead.
- Baseline on master `194aba7`: `dotnet build MangoAspire.sln` → `108 Warning(s)`, `0 Error(s)`;
  `dotnet test` → 312 passed.
- Lead added the `RabbitMQEventBus` `Execute` → `ExecuteAsync` fix to scope. Red/green: with the old
  `Execute` call, `PublishAsync_When_BrokerNacksEveryAttempt_Then_RetriesAndThrows` failed
  ("Expected invocation on the mock exactly 2 times, but was 1 times") and
  `PublishAsync_When_FirstAttemptFails_Then_RetriesAndSucceeds` failed; both pass with `ExecuteAsync`.
- Implemented all four adoptions (no service left half-migrated), migrations, docs and memory.
  Status set to `awaiting_approval` (PR review). Not pushed.
