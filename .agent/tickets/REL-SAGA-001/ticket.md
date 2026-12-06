---
id: REL-SAGA-001
kind: bug
status: completed
priority: high
createdUtc: 2026-12-04T17:24:32Z
updatedUtc: 2026-12-05T03:45:09Z
completedUtc: 2026-12-05T02:58:19Z
tags: [checkout-saga, idempotency, rabbitmq, payments, reliability]
---

# REL-SAGA-001 — Make the checkout saga and payments idempotent

## Plan
*Approved by the user before Step 2 starts.* The user asked for this ticket to be implemented
directly, so the plan below was written and carried out without a pause for approval.

### Repro
Verified by reading `master` at `194aba7` (no AppHost run: parallel agents share ports and Docker).

1. Deliver the same `CartCheckedOutEvent` twice (a RabbitMQ redelivery), or publish two for the same
   cart (a double-submitted checkout). `CheckoutSagaOrchestrator.StartAsync` creates a saga with
   `Id = Guid.NewGuid()` both times and publishes two `CreateOrderCommand`s with different ids:
   two orders, two stock reservations, two charges. Expected: one saga, one order, one charge.
2. Deliver any later event twice, e.g. `PaymentFailedEvent`. The handler never looks at the saga's
   status, so it publishes `ReleaseProductStockCommand` and `CancelOrderCommand` again.
   `IntegrationEvent` gives each publish a new `Id`, so Products' processed-message table does not
   recognise the second release and stock is released twice. Expected: the second delivery is a
   no-op.
3. Type `throw-fake-exception` into any checkout field. `RabbitMQEventBus.OnMessageReceived`
   throws for every message whose body contains that text, so the checkout is dead-lettered.

### Root cause
- `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs:29`: a new saga id per delivery and no
  check for an existing saga for the cart or the event.
- Every `On*Async` handler loads the saga and overwrites `StatusId` unconditionally; no expected
  state, no concurrency token, so two concurrent deliveries both "win".
- Commands are built with the `IntegrationEvent` default `Id = Guid.NewGuid()`, so downstream
  `IdentifiedBehavior` de-duplication (Orders, Products) never fires on a republish.
- Payments.API has no database and no duplicate check; it relies entirely on receiving each payment
  command once.
- `EventBus.RabbitMQ/RabbitMQEventBus.cs:315`: a test hook in production code that reacts to
  user-typeable text.

### Fix
*Updated at the merge with master's outbox: commands are enqueued, not published, and commit with
the saga's status; a replay enqueues nothing (items 1 and 2 describe the pre-merge re-publish). See
Decisions → Merge with master.*

1. **Saga start** (`Mango.Orchestrators`): store the source event id on the saga state
   (`SourceEventId`; `CartId` is already stored). A saga already started by the same event and
   still `Started` gets its `CreateOrderCommand` re-published (review fix 1); further on, the
   event is ignored. Otherwise `ISagaRepository.TryStartAsync` refuses a start when a saga already
   exists for the same event id, or a running or completed saga exists for the same cart (review
   fix 2: only failed sagas allow a retry). Two unique indexes back it so a race between replicas is
   safe: `source_event_id`, and `cart_id` filtered to non-failed statuses and non-NULL
   `source_event_id`. A refused start is logged and acknowledged.
2. **State guards:** each handler moves the saga only from the state its step expects
   (`Started → OrderCreated → StockReserved → Completed | PaymentFailed`,
   `OrderCreated → StockReservedFailed`), saving the new state **before** publishing. A saga
   already in the state the step produces is a replay: the same commands are re-published with
   the same ids and nothing is saved (review fix 1). Any other state is logged at Information and
   acknowledged with no side effect.
3. **Concurrency:** `xmin` concurrency token on `CheckoutSagaState`. On
   `DbUpdateConcurrencyException` the repository forgets its stale copy and the orchestrator
   reloads and re-evaluates the guard, at most 3 attempts.
4. **Deterministic command ids:** a name-based (RFC 4122 version 5) GUID with the saga's
   `CorrelationId` as namespace and a fixed step name (`create-order`, `reserve-stock`,
   `create-payment`, `complete-order`, `cancel-order`, `release-stock`). `IntegrationEvent.Id`
   already has a public setter, so the event bus needs no change.
5. **Payments:** stays stateless. The simulated charge only logs the `CorrelationId` as the
   idempotency key a real provider call must pass (wording corrected in review fix 3).
6. **Hook:** deleted. Nothing in `src/`, `tests/` or `tests/e2e` needs it except the SEC-LOG-001
   unit test that proved the hook's message carried no card data; that test is replaced by one that
   proves a body containing the text is handled normally.
7. **Migration:** one small Orchestrator migration (column, two indexes, `xmin` mapping).

### Regression test
`tests/Services/Mango.Orchestrators.Tests/Sagas/CheckoutSagaOrchestratorTests.cs` (mocked bus +
repository): duplicate start, every event delivered twice, out-of-order events, concurrency retry.
`tests/Services/Mango.Orchestrators.Tests/Repositories/SagaRepositoryTests.cs` (EF InMemory): the
existence checks in `TryStartAsync`. `tests/Services/Mango.Orchestrators.Tests/Sagas/SagaCommandIdTests.cs`:
determinism and the RFC 4122 test vector. `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusTests.cs`:
the hook is gone. The partial unique index needs real Postgres: manual steps below.

### Risks and open questions
- **Save, then publish** was not atomic on this branch alone. Since the merge with master
  (REL-OUTBOX-001), a step's status and commands commit in one `SaveChangesAsync`; see Decisions →
  Merge with master.
- **`CreatePaymentCommand` delivered twice** (a relay retry after a lost publisher confirm, or a
  dead-letter replay in Payments) charges again in the simulation: Payments has no de-duplication.
  Since the merge, a replayed `StockReservedEvent` or the loser of a race enqueues nothing.
