---
id: REL-OUTBOX-001
kind: bug
status: completed
priority: high
createdUtc: 2026-12-04T16:30:00Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-05T00:30:48Z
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
   `OutboxMessageConfiguration` (`outbox_messages`, index `(state, created_at)`),
   `IOutbox.Enqueue`/`EnqueueAsync` (idempotent on the event Id) → `DbContextOutbox` (adds to the
   caller's `DbContext`), `OutboxProcessor<T>` (claim, publish with a timeout, record outcome, prune,
   clear old Failed payloads), `OutboxRelay<T>` (`BackgroundService`), `OutboxInterceptor` +
   `OutboxSignal` (wake on commit), `OutboxOptions` (validated on start),
   `AddOutbox<T>()` / `ApplyOutboxConfiguration()`.
2. **RabbitMQ**: publisher confirms with tracking on the publish channel; `ExecuteAsync` so the
   retry policy actually retries; backoff capped at 30 s; per-attempt timeout; cancellable
   `PublishAsync`; an unroutable message throws (outbox retries) unless allowlisted.
3. **Adopted** in ShoppingCart, Products, Orders (in-place table migration) and Mango.Orchestrators.
   Orders and Products run `IdentifiedBehavior` inside the transaction.
4. One migration per adopting context.

### Regression test
- `tests/Mango.Infrastructure.Tests/` (new project, 31 tests: outbox and `IdentifiedBehavior`).
- `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusPublishTests.cs` (7 tests; the two retry tests are
  red with the old `Execute` call — see Session Log).
- Updated + new handler and pipeline-registration tests in ShoppingCart, Products, Orders,
  Orchestrators and Payments test projects.

