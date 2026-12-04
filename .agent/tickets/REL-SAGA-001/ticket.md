---
id: REL-SAGA-001
kind: bug
status: awaiting_approval
priority: high
createdUtc: 2026-12-04T17:24:32Z
updatedUtc: 2026-12-04T17:35:51Z
completedUtc: null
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
1. **Saga start** (`Mango.Orchestrators`): store the source event id on the saga state
   (`SourceEventId`; `CartId` is already stored). `ISagaRepository.TryStartAsync` refuses a start
   when a saga already exists for the same event id, or a non-terminal saga exists for the same
   cart. Two unique indexes back it so a race between replicas is safe: `source_event_id`, and
   `cart_id` filtered to non-terminal statuses. A refused start is logged and acknowledged.
2. **State guards:** each handler moves the saga only from the state its step expects
   (`Started → OrderCreated → StockReserved → Completed | PaymentFailed`,
   `OrderCreated → StockReservedFailed`); otherwise it logs at Information and returns with no side
   effect. The state is saved **before** the command is published, so only the delivery that
   claimed the transition publishes.
3. **Concurrency:** `xmin` concurrency token on `CheckoutSagaState`. On
   `DbUpdateConcurrencyException` the repository forgets its stale copy and the orchestrator
   reloads and re-evaluates the guard, at most 3 attempts.
4. **Deterministic command ids:** a name-based (RFC 4122 version 5) GUID with the saga's
   `CorrelationId` as namespace and a fixed step name (`create-order`, `reserve-stock`,
   `create-payment`, `complete-order`, `cancel-order`, `release-stock`). `IntegrationEvent.Id`
   already has a public setter, so the event bus needs no change.
5. **Payments:** stays stateless. The simulated charge uses the `CorrelationId` as its idempotency
   key, with a comment that a real provider de-duplicates on it.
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
- **Save, then publish** is not atomic. If the publish fails after the save, the saga is stuck in
  the new state and a replay is ignored by the guard. REL-OUTBOX-001 (transactional outbox) closes
  this; until then it is the same exposure as today (a failed publish already dead-letters).
- **Migration conflicts:** SEC-PCI-001 and REL-OUTBOX-001 also add Orchestrator migrations. The
  `SagaDbContextModelSnapshot.cs` must be regenerated at merge (`dotnet ef migrations add` on top of
  the merged branch, or hand-merge the snapshot and keep each migration's `Up`/`Down`).
- **Existing data:** creating the partial unique index fails if two non-terminal sagas already share
  a cart. The migration first marks all but the newest of such duplicates as legacy `Failed`.
- **Terminal statuses** are listed once (`CheckoutSagaState.TerminalStatuses`) and the index filter
  is built from that list; adding a terminal status changes the model and needs a migration.
- **Expected merge conflicts:** `SagaDbContextModelSnapshot.cs` (SEC-PCI-001, REL-OUTBOX-001);
  `CheckoutSagaOrchestrator.cs` `OnStockReservedAsync` (SEC-PCI-001 changes the
  `CreatePaymentCommand` arguments next to the new `Id` initialiser); the `CardNumber`/`CVV`
  initialisers in `CheckoutSagaOrchestratorTests.cs` must follow SEC-PCI-001's new event shape;
  `ProcessPayment.cs` handler body (SEC-PCI-001); `RabbitMQEventBus.cs` `OnMessageReceived`
  (REL-OUTBOX-001 publisher confirms, different method); `docs/CHECKOUT_SAGA.md`.

### Follow-ups (not in this ticket)
- **Payments processed-message store:** Payments.API still cannot recognise a broker redelivery
  of the same `CreatePaymentCommand` itself (it has no database); today only the provider's
  idempotency key would stop a second charge. The backlog's original step 4 (unique constraint on
  `CorrelationId`/`OrderId`, return the earlier result) belongs there.
- **Outbox (REL-OUTBOX-001):** makes save-then-publish atomic, so a stranded saga cannot occur.
- **Integration test (TEST-INT-001):** run the manual SQL checks below in Testcontainers.
- `CompleteOrderCommandHandler` in Orders.API uses the `OrderId` as the processed-message id rather
  than the command id; still idempotent per order, left as is.

### Manual verification of the indexes against real Postgres
Not automated: Testcontainers belongs to TEST-INT-001, and the AppHost must not run while parallel
agents share ports. With the AppHost running from this branch (the orchestrator migrates on start),
open `sagaorchestratorsdb` with `psql` from the Postgres container and run:

```sql
-- 1. Schema: both indexes exist, the cart index is partial.
SELECT indexname, indexdef FROM pg_indexes WHERE tablename = 'checkout_saga_states';
-- expect ix_checkout_saga_states_cart_id ... WHERE (status_id <> ALL (ARRAY[4, 6, 7, 8]))
-- and ix_checkout_saga_states_source_event_id (unique, full).

-- 2. A second unfinished saga for one cart is refused.
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 0);
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 2);
-- expect: ERROR 23505 duplicate key value violates unique constraint "ix_checkout_saga_states_cart_id"

-- 3. Once the first is terminal, the cart may start again.
UPDATE checkout_saga_states SET status_id = 8 WHERE user_id = 'manual';
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000aa', gen_random_uuid(), 'manual', now(), '{}', 0);
-- expect: INSERT 0 1

-- 4. The same source event id is refused whatever the status.
INSERT INTO checkout_saga_states (id, cart_id, source_event_id, user_id, updated_date, context_data, status_id)
SELECT gen_random_uuid(), gen_random_uuid(), source_event_id, 'manual', now(), '{}', 7
FROM checkout_saga_states WHERE user_id = 'manual' LIMIT 1;
-- expect: ERROR 23505 ... "ix_checkout_saga_states_source_event_id"

-- 5. xmin moves on every update (the concurrency token).
SELECT xmin FROM checkout_saga_states WHERE user_id = 'manual' AND status_id = 0;
UPDATE checkout_saga_states SET updated_date = now() WHERE user_id = 'manual' AND status_id = 0;
SELECT xmin FROM checkout_saga_states WHERE user_id = 'manual' AND status_id = 0;  -- expect a different value

-- Clean up.
DELETE FROM checkout_saga_states WHERE user_id = 'manual';
```