- **Migration conflicts:** SEC-PCI-001 and REL-OUTBOX-001 also add Orchestrator migrations. The
  `SagaDbContextModelSnapshot.cs` must be regenerated at merge (`dotnet ef migrations add` on top of
  the merged branch, or hand-merge the snapshot and keep each migration's `Up`/`Down`).
- **Existing data:** the cart index filter includes `source_event_id IS NOT NULL`, so rows from
  before this migration (NULL) are left out and duplicates the old code created cannot stop the
  index from building. The migration changes no data. Legacy rows still count in the app-level
  pre-check.
- **Failed statuses** are listed once (`CheckoutSagaState.FailedStatuses`) and the index filter
  is built from that list; adding a failure status changes the model and needs a migration.
- **Migration edited in place after the first push.** Review fix 2 (`24e400e`) changed
  `20261204172753_AddSagaIdempotency` after the branch had been pushed once. The first version
  built the cart index as `status_id NOT IN (4, 6, 7, 8)` and ran a data clean-up that closed older
  unfinished duplicates as `Failed`. A database that applied that version keeps both: EF sees the
  migration id as applied and never runs the new `Up`. Remedy on such a database (revised in the
  review follow-ups): replace the index by hand, in one transaction, so a failure keeps the old one:
  ```sql
  -- Rows that would block the new index; resolve them by hand first.
  SELECT cart_id, count(*) FROM checkout_saga_states
  WHERE status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL
  GROUP BY cart_id HAVING count(*) > 1;

  BEGIN;
  DROP INDEX ix_checkout_saga_states_cart_id;
  CREATE UNIQUE INDEX ix_checkout_saga_states_cart_id ON checkout_saga_states (cart_id)
      WHERE status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL;
  COMMIT;
  ```
  Do **not** roll back with `dotnet ef database update 20260206121627_Init` any more: since the
  merge it also runs `AddOutbox`'s `Down`, which drops `outbox_messages` and every unsent command in
  it. Rows the old clean-up closed stay `Failed`. As far as the lead knows, no database has applied
  the first version.
- ~~**Replay limits**~~ — superseded by the merge with master (Decisions → Merge with master): the
  outbox, publisher confirms and the Polly fix landed with REL-OUTBOX-001, a replay now enqueues
  nothing, and `IdentifiedBehavior` records inside the transaction, so the one-replica limit is
  gone. Kept for history: replay recovery only covers a publish
  that throws. A message lost after `PublishAsync` returns needs publisher confirms plus the outbox
  (REL-OUTBOX-001). REL-OUTBOX-001 also replaces Polly's synchronous `Execute` overload in
  `RabbitMQEventBus.PublishAsync`; until then, async publish failures are not retried. Duplicate
  commands are safe only with one consumer replica and dispatch concurrency 1, because
  `IdentifiedBehavior` checks and records processed messages outside the handler's transaction.

### Deploy step
Follow `docs/CHECKOUT_SAGA.md` → "Before deploying": it is the maintained version (rewritten for
the outbox at the merge with master, where a replay re-sends nothing), and it covers the
orchestrator's dead-letter queue `orders-domain.queue.dlx` (fanout exchange
`orders-domain.events.dlx`, from `EventBus:SubscriptionClientName` = `orders-domain.queue` in
`src/Services/Mango.Orchestrators/appsettings.json`) and how to apply the migration. The pre-merge
version of this step said a replay re-publishes the cancel; that is no longer true.
- **Expected merge conflicts:** `SagaDbContextModelSnapshot.cs` (SEC-PCI-001, REL-OUTBOX-001);
  `CheckoutSagaOrchestrator.cs` `OnStockReservedAsync` (SEC-PCI-001 changes the
  `CreatePaymentCommand` arguments next to the new `Id` initialiser); the `CardNumber`/`CVV`
  initialisers in `CheckoutSagaOrchestratorTests.cs` must follow SEC-PCI-001's new event shape;
  `ProcessPayment.cs` handler body (SEC-PCI-001); `RabbitMQEventBus.cs` `OnMessageReceived`
  (REL-OUTBOX-001 publisher confirms, different method); `docs/CHECKOUT_SAGA.md`.

### Follow-ups (not in this ticket)
- **Payments processed-message store:** Payments.API cannot recognise a redelivered or
  re-published `CreatePaymentCommand` (it has no database), and the simulated charge only logs the
  idempotency key, so nothing stops a second charge. The backlog's original step 4 (unique
  constraint on `CorrelationId`/`OrderId`, return the earlier result) belongs there.
- Tracked as **REL-PAY-001** (`.agent/tickets/REL-PAY-001/ticket.md`, spec `specs/payment-idempotency/`), opened 2026-12-05.
- **Outbox (REL-OUTBOX-001):** makes save-then-publish atomic, so a command cannot be lost between
  the save and the publish. Publisher confirms and the Polly async `ExecuteAsync` fix come with it.
- **Processed-message write inside the transaction:** `IdentifiedBehavior` (Orders.API,
  Products.API) checks `ExistsAsync` before the handler and writes the processed row in a separate
  `SaveChangesAsync` after the handler's transaction commits. Write the row inside the same
  transaction with `INSERT ... ON CONFLICT DO NOTHING`, and treat "0 rows inserted" as already
  processed. A parallel duplicate (more replicas, or dispatch concurrency above 1) or a crash
  between commit and record can then no longer run the handler twice. Not done here: the lead
  ruled out changing `IdentifiedBehavior.cs` on this branch.
- **Postgres-backed tests (TEST-INT-001, Testcontainers).** Skipped here by the review's
  instruction. Add to `tests/Services/Mango.Orchestrators.Tests` against a real
  `sagaorchestratorsdb` migrated with `AddSagaIdempotency`:
  - `TryStartAsync_When_RacingInsertForSameSourceEventHitsUniqueIndex_Then_ReturnsFalseAndClearsTracker`:
    insert a row with the same `source_event_id` from a second `SagaDbContext` after the pre-check
    (or skip the pre-check by seeding between the check and the save); expect `false`, one row, and
    an empty change tracker.
  - `TryStartAsync_When_RacingInsertForSameCartHitsPartialIndex_Then_ReturnsFalse`: the same race
    with a different event id and the same `cart_id`, the first row in `Started` or `Completed`.
  - `CartIdIndex_When_EarlierSagaFailed_Then_AllowsSecondRowForCart`: statuses 4, 6 and 8 each
    allow a second row for the cart; 0, 2, 3 and 7 raise 23505 on `ix_checkout_saga_states_cart_id`.
  - `CartIdIndex_When_RowsHaveNoSourceEventId_Then_DuplicatesAreAllowed`: two legacy rows (NULL
    `source_event_id`, status 0) for one cart insert fine.
  - `SaveAsync_When_RowChangedSinceRead_Then_ThrowsConcurrencyExceptionAndNextGetAsyncSeesNewStatus`:
    load the saga in context A, update it in context B, save A; expect
    `DbUpdateConcurrencyException`, then `GetAsync` on A returns B's status.
  - `OnPaymentSucceededAsync_When_TwoDeliveriesRace_Then_OneTransitionAndBothPublishSameId`: two
    orchestrators on two contexts, `Task.WhenAll`; expect one `Completed` save and the same command
    id from both.