### Risks and open questions
- **Merge dependency: REL-OUTBOX-001 must merge after, or together with, REL-SAGA-001.** On this
  branch alone the orchestrator uses random `Guid.NewGuid()` command Ids and has no status guards,
  so `EnqueueAsync`'s de-duplication never triggers there: a redelivered `OrderCreatedEvent` or
  `StockReservedEvent` (e.g. a relay republish after a claim expired) reserves stock or charges a
  second time. REL-SAGA-001 adds the deterministic Ids and guards. The `49717ae` commit message's
  "a replay … no longer … publishes twice" holds only once REL-SAGA-001 lands.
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
  - [x] ShoppingCart adoption + migration `AddOutbox` (`b4964c1`; regenerated as `20261204181457_AddOutbox` in the review fixes)
  - [x] Products adoption + migration `AddOutbox` (`1825f2d`; now `20261204181500_AddOutbox`)
  - [x] Orders adoption + in-place migration `MoveIntegrationEventLogToOutbox` (`ba08222`; now `20261204181508_…`)
  - [x] Mango.Orchestrators adoption + migration `AddOutbox` (`c06220a`; now `20261204181504_AddOutbox`)
  - [x] Add or update regression tests (see Verification evidence)
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — 359 passed, 0 failed after review fixes (no SPA change)
  - [x] Zero compiler warnings (fix-warnings) — no new warnings; per-project counts equal baseline
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/EVENT_BUS.md`, `docs/CHECKOUT_SAGA.md`
  - [x] Conventional commit created — see Links
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious — `checkout-saga.md`, `architecture.md`
- [x] **Step 5 — Code review fixes (lead: "merge after fixes")**
  - [x] R1 (High) idempotent `Enqueue` + `EnqueueAsync`, used by every replayable handler
  - [x] R2 (Medium) `IdentifiedBehavior` inside the transaction; quiet ack of concurrent duplicates; typed duplicate result (master bug)
  - [x] R3 (Medium) unroutable publish throws so the outbox retries; `EventBus:UnroutableEvents` allowlist
  - [x] R4 (Medium) cancellation token on `IEventBus.PublishAsync`, per-attempt timeout, outbox `PublishTimeout` < `ClaimDuration`
  - [x] R5 (Low) attempts counted at claim; poison rows end Failed
  - [x] R6 (Low) `OutboxOptions` validated on start
  - [x] R7 (Low) payload cleared on Failed rows after `FailedContentRetention`
  - [x] R8 (Nit) `transaction_id` index dropped; unmerged migrations regenerated in place
  - [x] ~~`ExecuteDeleteAsync` for pruning~~ — skipped: EF InMemory cannot run it, and batched load-and-delete is fine at this volume
  - [x] ~~Postgres-backed tests for the claim race and the Orders in-place migration~~ — skipped: TEST-INT-001 owns the Testcontainers harness; listed under Open Questions
  - [x] Re-verify: build, test, format, `has-pending-model-changes`, `sync-agent-harness.ps1 -Check`
- [x] **Step 6 — Second code review fixes (review approved `49717ae`/`407cfbf`; lead decided these)**
  - [x] S1 merge dependency on REL-SAGA-001 recorded (ticket, `docs/EVENT_BUS.md` known limits, saga doc, memory) — no code change
  - [x] S2 (Warning) clear the change tracker at the start of every execution-strategy attempt (`TxBehavior`, Orders' `TransactionBehavior`)
  - [x] S3 (Warning) async channel disposal; the per-attempt timeout starts after the publish semaphore is acquired
  - [x] S4 (Suggestion) processed messages keyed by Id alone: `ExistsAsync(id)` and `ON CONFLICT (id) DO NOTHING`
  - [x] S5 (Suggestion) unroutable rows never become Failed: Pending, retried at `RetryMaxDelay`, warning per attempt
  - [x] S6 (Low) Payments' direct publish bounded by a 60 s timeout linked with the handler's token
  - [x] ~~S7 long first transaction makes a duplicate time out and dead-letter~~ — skipped: noise, not loss (the first copy commits the work); recorded under Known limits
  - [x] Re-verify: build, test, format, `has-pending-model-changes`, `sync-agent-harness.ps1 -Check`

## Verification evidence

Re-run after the second code-review fixes (Step 6); earlier rounds' numbers are in the Session Log.

- **Build** `dotnet build MangoAspire.sln --no-incremental` → `108 Warning(s)`, `0 Error(s)`.
  Per project (each warning printed twice in the log, halved here): Identity.API 82, Mango.Web 16,
  Products.API.Tests 5, Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1,
  Orders.API.Tests 1 — identical to the master baseline; Mango.Core, Mango.Infrastructure(.Tests),
  EventBus(.RabbitMQ, .ServiceBus), EventBus.RabbitMQ.Tests and Payments.API 0.
- **Tests** `dotnet test MangoAspire.sln` (baseline 312 → 365, all passing):
  - `Passed! - Failed: 0, Passed: 35, … Mango.Infrastructure.Tests.dll`
  - `Passed! - Failed: 0, Passed: 11, … EventBus.RabbitMQ.Tests.dll`
  - `Passed! - Failed: 0, Passed: 19, … ShoppingCart.API.Tests.dll`
  - `Passed! - Failed: 0, Passed: 16, … Products.API.Tests.dll`
  - `Passed! - Failed: 0, Passed: 9, … Orders.API.Tests.dll`
  - `Passed! - Failed: 0, Passed: 13, … Mango.Orchestrators.Tests.dll`
  - `Passed! - Failed: 0, Passed: 2, … Payments.API.Tests.dll`, `43 … Coupons.API.Tests.dll`,
    `217 … ChatAgent.App.Tests.dll`
- **Format** `dotnet format MangoAspire.sln --verify-no-changes --include <the 20 added/changed .cs files of the second-review fixes>`
  → `format-verify exit=0`, no diagnostics (earlier rounds: 51 and 47 files, exit 0).
- **Migrations** `dotnet ef migrations has-pending-model-changes` for ShoppingCart, Products, Orders,
  Orchestrators → `No changes have been made to the model since the last migration.` each.
- **Harness** `scripts/sync-agent-harness.ps1 -Check` → `harness check: OK`, exit 0.
- **Second-review proofs (unit):**
  - S2: `TxBehaviorTests.HandleAsync_When_ExecutionStrategyRetriesAFailedAttempt_Then_RetryStartsWithACleanChangeTracker`
    (red without the fix: `Stock should be 6 but was 2`),
    `Orders.API.Tests TransactionBehaviorTests.HandleAsync_When_ExecutionStrategyRetriesAFailedAttempt_Then_OnlyTheRetrysEventIsSaved`.
  - S3: `RabbitMQEventBusPublishTests.PublishAsync_When_WaitingForAnotherPublish_Then_TheWaitDoesNotCountAgainstTheAttemptTimeout`,
    `…_When_BrokerNacksEveryAttempt_Then_RetriesAndThrows` (now also verifies `DisposeAsync` ×2 and
    sync `Dispose` never), `…_When_ConfirmNeverArrives_Then_RetriesEachAttemptAfterTheTimeout` (`TimeoutException`).
  - S4: `ProcessedMessageRepositoryTests.ExistsAsync_When_IdRecordedUnderAnotherTypeName_Then_ReturnsTrue`,
    `…BuildInsertSql_When_Built_Then_ConflictTargetIsThePrimaryKey` (Npgsql model, no connection).
  - S5: `OutboxProcessorTests.PublishPendingAsync_When_NoQueueIsBound_Then_StaysPendingPastMaxAttemptsAtTheLongestDelay`.
  - S6: `ProcessPaymentTests.HandleAsync_When_PaymentOptionsSucceed_…` now asserts the publish token
    can be cancelled although the handler got `CancellationToken.None`.
- **Grep proof** `grep -rn "\.PublishAsync(\|IEventBus " src/Services src/Shared --include=*.cs` →
  only `Payments.API/Features/ProcessPayment.cs:53,59` (no DB, no `TxBehavior`; bounded token) and
  `Mango.Infrastructure/Outbox/OutboxProcessor.cs:155` (the relay, after commit). No handler in the
  adopted services publishes; `outbox.Enqueue(` (non-async) remains only in ShoppingCart's
  `CheckoutHandler`, which builds a new event Id per request and is not replayed.
- **Review-fix proofs (unit):**
  - R1: `DbContextOutboxTests.Enqueue_When_SameEventEnqueuedTwiceBeforeSaving_Then_WritesOneRow`,
    `…EnqueueAsync_When_ReplayedHandlerResendsAStoredEvent_Then_SkipsItAndLeavesTheRowAlone`,
    `…EnqueueAsync_When_EventNotStored_Then_AddsIt`.
  - R2: `IdentifiedBehaviorTests.HandleAsync_When_CommandAlreadyProcessed_Then_ReturnsTypedDefaultWithoutRunningHandler`
    (red before the fix: `InvalidCastException : Unable to cast object of type
    'Mango.Core.Domain.ResultModel`1[System.Object]' to type 'Mango.Core.Domain.ResultModel`1[System.Boolean]'`),
    `…_When_ConcurrentCopyRecordedFirst_Then_ReturnsDefaultQuietly`,
    `…_When_NewCommand_Then_RecordsItBeforeRunningTheHandler`,
    `…TryCreateAsync_When_NoTransactionIsOpen_Then_Throws`,
    `PipelineRegistrationTests.AddServices_When_Registered_Then_IdentifiedBehaviorRunsInsideTheTransaction`
    (Orders.API.Tests and Products.API.Tests).
  - R3: `RabbitMQEventBusPublishTests.PublishAsync_When_NoQueueBound_Then_ThrowsWithoutRetryingSoTheOutboxRetries`,
    `…_When_NoQueueBoundForAnEventWithoutSubscribers_Then_CountsAsPublished`.
  - R4: `…_When_ConfirmNeverArrives_Then_RetriesEachAttemptAfterTheTimeout`,
    `…_When_CallerCancels_Then_StopsWaitingForTheBroker`,
    `OutboxProcessorTests.PublishPendingAsync_When_BrokerNeverConfirms_Then_CancelsThePublishAndRetriesLater`.
  - R5: `OutboxProcessorTests.PublishPendingAsync_When_ClaimsNeverReportAnOutcome_Then_MarksFailedAfterMaxAttempts`.
  - R6: `OutboxOptionsTests.AddOutbox_When_SettingWouldBreakTheRelay_Then_FailsValidation` (6 cases),
    `…_When_DefaultSettings_Then_PassValidation`.
  - R7: `OutboxProcessorTests.PruneAsync_When_FailedRowOutlivesContentRetention_Then_ClearsPayloadAndKeepsMetadata`.
- **Scratch Postgres for the review fixes (manual, not committed)** — container
  `rel-outbox-001-review-<random>` on a random host port, removed afterwards; AppHost not started:
  - Orders: old `AddOutbox` + two legacy rows → regenerated `MoveIntegrationEventLogToOutbox` →
    both rows `state 2`, `content` nullable, only `pk_outbox_messages` and
    `ix_outbox_messages_state_created_at`. `Down` with a redacted (NULL) payload restored both rows
    (`content = '{}'`), then re-applied cleanly. ShoppingCart, Products, Orchestrators: regenerated
    `AddOutbox` applied.
  - A temporary test (deleted before commit), also with `Npgsql.EnableLegacyTimestampBehavior` on:
    `TryCreateAsync`'s `INSERT … ON CONFLICT DO NOTHING` returns true then false; with two open
    transactions the second insert **blocks** until the first commits and then returns false, and
    that transaction stays usable; if the first rolls back the second returns true;
    `IdentifiedBehavior` on a duplicate returns a typed `ResultModel<bool>` without running the
    handler; `EnqueueAsync` inside a transaction skips a stored Id; a Failed row's payload is
    cleared after `FailedContentRetention` and its metadata kept.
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
- **Scratch Postgres, first round (manual, not committed)** — throwaway `pgvector/pgvector:pg18`
  container on a random port, removed afterwards; the AppHost was not started (index list here
  predates R8):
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
  `ba08222` (Orders), `c06220a` (Orchestrators), `ca85e1b` (docs, memory, ticket). Code-review
  fixes: `49717ae` (outbox + publisher: R1, R3–R8), `407cfbf` (`IdentifiedBehavior`: R2 + the
  duplicate-path cast bug), `dd00115` (docs, memory, ticket). Second-review fixes: `dbba544`
  (S2–S6), then the docs/memory/ticket commit after it.
- PRs: #52 (squash merge `3f28b2b`)
- Files: `src/Shared/Mango.Infrastructure/Outbox/*`, `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`,
  `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs`,
  `Products.API/Features/Products/ReserveProductStock.cs`,
  `Orders.API/Features/Orders/{CreateOrder,CancelOrder}.cs`, `Orders.API/Behaviours/TransactionBehavior.cs`,
  `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs`, each service's `Extensions/IServiceCollectionExtensions.cs`,
  `DbContext` and `Data/Migrations/`.
- Docs: `docs/EVENT_BUS.md` (Publishing Flow, Transactional outbox, Usage → Publishing),
  `docs/CHECKOUT_SAGA.md` (Reliable Publishing), `src/Shared/Mediator/README.md` (pipeline order),
  `.claude/rules/backend.md` (+ regenerated `.github/instructions/backend.instructions.md`),
  `.claude/skills/add-feature-slice/references/program-wiring.md`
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
- **Publisher confirms with tracking.** (First round counted a `basic.return` as published;
  superseded by review fix R3 below.)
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
  never deleted (their payload is cleared, see R7).

### Code review fixes (lead decision: fix on this branch before merge)
- **R1 (High) — idempotent enqueue.** `Enqueue` is a no-op when the Id is already tracked;
  new `EnqueueAsync` also skips an Id already stored in any state (`AnyAsync` inside the handler's
  open transaction) and never changes the stored row, so a Published row is never reset. Used by
  every handler a redelivery can replay: the orchestrator steps, `ReserveProductStock`, `CreateOrder`,
  `CancelOrder`. ShoppingCart keeps `Enqueue` (an HTTP request, a fresh event Id each time). Why:
  REL-SAGA-001 re-sends commands with deterministic Ids on replay; with a plain `Add` that becomes a
  23505 duplicate key (dead-lettered) or "already being tracked". **Limit:** once the first row is
  pruned (`PublishedRetention`, 1 day), a replay inserts and publishes the Id again — Orders and
  Products de-duplicate that through `IdentifiedBehavior`; **Payments does not** (no DB).
  Rejected: catching the duplicate-key error (aborts the Postgres transaction).
- **R2 (Medium) — `IdentifiedBehavior` inside the transaction.** Orders and Products now register
  Logging → Validation → Tx (Orders: `TransactionBehavior`) → Identified → handler. It records the
  processed message **before** running the handler, with `INSERT … ON CONFLICT DO NOTHING`
  (`ProcessedMessageRepository.TryCreateAsync`, table/column names from the EF model), inside the
  open transaction: the record commits with the command's changes and outbox rows, or not at all.
  A concurrent copy's insert blocks until the first transaction finishes, then inserts nothing and
  the behaviour returns the command's default result — acknowledged quietly: no exception, no
  aborted transaction, no EF error log, no dead letter, and the handler never runs twice. Rejected:
  insert after the handler and catch 23505 (Postgres aborts the transaction, EF logs an error per
  race, and the handler has already run). `TryCreateAsync` throws if no transaction is open, so a
  wrong registration order fails loudly instead of silently marking failed commands processed.
  The rule (`.claude/rules/backend.md`, regenerated Copilot mirror), the `add-feature-slice` wiring
  template and the Mediator README were updated to the new order.
  - **Duplicate-path bug (already on master, reported by the lead from DATA-CONC-001):**
    `IIdentifiedCommand.CreateDefaultResult()` returned `ResultModel<object>`, which cannot be cast to
    `ResultModel<bool>`/`ResultModel<Guid>`, so every redelivered command threw
    `InvalidCastException` and was dead-lettered. It now returns the command's own
    `ResultModel<T>` (built by `IIdentifiedCommand<T>`), typed `object`, and the behaviour casts that
    to `TResponse`. Red/green test recorded in the Session Log.
  - **DATA-CONC-001 interaction:** that branch detaches products on a concurrency conflict because
    `IdentifiedBehavior` used to call `SaveChangesAsync` on the same `DbContext` after the
    transaction. That later save no longer exists (the processed row is raw SQL, before the
    handler, never tracked), but the detach is still needed if their handler then saves a
    `StockReservationFailedEvent` to the outbox in the same context. A rows-affected conflict
    (`DbUpdateConcurrencyException`) leaves the Postgres transaction usable; a conflict raised as a
    database error (e.g. a CHECK constraint on stock) aborts it, and then the failure event cannot
    be saved in that transaction — the handler must throw and let redelivery retry instead.
- **R3 (Medium) — unroutable publishes are retried.** A `basic.return` now throws
  `UnroutableEventException` (channel kept); the bus pipeline does not retry it (a return is not a
  transport fault, and waiting would block every other publish), so the outbox keeps the row and
  retries with backoff until the consumer binds its queue. Explicit allowlist
  `EventBus:UnroutableEvents` (routing keys) for events nobody subscribes to; verified by reading
  every `AddSubscription` and every publisher: only `OrderCancelledEvent` (Orders.API) has no
  subscriber, so Orders' `appsettings.json` lists it. Rejected: an attribute on the event type
  (config sits with the publisher that knows its consumers).
- **R4 (Medium) — bounded, cancellable publishing.** `IEventBus.PublishAsync(event,
  CancellationToken cancellationToken = default)`; RabbitMQ passes the token to the semaphore wait,
  channel creation, exchange declare and `BasicPublishAsync`; Polly is retry (outer) + timeout
  (inner, `EventBus:PublishAttemptTimeout`, 30 s) per attempt; ServiceBus only compiles. The relay
  publishes with its stopping token linked to `OutboxOptions.PublishTimeout` (2 min), which also cuts
  the bus's own retries short. **Relationship:** `ClaimDuration` (5 min) must exceed `PublishTimeout`
  — enforced by validation (R6) — so a claim always outlives the publish it covers. The bus's own
  worst case (11 attempts × 30 s + ~3 min of delays ≈ 8.5 min) no longer matters to the outbox.
  Payments' direct publishes keep the default token.
- **R5 (Low) — attempts counted at the claim.** `Claim` increments `Attempts`; outcomes no longer
  do. A due row whose `Attempts` already reached `MaxAttempts` (only possible after claims that never
  reported an outcome) is marked Failed ("claimed N times without an outcome") instead of published.
- **R6 (Low) — settings validated.** `AddOutbox` uses `.Validate(o => o.IsValid(), …).ValidateOnStart()`:
  positive batch, attempts, intervals, retentions; `RetryMaxDelay >= RetryBaseDelay`;
  `ClaimDuration > PublishTimeout`.
- **R7 (Low) — payloads of old Failed rows cleared.** `content` is now nullable; the cleanup pass
  nulls it on Failed rows with `created_at` older than `FailedContentRetention` (7 days), keeping
  type, attempts and last error. `created_at` (not a new failed-at column) because it is indexed
  with `state` and a row fails within about an hour of creation.
- **R8 (Nit) — `ix_outbox_messages_transaction_id` dropped.** Nothing queries it; the column stays
  for reading by hand. The four unmerged migrations were deleted and regenerated (new timestamps),
  and Orders' in-place migration hand-edited again (also `content` → nullable; its `Down` fills
  redacted payloads with `'{}'` because the old table required one).
- **Skipped, with reasons:** `ExecuteDeleteAsync` for pruning — EF InMemory cannot run it and the
  batched load-and-delete is fine at this volume. Postgres-backed tests — TEST-INT-001 owns the
  harness; listed under Open Questions.

### Second code review fixes (review approved `49717ae` and `407cfbf`; lead decided these)
- **S1 — merge dependency (ticket/docs only).** See Risks: REL-OUTBOX-001 must merge after or
  with REL-SAGA-001. Recorded in `docs/EVENT_BUS.md` → "Known limits", `docs/CHECKOUT_SAGA.md` and
  the checkout-saga memory, which also qualify the earlier "replay does not republish" wording.
- **S2 — retried transactions start clean.** `TxBehavior` and Orders' `TransactionBehavior` call
  `ChangeTracker.Clear()` at the start of every execution-strategy attempt, inside the delegate and
  before `BeginTransactionAsync`. Before: if `COMMIT` failed transiently after `SaveChanges`, the
  retry re-ran the handler against tracked, already-decremented products (identity resolution) and
  a first-attempt `Added` outbox row could be saved beside the new one. `IDbFacadeResolver` gained
  `ChangeTracker` (every implementer is a `DbContext`, so nothing else changes). **Nothing
  legitimate is dropped:** every transactional command reaches `TxBehavior` from a fresh DI scope (a
  route or an integration handler; no caller touches the `DbContext` before `SendAsync`), no
  validator takes a `DbContext`, and `IdentifiedBehavior` now runs inside the delegate. The
  nested-transaction path (`CurrentTransaction != null`) does not clear. The `TxBehavior.cs` hunk is
  4 lines inside the delegate, away from the Debug log line SEC-PCI-001 edits.
- **S3 — publishing does not block threads.** The failed-attempt cleanup now `await`s
  `AbortAsync()` + `DisposeAsync()` (errors logged at Debug, never hiding the publish failure)
  instead of the sync `Dispose`, which ran `AbortAsync().GetAwaiter().GetResult()` on a thread-pool
  thread while holding `_publishSemaphore`. The per-attempt timeout moved out of Polly into the
  attempt, starting after the semaphore is acquired: waiting for another publish counts only
  against the caller's token. A timed-out attempt throws `TimeoutException` (retried); the Polly
  pipeline is retry-only.
- **S4 — processed messages keyed by Id alone.** `ExistsAsync(id)` (was `(id, name)`) and
  `INSERT … ON CONFLICT (id) DO NOTHING` (was an untargeted `ON CONFLICT`), matching the primary key.
  Names still come from the EF model — which matters: Products' table is `processed_message`
  (no `DbSet`), Orders' is `processed_messages`.
- **S5 — unroutable rows never become Failed.** `UnroutableEventException` moved to
  `EventBus.Abstractions` so the outbox can recognise it. Such a row goes back to Pending at
  `RetryMaxDelay`, its claim's attempt is given back (so neither `MaxAttempts` nor the
  abandoned-claim check can fail it), `last_error` says why, and each attempt logs a Warning with
  the event type. Rejected: a separate unroutable counter (no use for it; the warning is the signal).
- **S6 — Payments' direct publish is bounded:** a 60 s `CancelAfter` on a token linked with the
  handler's. Diff kept to the two publish lines plus three lines before them.
- **S7 skipped:** a long-running first copy can make its duplicate wait on the processed-message
  insert until the consumer times out and dead-letters it — noise, not loss. Recorded under Known
  limits.

## Gotchas
- `Enqueue` must come before the `SaveChangesAsync` that should carry it. Enqueued after the last
  save, the row is never written (nothing throws). The orchestrator relies on this ordering.
- Outbox PK is the event Id. Use `EnqueueAsync` in any handler a redelivery can replay; plain
  `Enqueue` only guards against the same Id tracked in the current unit of work, so a replay with a
  stored Id would fail the save with a duplicate key.
- `IEventBus.PublishAsync` now has an optional `CancellationToken`: Moq setups/verifies must pass
  `It.IsAny<CancellationToken>()` explicitly (expression trees cannot use optional arguments).
- `IdentifiedBehavior` must be registered after the transaction behaviour; registered first,
  `TryCreateAsync` throws "must be recorded inside the command's transaction".
- `ReserveProductStock`'s failure paths change no stock, so they call `SaveChangesAsync` themselves
  to write the failure event.
- EF InMemory has no transactions; the interceptor's transaction path is only exercised on a
  relational provider (scratch-Postgres run above).
- `dotnet ef` must be run with both `--project` and `--startup-project` from the repo root, or it
  picks up `docker-compose.dcproj` and fails.
- Regenerating the Orchestrator snapshot moved `CheckoutSagaState`'s entity name to its current
  namespace (`Mango.SagaOrchestrators` → `Mango.Orchestrators`): no schema change.

## Open Questions
- Follow-ups (not blocking): Payments outbox and de-duplication (needs a DB); merge Orders'
  `TransactionBehavior` into `TxBehavior` (REFACTOR-VSA-001); orchestrator consumer de-duplication now
  that delivery is explicitly at least once (REL-SAGA-001).
- Postgres-backed tests for TEST-INT-001 (each was checked by hand on a scratch database, see
  Verification evidence):
  - `OutboxProcessor_When_RelaysRaceOverTheSameRows_Then_EachRowIsPublishedOnce`
  - `OutboxInterceptor_When_TransactionCommits_Then_WakesRelayOnlyAfterCommit` and `…_When_RolledBack_Then_WritesNothing`
  - `MoveIntegrationEventLogToOutbox_When_AppliedToExistingRows_Then_MarksThemPublished` and `…_When_Reverted_Then_RestoresTheOldTable`
  - `ProcessedMessageRepository_When_TwoCopiesRace_Then_SecondWaitsAndReturnsFalse`
  - `DbContextOutbox_When_EnqueueAsyncInsideTransaction_Then_SkipsStoredId`
  - `TxBehavior_When_CommitFailsTransiently_Then_RetryAppliesTheCommandOnce` (Npgsql's real
    retrying strategy; the unit test uses a one-retry stand-in on EF InMemory)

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
- First-round evidence: build `108 Warning(s)`, `0 Error(s)`; tests 337 passed (Mango.Infrastructure 14,
  EventBus.RabbitMQ 7, ShoppingCart 19, Products 15, Orders 7, Orchestrators 13, Payments 2,
  Coupons 43, ChatAgent 217); format exit 0 on 51 files.
- Code review back: "merge after fixes". The lead decided to fix R1–R8 on this branch and added
  the master bug in `IdentifiedBehavior`'s duplicate path. Recorded under Decisions → Code review
  fixes. Red/green for the duplicate path:
  `IdentifiedBehaviorTests.HandleAsync_When_CommandAlreadyProcessed_Then_ReturnsTypedDefaultWithoutRunningHandler`
  failed on the unfixed behaviour with `System.InvalidCastException : Unable to cast object of type
  'Mango.Core.Domain.ResultModel`1[System.Object]' to type 'Mango.Core.Domain.ResultModel`1[System.Boolean]'`
  and passes after. Re-verified (see Verification evidence): build 108/0, tests 359 passed, format
  exit 0, no pending model changes, harness OK. Scratch Postgres container on a random port with a
  unique name, removed afterwards. Not pushed.
- Review-fix evidence (before the second review): build `108 Warning(s)`, `0 Error(s)`; tests 359
  passed (Mango.Infrastructure 31, EventBus.RabbitMQ 10, ShoppingCart 19, Products 16, Orders 8,
  Orchestrators 13, Payments 2, Coupons 43, ChatAgent 217); format exit 0 on 47 files.
- Second review approved `49717ae` and `407cfbf` with no regressions; the lead decided S1–S6 and
  the S7 skip, recorded under Decisions → Second code review fixes. Red/green for S2: with the
  `ChangeTracker.Clear()` line removed,
  `TxBehaviorTests.HandleAsync_When_ExecutionStrategyRetriesAFailedAttempt_Then_RetryStartsWithACleanChangeTracker`
  failed with `(await check.Products.SingleAsync()).Stock should be 6 but was 2` (stock taken
  twice); it passes with the fix. Scratch Postgres (`rel-outbox-001-review2-<random>`, random port,
  removed afterwards): `ON CONFLICT (id)` insert returns false for the same Id under another type
  name, and a racing second transaction still waits for the first and then returns false.
  Re-verified (see Verification evidence). Not pushed.

### 2026-12-29
- #52 merged on 2026-12-05 as `3f28b2b`. Ticket completed. No run is recorded for manual checks 2 (broker down mid-checkout) and 3 (failed save)
  against the running AppHost; unit tests cover both paths.