End to end: `tests/e2e/tests/checkout-health.spec.ts` ("the saga records how far each checkout
got") drives a full checkout and a stock failure through the saga; both must still pass, and the
orchestrator log should show no "ignoring" line for a single checkout.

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
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — `dotnet test MangoAspire.sln`:
        352 passed, 0 failed (Payments.API.Tests 2, EventBus.RabbitMQ.Tests 3, Coupons.API.Tests 43,
        ShoppingCart.API.Tests 17, Mango.Orchestrators.Tests 51, ChatAgent.App.Tests 217,
        Orders.API.Tests 6, Products.API.Tests 13). No frontend change.
  - [x] Zero compiler warnings (fix-warnings) — `dotnet build MangoAspire.sln --no-incremental`:
        `108 Warning(s)`, `0 Error(s)`; per project identical to baseline, none in a touched project
        (Mango.Orchestrators, Payments.API, EventBus.RabbitMQ and their tests).
        `dotnet format MangoAspire.sln --verify-no-changes --include <the 15 changed .cs files>`:
        exit 0.
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/CHECKOUT_SAGA.md`: new Idempotency
        section; Saga State Persistence now shows the real `CheckoutSagaState`
  - [x] Conventional commit created — `acba57c`, `dcee870`, `aa1b33c`, plus the docs commit
        `docs(checkout-saga): document saga idempotency rules (REL-SAGA-001)`
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious —
        `.agent/memory/domains/checkout-saga.md` → Idempotency (REL-SAGA-001); the stale "Known doc
        drift" note is gone because the doc is fixed. `scripts/sync-agent-harness.ps1 -Check`:
        `harness check: OK`

## Links
- Branch: `fix/REL-SAGA-001-idempotent-saga` (from `origin/master` at `194aba7`; master has since
  gained `7629d78` LOW-STOCK-001, which touches none of these files)
- Commits: `acba57c` fix(checkout-saga), `dcee870` fix(payments), `aa1b33c` fix(eventbus),
  docs(checkout-saga) (this file's commit)
- PRs: none (not pushed, by instruction)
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
- Docs: `docs/CHECKOUT_SAGA.md`
- Memory: `.agent/memory/domains/checkout-saga.md`

## Decisions
- **Saga key:** the saga keeps a random `Id` (= `CorrelationId`) and gains `SourceEventId`, with
  two unique indexes: `source_event_id` (full) and `cart_id` filtered to non-terminal statuses.
  Rejected: making the saga `Id` the event id (covers redelivery but not a double-submit, which
  publishes two events); a full unique index on `cart_id` (would block a retry after a failed saga
  whose cart deletion did not commit). The full index on `source_event_id` was added on top of the
  brief because the cart index alone lets a *late* redelivery start a second saga once the first
  has finished.
- **`SourceEventId` is nullable, no backfill.** Existing rows predate it; backfilling from
  `ContextData` JSON would couple this migration to SEC-PCI-001's scrub of that column.
  Postgres allows many NULLs under a unique index.
- **Existing duplicates:** the migration closes all but the newest unfinished saga per cart as
  legacy `Failed` (6) so the partial index can be created. Rejected: a new `Superseded` status (needs
  enum, health dashboard and SPA changes); deleting rows (loses history). In dev data this is
  expected to touch no rows.
- **Repository API:** `TryStartAsync` (existence check + insert + unique-violation catch) in the
  repository, guards and retry in the orchestrator. Keeps the Postgres-specific code in the one
  sanctioned repository and the state logic unit-testable with a mocked repository.
- **Save before publish** in every handler, including `OnPaymentFailedAsync` (which used to publish
  first). The save is what claims the transition; only the winner publishes. Rejected: publish
  first (a lost race would publish twice). Gap: a publish failure after the save strands the saga,
  closed by REL-OUTBOX-001.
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
  the simulated call, so the code shows where a real provider call would pass it.
- **Hook:** deleted outright. `grep -rn "throw-fake-exception"` over `src/`, `tests/` (including
  `tests/e2e`), `scripts/` and `docs/` found only the hook itself, one unit test in
  `tests/EventBus.RabbitMQ.Tests` and audit/ticket prose. Rejected: keeping it behind a config flag
  (nothing needs it). The unit test is replaced by one proving a body containing the text is handled
  normally; `OnMessageReceived_When_HandlerThrows_Then_LogsOmitCardData` still proves the failure
  path's logging is clean.
- **No spec:** a bug ticket with no new user-facing behaviour (implement-ticket Step 1).
- **Branch base:** kept at `194aba7` rather than rebasing on `7629d78`; that commit touches none
  of these files.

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
- Implemented the saga changes, generated `AddSagaIdempotency` with `dotnet ef migrations add`
  (dotnet-ef 10.0.5, global) and hand-added the duplicate clean-up SQL; checked the script.
  Red/green evidence in Step 2. Payments idempotency key, hook removal, docs and memory.
- Verification: build 0 errors / 108 warnings (baseline), tests 352/0, format exit 0, harness
  check OK. Status `awaiting_approval` (PR review). Not pushed.