- ~~Outbox (REL-OUTBOX-001)~~ and ~~processed-message write inside the transaction~~: both landed
  on master with REL-OUTBOX-001 (its review fix R2) and are merged into this branch.
- `CompleteOrderCommandHandler` in Orders.API uses the `OrderId` as the processed-message id rather
  than the command id; still idempotent per order, left as is (documented in
  `docs/CHECKOUT_SAGA.md`).

### Manual verification of the indexes against real Postgres
Not automated: Testcontainers belongs to TEST-INT-001, and the AppHost must not run while parallel
agents share ports. With the AppHost running from this branch (the orchestrator migrates on start),
open `sagaorchestratorsdb` with `psql` from the Postgres container and run:

```sql
-- 1. Schema: both indexes exist, the cart index is partial.
SELECT indexname, indexdef FROM pg_indexes WHERE tablename = 'checkout_saga_states';
-- expect ix_checkout_saga_states_cart_id ...
--   WHERE ((status_id <> ALL (ARRAY[4, 6, 8])) AND (source_event_id IS NOT NULL))
-- and ix_checkout_saga_states_source_event_id (unique, full).

-- 2. A second running saga for one cart is refused.
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 0);
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 2);
-- expect: ERROR 23505 duplicate key value violates unique constraint "ix_checkout_saga_states_cart_id"

-- 3a. A completed saga still blocks its cart.
UPDATE checkout_saga_states SET status_id = 7 WHERE user_id = 'manual';
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 0);
-- expect: ERROR 23505 ... "ix_checkout_saga_states_cart_id"

-- 3b. Once the first has failed, the cart may start again.
UPDATE checkout_saga_states SET status_id = 8 WHERE user_id = 'manual';
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 0);
-- expect: INSERT 0 1

-- 4. The same source event id is refused whatever the status.
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
SELECT gen_random_uuid(), gen_random_uuid(), source_event_id, 'manual', now(), '{}', 7
FROM checkout_saga_states WHERE user_id = 'manual' LIMIT 1;
-- expect: ERROR 23505 ... "ix_checkout_saga_states_source_event_id"

-- 4b. Legacy rows (no source_event_id) are outside the cart index.
INSERT INTO checkout_saga_states (id, cart_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000bb', 'manual', now(), '{}', 0),
       (gen_random_uuid(), '00000000-0000-0000-0000-0000000000bb', 'manual', now(), '{}', 0);
-- expect: INSERT 0 2

-- 5. xmin moves on every update (the concurrency token).
SELECT xmin FROM checkout_saga_states WHERE user_id = 'manual' AND source_event_id IS NOT NULL AND status_id = 0;
UPDATE checkout_saga_states SET updated_date = now() WHERE user_id = 'manual' AND source_event_id IS NOT NULL AND status_id = 0;
SELECT xmin FROM checkout_saga_states WHERE user_id = 'manual' AND source_event_id IS NOT NULL AND status_id = 0;  -- expect a different value

-- Clean up.
DELETE FROM checkout_saga_states WHERE user_id = 'manual';
```

