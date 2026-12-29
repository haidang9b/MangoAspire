---
id: REL-PAY-001
kind: bug
status: completed
priority: high
createdUtc: 2026-12-05T06:22:23Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-05T07:33:07Z
tags: [payments, idempotency, checkout-saga, outbox, reliability]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REL-PAY-001 — Make Payments idempotent (REL-SAGA-001 step 4)

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/payment-idempotency/` — the failure, the acceptance criteria for the fix and the test
plan live there.

Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md` → "6. REL-SAGA-001" (its **Partly
done** note: the saga side shipped in #53 and #59, Payments is the remaining step 4) and "Follow-ups
found while fixing" row 1. `.agent/tickets/REL-SAGA-001/` is closed as `completed` for the saga
scope, so Payments has this ticket of its own.

Backlog section, copied for the record:

- **Description (Duplicate orders and charges):** RabbitMQ can deliver a message twice, and a user
  can double-submit checkout. Each `CartCheckedOutEvent` creates a **new** saga, so a duplicate
  delivery means a duplicate order and a duplicate charge. *(The saga side is fixed; the charge side
  is this ticket.)*
- **Evidence:** "Payments has no duplicate check per order or correlation ID." Follow-up 1:
  "Payments.API has no database, so no processed-message store and no outbox: a redelivered or
  re-published `CreatePaymentCommand` charges again in the simulation."
- **What we do (step 4):** "**Payments:** add a unique constraint on `CorrelationId`/`OrderId`. A
  repeat returns the earlier result and never charges again." Step 6: "Tests: deliver each saga
  event twice → one order, one charge, one stock release."
- **Done when:** "The duplicate-delivery tests pass."

Brief from the lead (2026-12-05):

- **Goal:** a repeat command for the same order/correlation never charges again; it returns or
  re-publishes the earlier result.
- **Tests:** deliver `CreatePaymentCommand` twice → exactly one charge and the same result event; a
  concurrent duplicate covered as far as unit tests allow. Postgres-only race tests belong to
  TEST-INT-001 (follow-ups).
- **Sibling branches running in parallel — not this ticket's work:**
  - BUG-COUPON-001 changes Payments so a business-invalid command publishes `PaymentFailedEvent`
    instead of throwing into the dead-letter queue. Validation behaviour stays as it is here.
  - REL-SAGA-002 adds a saga timeout sweeper, cart restore and consumer health.
- **Hotspot files that siblings also edit (keep edits small and local):**
  `src/Services/Payments.API/Features/ProcessPayment.cs`, `src/Mango.AppHost/AppHost.cs` (a new
  database goes beside the existing `postgres.AddDatabase(...)` lines), `Directory.Packages.props`,
  `docs/CHECKOUT_SAGA.md`, `.agent/memory/domains/checkout-saga.md`.
- **Shared dev database:** every worktree's AppHost uses the persistent volume
  `mango-postgres-data`, so any new column is nullable or has a default; new tables and new
  databases are fine.

### Repro
Verified by reading `origin/master` at `2237ea0` (no AppHost run: the lead runs e2e per branch).

1. A checkout reaches `StockReserved`; the orchestrator's outbox relay publishes
   `CreatePaymentCommand` (deterministic id, step `create-payment`).
2. The same command is delivered again: a relay retry after a lost publisher confirm, a relay whose
   claim expired mid-publish, or an operator replaying `payments.queue.dlx`.
3. Observed: `ProcessPayment.Handler` runs the simulated charge again (a second
   `Charging order … with idempotency key …` log line) and publishes a second
   `PaymentSucceededEvent` / `PaymentFailedEvent` with a new random `Id`. Expected: one charge per
   checkout; the repeat returns the earlier result and charges nothing.

### Root cause
- `src/Services/Payments.API/Features/ProcessPayment.cs`: the handler keeps no state. Payments.API
  has no database (`src/Mango.AppHost/AppHost.cs`: `payments-api` references only RabbitMQ), so it
  cannot know that a checkout was already charged. The `CorrelationId` is only logged as the
  idempotency key a real provider would get.
- The result is published directly (`IEventBus.PublishAsync`, bounded to 60 s), not through the
  outbox: a publish that fails after the charge dead-letters the command, and replaying it charges
  again.

### Fix
Per the decided open questions (`specs/payment-idempotency/open-questions.md`):

1. **Database (OQ-1):** `paymentdb` in the AppHost beside the other databases;
   `Data/PaymentDbContext.cs` (`AppDbContextBase`, outbox configuration), design-time factory,
   migration `Init`, `MigrateDatabaseAsync()` on start; `payments-api` waits for and references
   `paymentdb`; `docker-compose*.yml` get the connection string.
2. **`payments` table:** `Entities/Payment.cs` (`Id`, `CorrelationId`, `OrderId`, `Amount`,
   `Status`, `FailureReason`, `CreatedAt`), unique indexes `ix_payments_correlation_id` and
   `ix_payments_order_id`. No card data, no payment token.
3. **`ProcessPayment.Handler`:** look up a recorded payment for the `CorrelationId` or `OrderId`;
   if one exists, it is a repeat (step 5). Otherwise claim the checkout by inserting the payment as
   `Pending` (savepoint inside `TxBehavior`'s transaction; a unique violation on one of the two
   indexes is a lost race → roll back to the savepoint, read the winner, treat it as a repeat);
   then charge or decline as before and record the outcome.
4. **Result through the outbox (OQ-2):** `PaymentSucceededEvent` / `PaymentFailedEvent` enqueued
   with `Id = payment.Id` before the save that records the outcome; `TxBehavior` commits both; the
   relay publishes. No `IEventBus` in the handler any more.
5. **Repeat:** same `CorrelationId`, `OrderId` and amount → returns the recorded result and enqueues
   nothing (OQ-4); any difference → `DataVerificationException` (dead-lettered, nothing charged or
   written; OQ-3).
6. **Pipeline:** Logging → Validation → Tx (no `IdentifiedBehavior`: the payment row is the
   idempotency record, OQ-1); `AddOutbox<PaymentDbContext>()` with `OutboxInterceptor`.

### Regression test
`tests/Services/Payments.API.Tests/Features/ProcessPaymentTests.cs` (EF InMemory, real
`DbContextOutbox`): the same command delivered twice (success, decline, no token) → one charge log
line, one payment row, one outbox row with the payment's Id, the same result; a repeat with a
different amount, order or correlation → `DataVerificationException`; a lost claim race (an
interceptor commits the winner and throws PostgreSQL's 23505, as `UpsertCartTests` does) → no
charge, the winner's result; any other unique violation propagates.
`tests/Services/Payments.API.Tests/Data/PaymentDbContextTests.cs`: unique indexes and no pending
model changes. `tests/Services/Payments.API.Tests/Extensions/PipelineRegistrationTests.cs`: Logging →
Validation → Tx.

### Risks and open questions
- **Merge with BUG-COUPON-001:** both branches edit `ProcessPayment.cs` and `ProcessPaymentTests.cs`.
  Its new decline paths publish `PaymentFailedEvent` directly; after the merge they must run after
  the claim and go through `DeclineAsync` (outbox), or a repeated invalid command is declined twice.
- **Charge inside the transaction:** the simulated charge (100 ms) runs while the claim row is
  locked. A real provider call there would hold the transaction for its duration; a rolled-back
  attempt is redelivered and calls the provider again with the same idempotency key
  (`CorrelationId`), which the provider must honour.
- **Commands in flight at deploy:** a `CreatePaymentCommand` charged by the previous build has no
  row, so a redelivery after the deploy charges once more. See `docs/CHECKOUT_SAGA.md` → Payments.
- **Postgres-only behaviour** (claim blocking a concurrent copy, 23505 constraint names) is not
  covered by an automated test here: TEST-INT-001 follow-ups below.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Confirm repro steps and capture the failing behavior — Repro above (by reading master)
  - [x] Identify root cause — Root cause above
  - [x] Write `specs/payment-idempotency/` (analyze-requirement) — spec, acceptance criteria
        (AC-1 to AC-14), test plan, open questions; spec `**Status:** approved`
  - [x] Analyze every open question (analyze-open-questions) — OQ report:
        `OQ-1 — needs-decision — recommend A (own database, payments table keyed by checkout) — decides: Tech lead with the security lead for SEC-PCI-001 (repo owner) — depends on: none — gaps: 0`
        (Outcome corrected from `recommended` in the 2026-12-05 review: it decides where payment
        records live and touches SEC-PCI-001);
        `OQ-2 — recommended — recommend A (transactional outbox) — decides: Tech lead (repo owner) — depends on: OQ-1 — gaps: 0`;
        `OQ-3 — needs-decision — recommend B (reject to the dead-letter queue) — decides: PO with the payments owner (repo owner) — depends on: OQ-1 — gaps: 0`;
        `OQ-4 — recommended — recommend A (return the earlier result, send nothing) — decides: Tech lead (repo owner) — depends on: OQ-2 — gaps: 0`.
        All four decided under the user's blanket "auto approved, auto choice" (lead session,
        2026-12-05): each adopts the PO recommendation
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
  - [x] ~~set activeTicketId~~ — skipped: parallel run (six agents; `.agent/state/current.json`
        is left alone)
- [x] **Step 2 — Fix**
  - [x] Implement the fix in the affected slice(s) — `ProcessPayment` (look-up, claim, record,
        outbox), `paymentdb` + `PaymentDbContext` + migration `20261205062755_Init`, DI (TxBehavior,
        outbox, relay), AppHost and compose wiring
  - [x] Add or update a regression test that fails before the fix and passes after — master's
        handler cannot compile against the new tests (its constructor takes `IEventBus`), so the
        red checks mutate the fix instead:
        - repeat look-up disabled (`if (recorded is not null && false)`):
          `Failed!  - Failed:     8, Passed:    34, Skipped:     0, Total:    42` (both
          `SameCommandDeliveredTwice` cases, the token-less repeat, the settings-change repeat, the
          three mismatch cases, the Pending-row case);
        - lost-race filter matching no constraint:
          `Failed!  - Failed:     3, Passed:    39, Skipped:     0, Total:    42` (both
          `ConcurrentCopyClaimsThePaymentFirst` cases and the mismatched-winner case);
        - all green after restoring: `Passed!  - Failed:     0, Passed:    42`.
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing — `dotnet test MangoAspire.sln`: 586
        passed, 0 failed (EventBus.RabbitMQ.Tests 11, Mango.Infrastructure.Tests 35,
        Coupons.API.Tests 43, Mango.Orchestrators.Tests 95, ShoppingCart.API.Tests 38,
        ChatAgent.App.Tests 217, Products.API.Tests 83, Payments.API.Tests 42 (21 on master),
        Orders.API.Tests 22). No frontend change.
  - [x] Zero compiler warnings (fix-warnings) — `dotnet build MangoAspire.sln --no-incremental`:
        0 errors, 107 distinct warnings, identical to the baseline line for line (paths normalised),
        none in Payments.API, its tests or the AppHost.
        `dotnet format --verify-no-changes MangoAspire.sln --include src/Services/Payments.API/ tests/Services/Payments.API.Tests/ src/Mango.AppHost/AppHost.cs`:
        exit 0. The unrestricted `dotnet format --verify-no-changes MangoAspire.sln` exits 2 on 20
        findings (`FINALNEWLINE`, `CHARSET`) in files this branch does not touch (Identity.API,
        OpenIdentity.App, ChatAgent.App, Mango.Web, Products/Orders DTOs, Mango.Core).
        `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse` passes.
  - [x] Lead e2e on the running AppHost (AC-7, AC-14) — the lead, at `9fcd992`, 2026-12-05: the
        first run had 46 passed and 1 failed, because `paymentdb` was never created (Gotchas →
        collation); after `create database paymentdb template template0`, re-run
        `pnpm --dir tests/e2e test` -> `47 passed (43.2s)`; AC-7 and AC-14 evidence in the spec
  - [x] Lead live duplicate check (AC-2, AC-13) — `CreatePaymentCommand` re-published with a new
        message id for a completed saga: still 1 payment row, outbox total unchanged at 2,
        `payments.queue` 0, `payments.queue.dlx` 0
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable — `docs/CHECKOUT_SAGA.md` (Reliable Publishing,
        Command ids, Payments rewritten with the repeat table and a deploy note, Known limits),
        `docs/EVENT_BUS.md`, `docs/ARCHITECTURE.md`, `docs/architecture/overview.md`,
        `docs/infrastructure/database-schema.md` (new Payments table section)
  - [x] Conventional commit created — see Links → Commits
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious —
        `.agent/memory/domains/checkout-saga.md` → Idempotency → Payments.API (natural-key
        idempotency, claim-before-charge, decline-path gotcha); `sync-agent-harness.ps1 -Check`:
        `harness check: OK`
  - [x] Document the e2e environment gotcha — `docs/infrastructure/database-schema.md` → New
        databases on an existing dev volume; `.agent/memory/stack.md` (index line updated)

## Links
- Branch: `fix/REL-PAY-001-payment-idempotency` (from `origin/master` at `2237ea0`)
- Commits: `c4560fc` docs(specs), `5fbd422` fix(payments), `58a239c` docs(payments), `e37147d`
  docs(tickets); review fixes: `881dd77` fix(payments), `9fcd992` docs(payments); e2e evidence:
  `docs(payments): record e2e evidence and the dev-volume collation gotcha`
- PRs: #66 (squash merge `0f88db7`)
- Files:
  - `src/Services/Payments.API/`: `Features/ProcessPayment.cs`, `Entities/Payment.cs` (new),
    `Entities/PaymentStatus.cs` (new), `Data/PaymentDbContext.cs` (new),
    `Data/PaymentDbContextFactory.cs` (new), `Data/EntityTypeConfigurations/PaymentConfiguration.cs`
    (new), `Data/Migrations/20261205062755_Init.cs` + `.Designer.cs` +
    `PaymentDbContextModelSnapshot.cs` (new), `Extensions/IServiceCollectionExtensions.cs`,
    `Extensions/WebApplicationBuilderExtensions.cs`, `Extensions/WebApplicationExtensions.cs`,
    `Program.cs`, `Payments.API.csproj`; `IntegrationHandlers/CreatePaymentCommandHandler.cs`
    unchanged
  - `src/Mango.AppHost/AppHost.cs`, `docker-compose.yml`, `docker-compose.override.yml`
  - `tests/Services/Payments.API.Tests/`: `Features/ProcessPaymentTests.cs`,
    `Data/PaymentDbContextTests.cs` (new), `Extensions/PipelineRegistrationTests.cs` (new)
  - Shared, reused unchanged: `src/Shared/Mango.Infrastructure/Outbox/`, `Behaviors/TxBehavior.cs`
- Docs: [specs/payment-idempotency/](../../../specs/payment-idempotency/spec.md),
  `docs/CHECKOUT_SAGA.md`, `docs/EVENT_BUS.md`, `docs/ARCHITECTURE.md`,
  `docs/architecture/overview.md`, `docs/infrastructure/database-schema.md`
- Memory: `.agent/memory/domains/checkout-saga.md`, `.agent/memory/stack.md` (dev-volume gotcha)

## Decisions
- **OQ-1 to OQ-4** are decided in `specs/payment-idempotency/open-questions.md` (the user's blanket
  "auto approved, auto choice", lead session 2026-12-05): own `paymentdb` with a payments table
  keyed by checkout; results through the outbox; a mismatched repeat is rejected to the dead-letter
  queue; an exact repeat returns the recorded result and sends nothing.
- **Unique on both `CorrelationId` and `OrderId`** (backlog: "`CorrelationId`/`OrderId`"): the
  correlation is the checkout's idempotency key; one order is also charged once. The look-up
  matches either and prefers the correlation match; any difference in correlation, order or amount
  is a mismatch (OQ-3).
- **No `IdentifiedBehavior` / processed-message table:** the payment row already recognises a
  repeat under any message `Id` and returns the recorded result; a second store would only return
  the default `false` for same-Id duplicates. Pipeline is Logging → Validation → Tx.
- **Claim before charge, in one transaction:** insert `Pending` after a savepoint, then charge, then
  record the outcome and enqueue the result; `TxBehavior` commits all of it. Chosen over a
  two-phase design (commit the claim, charge outside the transaction, record in a second
  transaction), which needs recovery for rows stuck in `Pending`; the simulated charge is 100 ms.
  The trade-off for a real provider is documented (transaction held during the call; the provider
  must honour `CorrelationId` as the idempotency key).
- **Lost race keyed on constraint names**, as `UpsertCart` and `SagaRepository` do: the index names
  are pinned with `HasDatabaseName` and exposed as `PaymentConfiguration.CorrelationIdIndex` /
  `OrderIdIndex`; any other unique violation propagates.
- **Result event `Id` = payment `Id`:** ties the outbox row to the payment for operators; no
  deterministic GUID helper is needed because a repeat enqueues nothing.
- **`amount` as `numeric` without a scale:** a fixed scale would round a total with more decimals
  and turn its exact repeat into a false mismatch.
- **A committed `Pending` row is a fault:** a repeat that finds one throws
  `InvalidOperationException` (dead-letter) rather than acknowledging it; it cannot happen while
  claim and outcome share a transaction.
- **Database name `paymentdb`**, following `productdb` / `orderdb`; placed after `orderdb` in the
  AppHost (away from the block's end, where sibling branches might append) and the compose files
  get its connection string so `docker compose` keeps starting Payments.API.
- **Kept test name** `HandleAsync_When_PaymentTokenMissing_Then_PublishesFailedEventEvenIfPaymentsWouldSucceed`:
  `specs/checkout-card-data/acceptance-criteria.md` cites it, and the event is still published
  (through the outbox).
- **Clock:** `Payment.CreatedAt` comes from the `TimeProvider` that `AddOutbox` registers
  (`TryAddSingleton(TimeProvider.System)`), the one the outbox already uses; no sibling handler has a
  clock of its own (review fix 6, 2026-12-05).
- **AC-4/AC-5 simulated evidence accepted by the lead, 2026-12-05 review triage.** The real
  two-connection race and a database-rejects-the-duplicate check stay open for TEST-INT-001
  (Open Questions).

### Review fixes (code review, 2026-12-05)
The independent review approved the branch; the lead triaged these fixes:
1. OQ-3 and `docs/CHECKOUT_SAGA.md`'s repeat table now say that a second saga for the same
   `OrderId` under another `CorrelationId` is stranded in `StockReserved` until REL-SAGA-002's
   sweeper or an operator clears it (rare: Orders mints an `OrderId` per saga).
2. The spec constraint "Charge inside the transaction", `docs/CHECKOUT_SAGA.md` and the handler
   comment cover the in-process retry (`EnableRetryOnFailure(5)` re-runs the handler through
   `TxBehavior`'s execution strategy) as well as redelivery, and that a real provider's "charged
   once" needs the `CorrelationId` idempotency key on every rollback path.
3. `docs/infrastructure/database-schema.md`: the Payments section moved out of Store settings, to
   just before `## Caching Tier`.
4. The claim savepoint comment says EF Core's automatic savepoint already rolls back on the 23505;
   the explicit one is belt and braces for `AutoSavepointsEnabled = false`. Code unchanged.
5. `PaymentDbContextTests` renamed to `OnModelCreating_When_BuiltWithNpgsql_Then_…`; AC-5, AC-9 and
   the Security item cite the new names.
6. `CreatedAt` from the registered `TimeProvider` (see Clock above).
7. OQ-1's Outcome is `needs-decision` (where payment records live; SEC-PCI-001); Status unchanged.
8. AC-4/AC-5 TEST-INT-001 follow-ups kept open (above).
Not changed, by the lead's call: the `InvalidOperationException` for a committed `Pending` row (an
invariant fault, not a business error) and the `AsNoTracking` entity read.

## Gotchas
- **Merge with BUG-COUPON-001 (expected conflict):** both branches edit `ProcessPayment.cs` and
  `ProcessPaymentTests.cs`. Its new decline paths publish `PaymentFailedEvent` through `IEventBus`,
  which this handler no longer has. After the merge they must sit after the claim and return
  `DeclineAsync(payment, reason, ct)`, so the decline is recorded and a repeat returns it instead
  of declining again. If it moves a validator rule into the handler, the same applies.
- **The parallel agents share the session scratchpad:** another agent overwrote
  `baseline-warnings.txt` mid-run; the warning comparison normalises the worktree prefix. Use
  ticket-prefixed scratch file names.
- **A new database on the shared dev volume can silently never be created** (lead e2e, 2026-12-05):
  `mango-postgres-data`'s `template1` records collation version 2.41, while the current
  `pgvector/pgvector:pg18` image's OS provides 2.36, so Aspire's `CREATE DATABASE paymentdb` failed
  ("template database "template1" has a collation version mismatch") and `payments-api` waited on
  `WaitFor(paymentdb)` for ever. Fix: `ALTER DATABASE template1 REFRESH COLLATION VERSION`, or
  `CREATE DATABASE paymentdb TEMPLATE template0`. Fresh volumes are unaffected. Documented in
  `docs/infrastructure/database-schema.md` and `.agent/memory/stack.md`.
- **EF InMemory enforces no unique index**, so the claim race is simulated with a
  `SaveChangesInterceptor` that commits the winner through a second context and throws PostgreSQL's
  23505 (as in `UpsertCartTests`).
## Open Questions
The open questions and their decisions are in `specs/payment-idempotency/open-questions.md`.

Follow-ups for TEST-INT-001 (Postgres-backed, not runnable here: no Testcontainers harness). Open;
the lead accepted the simulated AC-4/AC-5 evidence for now (2026-12-05 review triage):
- AC-4, the real two-connection race:
  `ProcessPayment_When_TwoCopiesClaimConcurrently_Then_SecondWaitsAndReturnsFirstResultWithoutCharging`
- AC-5, the database rejects the duplicate:
  `PaymentsTable_When_SecondRowForSameCorrelationOrOrderInserted_Then_UniqueIndexRejectsIt`
- `ProcessPayment_When_ClaimViolatesUniqueIndex_Then_ConstraintNameIsIxPaymentsCorrelationIdOrOrderId`
- `ProcessPayment_When_ClaimLosesRace_Then_SavepointRollbackKeepsTransactionUsable` (no 25P02)

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
- Ticket created by a parallel ticket agent from the lead's brief. Warning baseline on
  `origin/master` (`2237ea0`): 107 distinct warnings (`dotnet build MangoAspire.sln`).
- Step 1: spec `specs/payment-idempotency/` with four OQs analysed by the analyze-open-questions
  skill and decided under the user's blanket approval; plan approved the same way. REL-SAGA-001's
  Follow-ups got one line pointing here.
- Step 2–3: fix, migration and 42 Payments tests (21 new); two mutation red checks; full suite 586
  passed; warnings unchanged (107); format clean on the changed paths.
- Step 4: docs and memory updated; commits pushed to `origin/fix/REL-PAY-001-payment-idempotency`.
  Status `awaiting_approval`: implementation done; waiting on lead review + e2e. Open: AC-7 (start-up
  migration) and AC-14 (checkout on the running AppHost), both pending the lead's e2e run.
- Review fixes 1–8 from the lead's triage applied (Decisions → Review fixes). Payments tests
  `Passed!  - Failed:     0, Passed:    42`; `dotnet format --verify-no-changes` on the changed
  paths exit 0; `sync-agent-harness.ps1 -Check`: `harness check: OK`. Status stays
  `awaiting_approval`.
- Lead e2e at `9fcd992` passed. Payments.API did not start on the first run because `paymentdb` was
  never created (`template1` collation-version mismatch on the shared dev volume); the lead created
  it from `template0`, after which Payments.API migrated, drained the queued command and completed
  the stranded saga. Re-run: `pnpm --dir tests/e2e test` -> `47 passed (43.2s)`. A live duplicate
  `CreatePaymentCommand` (new message id) charged nothing and wrote nothing. AC-7 and AC-14 ticked,
  and the live duplicate check added to AC-2 and AC-13: all 14 ACs met. Gotcha documented in
  `docs/infrastructure/database-schema.md` and `.agent/memory/stack.md`. Status stays
  `awaiting_approval`: waiting on the PR merge.

### 2026-12-29
- #66 merged on 2026-12-05 as `0f88db7`. Every AC is ticked. Ticket completed, spec shipped. The Postgres-backed race tests stay with TEST-INT-001.