End to end: `tests/e2e/tests/checkout-health.spec.ts` ("the saga records how far each checkout
got") drives a full checkout and a stock failure through the saga; both must still pass, and the
orchestrator log should show no "ignoring" or "replayed" line for a single checkout.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior — by reading `master` (Repro above);
        captured as 27 new orchestrator tests that fail against master's orchestrator (Step 2)
  - [x] Identify root cause — Root cause above
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — the user asked for direct implementation without an
        approval pause (Session Log, 2026-12-05)
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s) — `acba57c` (saga), `dcee870` (payments),
        `aa1b33c` (hook)
  - [x] Add or update a regression test that fails before the fix and passes after — with
        master's `CheckoutSagaOrchestrator.cs` swapped in:
        `Failed!  - Failed:    27, Passed:    24, Skipped:     0, Total:    51` (all 27 new
        orchestrator tests red, the 2 original ones green); with master's `RabbitMQEventBus.cs`:
        `Failed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3`
        (`OnMessageReceived_When_BodyContainsFormerFaultHookText_Then_HandlesMessageNormally`).
        Both green after the fix.
  - [x] Code review fixes (2026-12-05) — replay re-publishes (1), completed saga blocks its cart
        (2), Payments key wording (3), CompleteOrder keying in the doc (4); see Decisions → Review
        fixes. Red checks:
        - pre-review `CheckoutSagaOrchestrator.cs` (HEAD before the fix) swapped in:
          `Failed!  - Failed:    13, Passed:    48, Skipped:     0, Total:    61` (the replay,
          redelivery-after-failed-publish, re-publish-on-race and `StartAsync` replay tests)
        - the old "not terminal" cart rule put back in `SagaRepository.TryStartAsync`:
          `Failed!  - Failed:     2, Passed:    59, Skipped:     0, Total:    61`
          (`TryStartAsync_When_CartHasRunningOrCompletedSaga_Then_ReturnsFalse(status: Completed)`,
          `StartAsync_When_RefusedEventReplayedAfterCartsSagaCompleted_Then_StartsNoSecondSaga`)
        - all green after the fix.
  - [x] Merge `origin/master` (`3f28b2b`, REL-OUTBOX-001 transactional outbox) and make both designs
        hold — Decisions → Merge with master; evidence in Session Log (2026-12-05, merge)
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — first round: 352 passed, 0 failed.
        After the review fixes, `dotnet test MangoAspire.sln`: 362 passed, 0 failed
        (EventBus.RabbitMQ.Tests 3, Payments.API.Tests 2, Coupons.API.Tests 43,
        Mango.Orchestrators.Tests 61, Orders.API.Tests 6, Products.API.Tests 13,
        ShoppingCart.API.Tests 17, ChatAgent.App.Tests 217), e.g.
        `Passed!  - Failed:     0, Passed:    61, Skipped:     0, Total:    61, Duration: 3 s - Mango.Orchestrators.Tests.dll (net11.0)`.
        No frontend change.
  - [x] Zero compiler warnings (fix-warnings) — `dotnet build MangoAspire.sln --no-incremental`
        (both rounds): `108 Warning(s)`, `0 Error(s)`; per project identical to baseline, none in a
        touched project (Mango.Orchestrators, Payments.API, EventBus.RabbitMQ and their tests).
        `dotnet format MangoAspire.sln --verify-no-changes --include <changed .cs files>`: exit 0
        (15 files in round one, the 11 changed in the review round).
        `dotnet ef migrations has-pending-model-changes` (SagaDbContext): `No changes have been made
        to the model since the last migration.`
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/CHECKOUT_SAGA.md`: new Idempotency
        section; Saga State Persistence now shows the real `CheckoutSagaState`
  - [x] Conventional commit created — `acba57c`, `dcee870`, `aa1b33c`, `85069c0` (docs), plus the
        review-fix commit `fix(checkout-saga): re-publish step commands on replay (REL-SAGA-001)`
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious —
        `.agent/memory/domains/checkout-saga.md` → Idempotency (REL-SAGA-001); the stale "Known doc
        drift" note is gone because the doc is fixed. `scripts/sync-agent-harness.ps1 -Check`:
        `harness check: OK`
- [x] **Step 5 — Review follow-ups (code review of `d57fa84`; PR #53 merged as `bb6706f`)**
  - [x] I1: lost-race translation limited to named constraints — `SaveAsync` only
        `pk_outbox_messages`, `TryStartAsync` only the saga's two unique indexes, names read from
        the EF model; dead insert branch in `SaveAsync` removed
  - [x] M1/M2: ticket's Deploy step points to the doc; Replay limits marked superseded; rollback
        remedy replaced with hand-written DDL
  - [x] M3/M6: `docs/CHECKOUT_SAGA.md` (dead-letter wording, `FailedContentRetention`, idempotent
        migration script) and the spec's constraints
  - [x] M4: TryStartAsync 23505 tests, InMemory retry test with the real repository and outbox,
        test comments no longer overclaim
  - [x] M5: spec outcome says one charge per saga from the orchestrator
  - [x] Verification and spec ACs (AC-9 reworded, AC-15 to AC-19 appended) — Session Log
        (2026-12-05, review follow-ups)

## Links
- Branch: `fix/REL-SAGA-001-idempotent-saga` (from `origin/master` at `194aba7`; master has since
  gained `7629d78` LOW-STOCK-001, which touches none of these files)
- Commits: `acba57c` fix(checkout-saga), `dcee870` fix(payments), `aa1b33c` fix(eventbus),
  `85069c0` docs(checkout-saga), `24e400e` review fix, `55bfccd` docs; after the merge with master:
  `f3fa1f2` (merge), `23202cc` fix(checkout-saga), `1fe4c56` docs(checkout-saga), `b6b7d79`
  docs(specs), then the ticket update
- PRs: #53 (merged as `bb6706f`); review follow-ups #59 (merged as `eba5489`)
  (from `bb6706f`), no PR opened by instruction
- Spec: [specs/saga-idempotency/](../../../specs/saga-idempotency/spec.md) (written after
  implementation, at the merge)
- Files:
  - `src/Services/Mango.Orchestrators/`: `Sagas/CheckoutSagaOrchestrator.cs`,
    `Sagas/SagaCommandId.cs` (new), `Repositories/ISagaRepository.cs`,
    `Repositories/SagaRepository.cs`, `Entities/CheckoutSagaState.cs`, `Data/SagaDbContext.cs`,
    `Data/Migrations/20261204172753_AddSagaIdempotency.cs` + `.Designer.cs` (new),
    `Data/Migrations/SagaDbContextModelSnapshot.cs`
  - `src/Services/Payments.API/Features/ProcessPayment.cs`
  - `src/EventBus.RabbitMQ/RabbitMQEventBus.cs`
  - `tests/Services/Mango.Orchestrators.Tests/`: `Sagas/CheckoutSagaOrchestratorTests.cs`,
    `Sagas/SagaCommandIdTests.cs` (new), `Repositories/SagaRepositoryTests.cs` (new)
  - `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusTests.cs`
- Docs: `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md` (Known limits → merge order),
  `specs/saga-idempotency/spec.md`, `specs/saga-idempotency/acceptance-criteria.md`,
  `specs/saga-idempotency/test-plan.md`
- Memory: `.agent/memory/domains/checkout-saga.md`

## Decisions
- **Saga key:** the saga keeps a random `Id` (= `CorrelationId`) and gains `SourceEventId`, with
  two unique indexes: `source_event_id` (full) and `cart_id` filtered to non-failed statuses and
  non-NULL `source_event_id` (filter revised in review fix 2; it was "non-terminal").
  Rejected: making the saga `Id` the event id (covers redelivery but not a double-submit, which
  publishes two events); a full unique index on `cart_id` (would block a retry after a failed saga
  whose cart deletion did not commit). The full index on `source_event_id` was added on top of the
  brief because the cart index alone lets a *late* redelivery start a second saga once the first
  has finished.
- **`SourceEventId` is nullable, no backfill.** Existing rows predate it; backfilling from
  `ContextData` JSON would couple this migration to SEC-PCI-001's scrub of that column.
  Postgres allows many NULLs under a unique index.
- **Existing duplicates (revised in review fix 2):** first round, the migration closed all but the
  newest *unfinished* saga per cart as legacy `Failed` (6). Once `Completed` also blocks a cart,
  that clean-up would have to mark completed, charged orders as failed. Instead the cart index
  filter adds `source_event_id IS NOT NULL`, so legacy rows are outside it and the migration
  changes no data. Rejected: closing duplicates as `Failed` (misreports completed orders); a new
  `Superseded` status (enum, health dashboard and SPA changes); deleting rows (loses history).
- **Repository API:** `TryStartAsync` (existence check + insert + unique-violation catch) in the
  repository, guards and retry in the orchestrator. Keeps the Postgres-specific code in the one
  sanctioned repository and the state logic unit-testable with a mocked repository.
- **Save before publish** in every handler, including `OnPaymentFailedAsync` (which used to publish
  first). The save is what claims the transition. Rejected: publish first (a lost race would
  publish, and the saga could still fail to save). First round, a publish failure after the save
  stranded the saga; review fix 1 makes a replay re-publish, see below.
- **Concurrency retry:** `MaxTransitionAttempts = 3`, no delay. A conflict on one saga row means a
  concurrent delivery; after one reload the guard almost always stops it. On the third conflict
  the exception propagates and the message is dead-lettered.
- **Stale entity after a conflict:** `SagaRepository.SaveAsync` clears the change tracker before
  rethrowing; without it, EF's identity resolution returns the same stale tracked instance on
  reload and the retry could never see the winner's status.
- **Command ids:** RFC 4122 version 5 with the `CorrelationId` as namespace and the step name
  as name (`create-order`, `reserve-stock`, `create-payment`, `complete-order`, `cancel-order`,
  `release-stock`). `IntegrationEvent.Id` already has a public setter, so the event bus is
  untouched. `cancel-order` is shared by both compensation paths on purpose: an order is cancelled
  at most once per saga. Rejected: `Guid.CreateVersion7` (not deterministic); hashing with SHA-256
  (no standard version); putting the helper in `EventBus` (only the saga needs it, and
  REL-OUTBOX-001 is editing that project).
- **Payments:** no database (as briefed). The idempotency key is a local variable logged next to
  the simulated call, so the code shows where a real provider call would pass it. Nothing passes it
  anywhere yet (review fix 3 corrected the wording).
- **Hook:** deleted outright. `grep -rn "throw-fake-exception"` over `src/`, `tests/` (including
  `tests/e2e`), `scripts/` and `docs/` found only the hook itself, one unit test in
  `tests/EventBus.RabbitMQ.Tests` and audit/ticket prose. Rejected: keeping it behind a config flag
  (nothing needs it). The unit test is replaced by one proving a body containing the text is handled
  normally; `OnMessageReceived_When_HandlerThrows_Then_LogsOmitCardData` still proves the failure
  path's logging is clean.
- **No spec** at first: a bug ticket with no new user-facing behaviour (implement-ticket Step 1).
  Superseded at the merge: specs are becoming mandatory for bug tickets, so
  `specs/saga-idempotency/` was written after implementation.
- **Branch base:** kept at `194aba7` rather than rebasing on `7629d78`; that commit touches none
  of these files.

### Review fixes (code review, 2026-12-05)
1. **(Critical) Replay re-publishes instead of being dropped.** A saga already in the status a step
   produces is a replay: `TransitionAsync` returns it unchanged and the handler publishes the same
   commands with the same deterministic ids, with no second save. `StartAsync` first calls
   `FindBySourceEventIdAsync`; a saga for the same event still in `Started` gets its
   `CreateOrderCommand` re-published, later statuses ignore the event. Compensation is covered by
   the same rule: a replayed `PaymentFailedEvent` / `StockReservationFailedEvent` on a
   `PaymentFailed` / `StockReservedFailed` saga re-publishes release-stock and cancel-order. The
   saga is now at-least-once; safe for Orders and Products, which de-duplicate on the stable ids
   (`IdentifiedBehavior`; `CompleteOrderCommand` on the `OrderId`). **For `CreatePaymentCommand` it
   is only as safe as Payments' de-duplication, which does not exist yet (tracked follow-up):** a
   replayed `StockReservedEvent`, or the loser of a concurrent delivery, charges again in the
   simulation. The loser of an `xmin` race now re-publishes too, rather than staying silent.
   Rejected: telling "lost a race" apart from "previous publish failed" (not knowable without an
   outbox); re-publishing for any later status (a replay after the saga moved on would resend
   commands for a step that is already answered). The Polly `_pipeline.Execute(async …)` misuse in
   `RabbitMQEventBus.cs` is left to REL-OUTBOX-001, as instructed.
2. **(Low) Completed blocks the cart.** `CheckoutSagaState.TerminalStatuses` became
   `FailedStatuses` (`StockReservedFailed`, `Failed`, `PaymentFailed`). `TryStartAsync` refuses a
   start when the cart has any saga not in that list, and the partial index filter matches:
   `status_id NOT IN (4, 6, 8) AND source_event_id IS NOT NULL`. A refused double-submit replayed
   after the first saga completes is still refused. A completed checkout deletes its cart, so this
   never blocks a genuine new checkout. The unmerged `AddSagaIdempotency` migration was edited in
   place (filter in `Up`, Designer and snapshot; the data clean-up removed) rather than adding a
   second migration; `has-pending-model-changes` confirms the snapshot matches.
3. **(Low) Payments wording.** The code comment and `docs/CHECKOUT_SAGA.md` now say the key is
   only logged; a real provider call must pass it.
4. **(Nit) CompleteOrder keying.** `docs/CHECKOUT_SAGA.md` has a table of what each consumer
   de-duplicates on: `CompleteOrderCommand` on the `OrderId`. Orders.API code untouched.
- **Skipped:** Postgres-backed tests for the unique-violation catch, the partial index and the
  `xmin` reload (Testcontainers belongs to TEST-INT-001). The exact tests are listed under
  Follow-ups.

### Follow-up review notes (2026-12-05, `24e400e` approved)
Docs and ticket only. No code changed; `RabbitMQEventBus.cs` and `IdentifiedBehavior.cs`
untouched, as instructed. Two details in the notes were checked against the code and corrected:
- The notes said master's `OnStockFailedAsync` saved `Failed`. Master at `194aba7` saves
  `StockReservedFailed` before publishing, and a replay on such a saga re-publishes the cancel.
  Only code from before CHECKOUT-HEALTH-001 (`3a19370`) saved `Failed`, and only those sagas drop
  the replay. The deploy step says so.
- The notes said the order stays "Pending". Orders.API has no such status: an order is created
  `Processing` (`Orders.API/Enums/OrderStatus.cs`), so the docs say `Processing`.
- Added a `CartCheckedOutEvent` bullet to the deploy step (legacy sagas have no
  `source_event_id`), which the notes did not ask for, because a replayed old checkout can now
  start a new saga.

### Merge with master (REL-OUTBOX-001, 2026-12-05)
Master (`3f28b2b`) merged the transactional outbox before this PR. Merged with `git merge`, no
rebase. Conflicts: `docs/CHECKOUT_SAGA.md`, `SagaDbContextModelSnapshot.cs`, `SagaDbContext.cs`,
`CheckoutSagaOrchestrator.cs`; `CheckoutSagaOrchestratorTests.cs` auto-merged but did not compile.
- **Composition.** Each step enqueues its commands (`IOutbox.EnqueueAsync`, deterministic ids) and
  *then* saves: `TransitionAsync` takes the step's enqueue as a delegate and calls it inside its
  retry loop, after the guard and before `SaveAsync`. `StartAsync` enqueues `CreateOrderCommand`
  before `TryStartAsync`. Status and commands commit in one `SaveChangesAsync` (shared scoped
  `SagaDbContext`), so "state saved but commands lost" can no longer happen.
- **Replay = no-op (changes review fix 1).** A saga already in the step's result status, or a
  `CartCheckedOutEvent` whose saga exists, is logged and acknowledged; nothing is enqueued or saved.
  Why: the commands were committed with that status, and the relay retries them until the broker
  confirms, so at-least-once delivery of commands is the outbox's job now. Re-enqueueing would be a
  no-op while the outbox row exists (`EnqueueAsync` skips a stored Id in any state, `Failed`
  included, so it would not rescue a failed row either), and after the Published row is pruned
  (1 day) it would re-send an already-confirmed command: a second charge in Payments, which does
  not de-duplicate, and for sagas from before this PR a command whose original had a random id, so
  no consumer could recognise it. Rejected: keep re-enqueueing (no gain, those two risks);
  re-enqueue only for sagas without an outbox row (needs a query per replay to rescue only
  pre-outbox sagas, which the deploy note handles by hand).
- **No stale state between attempts.** A failed save leaves nothing behind: `SagaRepository.SaveAsync`
  clears the change tracker on a lost race (the stale saga *and* that attempt's `Added` outbox
  rows), the retry reloads, and a transition that is still due enqueues again.
  `TryStartAsync` now also clears the tracker when its pre-check refuses a start, so the
  `CreateOrderCommand` enqueued for it is never written by a later save in the same scope.
- **Same-step race = lost race.** Two deliveries of the same step both read the old status, and
  both enqueue the same deterministic command id before either commits. Checked on a scratch
  Postgres 16: the loser's `SaveChanges` does not throw `DbUpdateConcurrencyException`, it throws
  `DbUpdateException` <- `PostgresException 23505` on `pk_outbox_messages`, which bypassed the
  `xmin` retry and would dead-letter the loser. `SaveAsync` now rethrows a unique violation as
  `DbUpdateConcurrencyException` (after clearing the tracker), so the loser reloads, sees the
  replay and returns normally. On the update path the only unique key a saga save can hit is the
  outbox id, and that collides only when a concurrent transaction committed the same step.
  Rejected: catching it in the orchestrator (Npgsql types belong in the one repository); explicit
  transaction with two saves to force the `UPDATE` first (widens `ISagaRepository`, changes
  master's one-save design).
- **Migration order: keep `20261204172753_AddSagaIdempotency` as is** (no re-timestamp). It sorts
  before master's `20261204181504_AddOutbox`, but EF Core applies every unapplied migration in id
  order, so it applies on a database already at master. A re-timestamp would break any database
  that already applied the pushed branch's id (the AppHost's Postgres is persistent): EF would run
  `AddColumn source_event_id` again. The two migrations touch different tables. Verified on
  scratch Postgres for empty, master-state and branch-state databases (Session Log).
- **Snapshot:** took master's `SagaDbContextModelSnapshot.cs`, then regenerated it with a throwaway
  `dotnet ef migrations add ThrowawaySnapshotRegen` (its `Up` equalled `AddSagaIdempotency`'s
  exactly) and deleted the two throwaway files; not hand-merged.
- **Tests adapted, none dropped:** publish assertions became `IOutbox.EnqueueAsync` assertions
  (`It.IsAny<CancellationToken>()`); "re-publishes on replay" became "enqueues nothing on replay";
  "publish failed after save, then redelivered" became "enqueue failed before save, then redelivered
  in a new scope" (InMemory, real `DbContextOutbox`); the race tests assert the loser's discarded
  enqueue and the re-enqueue on retry. Master's enqueue-before-save tests kept (`StartAsync`'s now
  ends in `TryStartAsync`). New `SagaRepositoryTests` for the tracker clearing and the 23505
  translation.
- **Docs:** `docs/CHECKOUT_SAGA.md` merges master's Reliable Publishing with this branch's
  Idempotency section (replay, Known limits and Before deploying rewritten for the outbox);
  `docs/EVENT_BUS.md` merge-order note says this PR closes the duplicate-reservation/charge window;
  memory updated. `IdentifiedBehavior` now runs inside the transaction on master, so the old
  "one replica, dispatch concurrency 1" limit is gone from the docs.

### Review follow-ups (code review of `d57fa84`, 2026-12-05)
PR #53 was merged (`bb6706f`) while the review ran; the review approved it with findings, fixed on
`fix/REL-SAGA-001-review-followups`.
- **I1 — only named constraints are a lost race.** `SagaRepository.SaveAsync` translates a 23505
  only when `PostgresException.ConstraintName` is the outbox primary key; `TryStartAsync` returns
  `false` only for the saga's two unique indexes (`source_event_id`, partial `cart_id`). Any other
  unique violation (the saga or outbox primary key in a start, a saga index in an update, a future
  index, no constraint name) propagates unchanged, so an integrity error is not retried three times
  and dead-lettered as "a concurrent update". Names are read from the EF model
  (`FindPrimaryKey().GetName()`, `GetIndexes()…GetDatabaseName()`), not literals; a unit test pins
  the Npgsql model's names to what PostgreSQL 16 reported (`pk_outbox_messages`,
  `ix_checkout_saga_states_cart_id`, `ix_checkout_saga_states_source_event_id`), and the scratch run
  shows `PostgresException.ConstraintName` carries them. TryStartAsync was limited rather than kept:
  its outbox row's id derives from a fresh random saga id, so an outbox or saga primary-key
  collision there is a bug, not a duplicate checkout. Rejected: matching `TableName` (would include
  the saga primary key); literals (silently drift if a name changes).
- **Dead insert branch removed.** Only the orchestrator calls `SaveAsync`, always after `GetAsync`;
  sagas start only through `TryStartAsync`. A missing saga now throws `InvalidOperationException`
  instead of being inserted without the duplicate checks.
- **Test helper.** `FailNextSaveInterceptor` moved from a nested class in `SagaRepositoryTests` to
  `tests/Services/Mango.Orchestrators.Tests/FailNextSaveInterceptor.cs`, so the orchestrator's
  InMemory retry test uses the same one.
- **Docs kept tight** (PR #55 / SEC-PCI-001 edits the same files in parallel): only the lines the
  review named in `docs/CHECKOUT_SAGA.md` plus one paragraph in "Before deploying", one bullet in
  the memory file.

## Gotchas
- Npgsql maps `IsRowVersion()` on a `uint` to `xmin` (type `xid`) even under the snake-case naming
  convention. The scaffolded migration contains `AddColumn("xmin", ...)`, but the Npgsql SQL
  generator skips system columns: `dotnet ef migrations script` shows no `ALTER TABLE ... xmin`.
- `dotnet ef migrations script` without `--startup-project` picks up `docker-compose.dcproj` from
  the repo root and fails with MSB4057; always pass `--startup-project`.
- The regenerated snapshot also renamed the entity from the stale
  `Mango.SagaOrchestrators.Entities.CheckoutSagaState` to `Mango.Orchestrators.Entities...` and
  bumped `ProductVersion` to 10.0.15. Harmless (the differ compares tables), but any other branch
  that regenerates the snapshot produces the same lines.
- The harness Facts check rejects backticked `Type.Member` names that do not occur verbatim in the
  source (`CartCheckedOutEvent.Id`).
- With the outbox, a same-step race on Postgres surfaces as 23505 on `pk_outbox_messages`, not as
  `DbUpdateConcurrencyException`: the batch's `UPDATE … WHERE xmin` affects 0 rows, and the
  `INSERT` of the same command id then fails, which is what EF reports.
- `git show origin/master:<path>` in Git Bash needs `MSYS_NO_PATHCONV=1`, or the path is mangled.
- `IKey.GetName()` / `IIndex.GetDatabaseName()` work on the runtime model, but EF InMemory has no
  relational naming: its model says `PK_outbox_messages` and `IX_CheckoutSagaState_CartId` (no
  DbSet table name, even with `UseSnakeCaseNamingConvention`). Tests that fake a Postgres error
  read the names from the test context's model; one test checks the Npgsql model's real names.
- `dotnet ef migrations script 20261204181504_AddOutbox` (a delta from master's last migration) is
  empty because `AddSagaIdempotency` sorts earlier; use `--idempotent` or `MigrateAsync`.
- A scratch Postgres without Docker: `initdb -U postgres --auth=trust` into a temp folder and
  `pg_ctl -o "-p 55433"`; `pg_ctl start -w` holds the calling shell's pipe until the server stops.

## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Branched from `origin/master` (`194aba7`). The user asked for direct implementation: plan
  written and carried out without pausing for approval. `.agent/state/current.json` left alone
  (parallel agents share it).
- Baseline `dotnet build MangoAspire.sln`: 0 errors, 108 warnings (Identity.API 82, Mango.Web 16,
  Products.API.Tests 5, Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1,
  Orders.API.Tests 1).
- Lead's instructions mid-task: choose between options without asking (recorded under
  Decisions), and do not start the AppHost or run `tests/e2e`. E2E and the Postgres index checks
  are written up above for the lead to run.
- Code review returned changes needed (1 Critical, 2 Low, 1 Nit). Applied all four (Decisions →
  Review fixes). Rewrote the orchestrator tests: delivered-twice tests now expect one save and the
  same command id published twice; out-of-order theories no longer use each step's own result
  status (that is now a replay). 13 + 2 tests red against the pre-review code, 61/61 green after.
  Build 0 errors / 108 warnings (baseline), tests 362/0, format exit 0, no pending model changes,
  harness check OK. Not pushed.
- Follow-up review approved `24e400e` with no code changes. Docs/ticket commit
  `docs(checkout-saga): note replay limits and deploy steps (REL-SAGA-001)`:
  - Known limits: replay covers only a publish that throws; publisher confirms, the outbox and the
    Polly `Execute` fix come with REL-OUTBOX-001.
  - De-duplication: holds only with one replica and dispatch concurrency 1.
  - Deploy step: the `orders-domain.queue.dlx` dead-letter queue.
  - Ticket: the in-place migration edit and its remedy, plus the processed-message follow-up
    (same transaction, `ON CONFLICT DO NOTHING`).
  - Corrected two details in the notes (Decisions → Follow-up review notes).
- Implemented the saga changes, generated `AddSagaIdempotency` with `dotnet ef migrations add`
  (dotnet-ef 10.0.5, global) and hand-added the duplicate clean-up SQL; checked the script.
  Red/green evidence in Step 2. Payments idempotency key, hook removal, docs and memory.
- Verification: build 0 errors / 108 warnings (baseline), tests 352/0, format exit 0, harness
  check OK. Status `awaiting_approval` (PR review). Not pushed.

### 2026-12-05 (merge with master)
- `git fetch origin`; `git merge origin/master` (`3f28b2b`). Resolved as in Decisions → Merge with
  master. Snapshot regenerated with a throwaway migration, then
  `dotnet ef migrations has-pending-model-changes --project src/Services/Mango.Orchestrators --startup-project src/Services/Mango.Orchestrators`:
  `No changes have been made to the model since the last migration.`
- Scratch Postgres 16 (`initdb` + `pg_ctl` on port 55433 in the session scratchpad, no Docker,
  stopped afterwards). Databases prepared with `dotnet ef migrations script` output:
  - empty -> `dotnet ef database update`: `Applying migration '20260206121627_Init'.`,
    `Applying migration '20261204172753_AddSagaIdempotency'.`, `Applying migration '20261204181504_AddOutbox'.`, `Done.`
  - master state (Init + AddOutbox, plus two legacy rows for one cart):
    `Applying migration '20261204172753_AddSagaIdempotency'.`, `Done.`; `legacy_rows 2` after.
  - pre-merge branch state (Init + AddSagaIdempotency): `Applying migration '20261204181504_AddOutbox'.`, `Done.`
  - All three end with the same history and indexes, incl. `ix_checkout_saga_states_cart_id ...
    WHERE ((status_id <> ALL (ARRAY[4, 6, 8])) AND (source_event_id IS NOT NULL))`.
  - Manual index SQL (Plan → Manual verification) on the master-state database: running and
    completed saga for one cart -> `ERROR:  duplicate key value violates unique constraint "ix_checkout_saga_states_cart_id"`;
    after status 8 -> `INSERT 0 1`; same source event ->
    `ERROR:  duplicate key value violates unique constraint "ix_checkout_saga_states_source_event_id"`;
    two legacy rows -> `INSERT 0 2`; `xmin` 780 -> 783 after an update.
  - Same-step race (throwaway console program in the scratchpad: B enqueues, A runs
    `OnPaymentSucceededAsync` and commits, then B saves): raw EF ->
    `RAW: DbUpdateException <- PostgresException: 23505: duplicate key value violates unique constraint "pk_outbox_messages"`.
    Orchestrator without the translation -> `ORCHESTRATOR: loser threw DbUpdateException <- PostgresException`;
    with it -> `ORCHESTRATOR: loser returned normally`,
    `ORCHESTRATOR: saga status Completed, complete-order outbox rows 1`.
- Red checks: without the tracker clear on a refused start, 3 tests fail
  (`TryStartAsync_When_Refused_Then_DiscardsCommandsEnqueuedForTheStart`,
  `StartAsync_When_RefusedEventReplayedAfterCartsSagaCompleted_Then_StartsNoSecondSaga`,
  `StartAsync_When_CartCheckedOutTwiceWithNewEventId_Then_StartsOneSagaAndCreatesOneOrder`);
  without the 23505 translation, `SaveAsync_When_StepCommandIdAlreadyCommitted_Then_ThrowsConcurrencyExceptionAndClearsTracker`
  fails. Green after.
- `dotnet build MangoAspire.sln --no-incremental`: `108 Warning(s)`, `0 Error(s)`; origin/master
  built the same way from a `git archive` copy: `108 Warning(s)`, `0 Error(s)`; the two sets of
  warning lines are identical (0 new).
- `dotnet test MangoAspire.sln`: 478 passed, 0 failed (Mango.Infrastructure.Tests 35,
  Coupons.API.Tests 43, EventBus.RabbitMQ.Tests 11, Payments.API.Tests 2, Mango.Orchestrators.Tests 68,
  Orders.API.Tests 9, ShoppingCart.API.Tests 19, Products.API.Tests 74, ChatAgent.App.Tests 217), e.g.
  `Passed!  - Failed:     0, Passed:    68, Skipped:     0, Total:    68, Duration: 2 s - Mango.Orchestrators.Tests.dll (net11.0)`.
  Build and tests re-run on the final HEAD (`b6b7d79`) with the same results.
- `dotnet format --verify-no-changes MangoAspire.sln --include <15 .cs files changed against origin/master>`:
  exit 0 (after folding one expression lambda into a block).
- `scripts/sync-agent-harness.ps1 -Check` and `-Check -Category Specs`: `harness check: OK`.
- Not run (lead's instruction): AppHost, Docker, Playwright e2e (AC-14 in the spec stays open).
- Commits: `f3fa1f2` merge, `23202cc` fix(checkout-saga) same-step outbox id collision,
  `1fe4c56` docs(checkout-saga) EVENT_BUS/memory, `b6b7d79` docs(specs), then this ticket update.
  Pushed to `origin/fix/REL-SAGA-001-idempotent-saga` (PR #53), no force.

### 2026-12-05 (review follow-ups)
- PR #53 merged as `bb6706f` during the review of `d57fa84` (approved, findings I1, M1–M6).
  Branch `fix/REL-SAGA-001-review-followups` from `origin/master` at `bb6706f`. Decisions → Review
  follow-ups.
- Red checks: matching any 23505 again (old filter) -> `Failed!  - Failed:     7, Passed:    73`
  (`SaveAsync_When_OtherUniqueViolation_Then_RethrowsUnchanged` ×4,
  `TryStartAsync_When_OtherUniqueViolation_Then_RethrowsUnchanged` ×3); no tracker clear on a
  concurrency conflict -> `Failed!  - Failed:     2, Passed:    78`
  (`OnOrderCreatedAsync_When_FirstSaveConflicts_Then_CommitsOneReserveStockWithStepId`,
  `SaveAsync_When_ConcurrencyConflict_Then_ClearsTrackerSoNoEnqueuedCommandIsSavedLater`). Green after.
- Scratch Postgres 16, a separate cluster on port 55437 (scratchpad `rel-saga-followup/`, stopped
  afterwards), database migrated with `dotnet ef database update` (`Done.`), throwaway console
  program against this branch:
  - `1 SAME-STEP RACE: loser returned normally`, `1 SAME-STEP RACE: saga Completed, complete-order rows 1`,
    `1 RAW: DbUpdateException <- PostgresException 23505 constraint=pk_outbox_messages`
  - `2 START RACE: A started = True`, `2 START RACE: B started = False, B tracked entries = 0`,
    `2 RAW: DbUpdateException <- PostgresException 23505 constraint=ix_checkout_saga_states_cart_id`
  - `3 OTHER VIOLATION: SaveAsync threw DbUpdateException <- PostgresException 23505 constraint=ix_checkout_saga_states_cart_id`
    (a failed saga moved back to active while its cart has an active saga: propagated, not retried)
  - `dotnet ef migrations script 20261204181504_AddOutbox`: a 3-byte file (BOM only).
    `dotnet ef migrations script --idempotent` applied with `psql` to a master-state database
    (Init + AddOutbox): history `20260206121627_Init`, `20261204172753_AddSagaIdempotency`,
    `20261204181504_AddOutbox`; indexes `ix_checkout_saga_states_cart_id`,
    `ix_checkout_saga_states_source_event_id`, `pk_checkout_saga_states`.
  - Rollback remedy DDL (Risks) on a database with the first version's index
    (`WHERE (status_id <> ALL (ARRAY[4, 6, 7, 8]))`): duplicates query `(0 rows)`, then
    `BEGIN` / `DROP INDEX` / `CREATE INDEX` / `COMMIT` -> `... WHERE ((status_id <> ALL (ARRAY[4, 6, 8])) AND (source_event_id IS NOT NULL))`;
    `outbox_table_kept 1`.
- `dotnet build MangoAspire.sln --no-incremental`: `108 Warning(s)`, `0 Error(s)`; warning lines
  identical to the `d57fa84` build (= `bb6706f`'s tree): 0 new.
- `dotnet test MangoAspire.sln`: 490 passed, 0 failed (Payments.API.Tests 2,
  Mango.Infrastructure.Tests 35, Coupons.API.Tests 43, EventBus.RabbitMQ.Tests 11, Orders.API.Tests 9,
  Mango.Orchestrators.Tests 80, Products.API.Tests 74, ShoppingCart.API.Tests 19,
  ChatAgent.App.Tests 217), e.g.
  `Passed!  - Failed:     0, Passed:    80, Skipped:     0, Total:    80, Duration: 3 s - Mango.Orchestrators.Tests.dll (net11.0)`.
- `dotnet format --verify-no-changes MangoAspire.sln --include <5 changed .cs files>`: exit 0.
- `dotnet ef migrations has-pending-model-changes` (saga): `No changes have been made to the model since the last migration.`
- `scripts/sync-agent-harness.ps1 -Check`: `harness check: OK`.
- Not run (instruction): AppHost, Docker, e2e; no PR opened.
- 2026-12-05 (lead): PR #59 (review follow-ups) merged into master as `eba5489`, after #53
  (`bb6706f`). Status completed, spec `specs/saga-idempotency/` shipped. Still open: AC-14's second
  half (no "ignoring" line in the orchestrator log for a single checkout; the e2e half passed) and
  the Payments processed-message store (a duplicate payment command still charges twice in the
  simulation), both also listed in the audit backlog's follow-ups section.
