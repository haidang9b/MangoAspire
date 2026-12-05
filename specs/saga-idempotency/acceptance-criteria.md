# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a `CartCheckedOutEvent` that already started a saga, when the same event is
  delivered again, whatever the saga's status, then no second saga is created and nothing is
  enqueued or saved.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj`
    -> `Passed!  - Failed:     0, Passed:    68`. xUnit
    `StartAsync_When_SameEventDeliveredTwice_Then_KeepsOneSagaAndOneCreateOrder`,
    `StartAsync_When_EventReplayedWhileSagaStillStarted_Then_EnqueuesNothing`,
    `StartAsync_When_EventReplayedAfterSagaMovedOn_Then_EnqueuesNothing`,
    `TryStartAsync_When_SameEventAlreadyStartedASaga_Then_ReturnsFalse`.
- [x] AC-2: Given a running or completed saga for a cart, when a second `CartCheckedOutEvent` with
  a new id arrives for that cart (a double submit), even after the first saga completed, then no
  second saga starts and no `CreateOrderCommand` is written for it.
  - Evidence: xUnit
    `StartAsync_When_CartCheckedOutTwiceWithNewEventId_Then_StartsOneSagaAndCreatesOneOrder`,
    `StartAsync_When_RefusedEventReplayedAfterCartsSagaCompleted_Then_StartsNoSecondSaga`,
    `TryStartAsync_When_CartHasRunningOrCompletedSaga_Then_ReturnsFalse` (4 cases),
    `TryStartAsync_When_Refused_Then_DiscardsCommandsEnqueuedForTheStart`.
- [x] AC-3: Given a cart whose earlier saga ended `StockReservedFailed`, `Failed` or
  `PaymentFailed`, when it checks out again, then a new saga starts.
  - Evidence: xUnit `TryStartAsync_When_CartsEarlierSagaFailed_Then_StartsNewSaga` (3 cases).
- [x] AC-4: Given a saga in the status a step expects, when the step's event arrives, then the
  step's commands are enqueued with deterministic ids before the save, so the new status and the
  commands commit in one `SaveChangesAsync`.
  - Evidence: xUnit `StartAsync_When_CartCheckedOut_Then_EnqueuesCreateOrderBeforeSavingSaga`,
    `OnOrderCreatedAsync_When_OrderCreated_Then_EnqueuesReserveStockBeforeSavingSaga`,
    `OnStockFailedAsync_When_StockReservationFails_Then_SavesStockReservedFailedAndCancelsOrder`,
    `OnPaymentFailedAsync_When_PaymentFails_Then_SavesPaymentFailedAndCompensates`,
    `StartAsync_When_CheckoutIsNew_Then_RecordsSourceEventAndCreatesOrderWithStepId`,
    `TryStartAsync_When_Started_Then_CommitsEnqueuedCommandWithTheSaga`.
- [x] AC-5: Given a saga already in the status a step produces, when the step's event is delivered
  again, then nothing is saved and no command is enqueued.
  - Evidence: xUnit `OnOrderCreatedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesReserveStockOnce`,
    `OnStockReservedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesPaymentOnce`,
    `OnPaymentSucceededAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCompleteOrderOnce`,
    `OnStockFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCancelOrderOnce`,
    `OnPaymentFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCompensationOnce`,
    `OnPaymentSucceededAsync_When_SagaAlreadyCompleted_Then_EnqueuesNothingAndSavesNothing`.
- [x] AC-6: Given a saga in any other status, when an event arrives late or out of order, then it
  is acknowledged with no save and no enqueue.
  - Evidence: xUnit `OnOrderCreatedAsync_When_EventIsOutOfOrder_Then_DoesNothing`,
    `OnStockReservedAsync_When_EventIsOutOfOrder_Then_DoesNothing`,
    `OnStockFailedAsync_When_EventIsOutOfOrder_Then_DoesNothing`,
    `OnPaymentSucceededAsync_When_EventIsOutOfOrder_Then_DoesNothing`,
    `OnPaymentFailedAsync_When_EventIsOutOfOrder_Then_DoesNothing` (3 cases each).
- [x] AC-7: Given a step that fails before its save, when its event is delivered again in a new
  scope, then the step runs once in full: one status change and each of its commands written once.
  - Evidence: xUnit `StartAsync_When_EnqueueFailsThenEventRedelivered_Then_StartsOneSagaWithOneCreateOrder`,
    `OnPaymentFailedAsync_When_EnqueueFailsThenEventRedelivered_Then_CommitsCompensationOnceWithStepIds`,
    `OnStockFailedAsync_When_EnqueueFailsThenEventRedelivered_Then_CommitsCancelOrderOnceWithStepId`.
- [x] AC-8: Given two deliveries racing on one saga, when the loser's save fails on a stale `xmin`,
  then its enqueued commands are discarded with the failed save, and it reloads the saga and checks
  again, enqueueing again only if the transition is still due, at most 3 attempts.
  - Evidence: xUnit `OnPaymentSucceededAsync_When_ConcurrentDeliveryWinsTheSave_Then_RechecksWithoutSecondTransition`,
    `OnStockReservedAsync_When_ConcurrentStockFailureWinsTheSave_Then_RechecksAndSavesNothing`,
    `OnOrderCreatedAsync_When_SaveConflictsOnce_Then_EnqueuesReserveStockAgainBeforeTheRetriedSave`,
    `OnStockReservedAsync_When_EverySaveConflicts_Then_ThrowsAfterMaxAttemptsAndSavesNothing`,
    `SaveAsync_When_ConcurrencyConflict_Then_ClearsTrackerSoNoEnqueuedCommandIsSavedLater`.
- [x] AC-9: Given two deliveries of the same step racing on PostgreSQL, when the loser's outbox row
  collides with the winner's on `pk_outbox_messages` (that constraint only, matched by the name in
  the EF model), then the loser is handled as a lost race: it returns normally, the saga moves once
  and one outbox row holds the command.
  - Evidence: xUnit `SaveAsync_When_StepCommandIdAlreadyCommitted_Then_ThrowsConcurrencyExceptionAndClearsTracker`,
    `ConstraintNames_When_ModelIsBuiltForPostgres_Then_MatchTheNamesPostgresReports`.
    Scratch Postgres 16 runs recorded in the ticket: merge session,
    `RAW: DbUpdateException <- PostgresException: 23505: duplicate key value violates unique constraint "pk_outbox_messages"`,
    `ORCHESTRATOR: loser returned normally`, `ORCHESTRATOR: saga status Completed, complete-order outbox rows 1`;
    review follow-up session, `1 RAW: DbUpdateException <- PostgresException 23505 constraint=pk_outbox_messages`,
    `1 SAME-STEP RACE: loser returned normally`, `1 SAME-STEP RACE: saga Completed, complete-order rows 1`.
- [x] AC-10: Given a saga and a step, when its command id is derived, then the same saga and step
  always give the same RFC 4122 version 5 id and different steps or sagas give different ids.
  - Evidence: xUnit `For_When_SameCorrelationAndStep_Then_ReturnsSameId`,
    `For_When_StepsDiffer_Then_ReturnsDifferentIds`, `For_When_CorrelationsDiffer_Then_ReturnsDifferentIds`,
    `For_When_GivenPublishedVersion5Example_Then_MatchesKnownId`.
- [x] AC-11: Given the migrated `checkout_saga_states` table on PostgreSQL, when rows are inserted
  directly, then a second running or completed saga for a cart and a second row for one
  `source_event_id` are refused, a cart may start again after a failed saga, and legacy rows
  without `source_event_id` are not constrained.
  - Evidence: the ticket's manual index SQL on scratch Postgres 16 (Session Log, 2026-12-05 merge):
    `ERROR:  duplicate key value violates unique constraint "ix_checkout_saga_states_cart_id"`
    (running and completed), `INSERT 0 1` after status 8,
    `ERROR:  duplicate key value violates unique constraint "ix_checkout_saga_states_source_event_id"`,
    `INSERT 0 2` for two legacy rows, `xmin` 780 -> 783 after an update.
- [x] AC-12: Given an empty database, a database at master (`Init`, `AddOutbox`) or one at the
  pre-merge branch (`Init`, `AddSagaIdempotency`), when the orchestrator's migrations run, then each
  ends with all three migrations applied and the same indexes, and the model has no pending changes.
  - Evidence: `dotnet ef database update --connection <scratch db>` -> empty:
    `Applying migration '20260206121627_Init'.`, `… '20261204172753_AddSagaIdempotency'.`,
    `… '20261204181504_AddOutbox'.`; master state: `Applying migration '20261204172753_AddSagaIdempotency'.`;
    branch state: `Applying migration '20261204181504_AddOutbox'.`; `Done.` each.
    `dotnet ef migrations has-pending-model-changes --project src/Services/Mango.Orchestrators --startup-project src/Services/Mango.Orchestrators`
    -> `No changes have been made to the model since the last migration.`
- [x] AC-13: Given a checkout field that contains `throw-fake-exception`, when the message reaches
  `RabbitMQEventBus`, then it is handled normally and not dead-lettered.
  - Evidence: `dotnet test MangoAspire.sln` (EventBus.RabbitMQ.Tests). xUnit
    `OnMessageReceived_When_BodyContainsFormerFaultHookText_Then_HandlesMessageNormally`.
- [ ] AC-14: Given the AppHost running from this branch, when a full checkout and a stock failure
  run end to end, then both reach their final saga status and the orchestrator logs no "ignoring"
  line for a single checkout.
  - Evidence (first half): `pnpm --dir tests/e2e test` against this branch's AppHost (throwaway
    volumes, 2026-12-05) -> `47 passed (1.1m)`, including "a checkout through the cart completes
    and counts as payment succeeded" and "a checkout for more than the stock stops at stock
    reservation" in `tests/e2e/tests/checkout-health.spec.ts`.
  - Not yet verified: the orchestrator log for a single checkout has no "ignoring" line. The e2e
    run does not capture service logs; read them in the Aspire dashboard during a checkout.
- [x] AC-15: Given a step save or a saga start that fails with a unique violation on any other
  constraint (a saga primary key, a saga index during an update, an index added later, or no
  constraint name), when the saga repository handles it, then it propagates unchanged and is not
  retried as a lost race.
  - Evidence: xUnit `SaveAsync_When_OtherUniqueViolation_Then_RethrowsUnchanged` (4 cases),
    `TryStartAsync_When_OtherUniqueViolation_Then_RethrowsUnchanged` (3 cases). Scratch Postgres 16
    (Session Log, review follow-ups): a failed saga moved back to active while its cart has an active
    saga -> `3 OTHER VIOLATION: SaveAsync threw DbUpdateException <- PostgresException 23505 constraint=ix_checkout_saga_states_cart_id`.
- [x] AC-16: Given a double submit whose second insert passes `TryStartAsync`'s pre-check but is
  refused by one of the saga's unique indexes, when the repository handles it, then it returns
  `false` and leaves nothing tracked, so neither the saga nor its enqueued command is written.
  - Evidence: xUnit `TryStartAsync_When_RacingInsertHitsSagaUniqueIndex_Then_ReturnsFalseAndClearsTracker`
    (2 cases). Scratch Postgres 16 (Session Log, review follow-ups): `2 START RACE: A started = True`,
    `2 START RACE: B started = False, B tracked entries = 0`,
    `2 RAW: DbUpdateException <- PostgresException 23505 constraint=ix_checkout_saga_states_cart_id`.
- [x] AC-17: Given the real saga repository and outbox, when a step's first save loses to a
  concurrent update, then the retry commits the new status and exactly one command with the step's id.
  - Evidence: xUnit `OnOrderCreatedAsync_When_FirstSaveConflicts_Then_CommitsOneReserveStockWithStepId`.
- [x] AC-18: Given a saga that was never started, when `SaveAsync` is called for it, then it throws
  and inserts nothing: sagas are created only by `TryStartAsync`.
  - Evidence: xUnit `SaveAsync_When_SagaWasNeverStarted_Then_ThrowsAndInsertsNothing`.
- [x] AC-19: Given a database at master (`Init`, `AddOutbox`), when the orchestrator's migrations
  are deployed as an idempotent script, then `AddSagaIdempotency` is applied; a delta script from
  `AddOutbox` would skip it.
  - Evidence: `dotnet ef migrations script 20261204181504_AddOutbox` -> a 3-byte file (BOM only).
    `dotnet ef migrations script --idempotent` applied with `psql` to a master-state scratch
    database -> history `20260206121627_Init`, `20261204172753_AddSagaIdempotency`,
    `20261204181504_AddOutbox`; indexes `ix_checkout_saga_states_cart_id`,
    `ix_checkout_saga_states_source_event_id` (Session Log, review follow-ups).

## Non-functional
- [x] Security: no new endpoint or configuration, and user-typeable text can no longer make the
  event bus throw.
  - Evidence: xUnit `OnMessageReceived_When_BodyContainsFormerFaultHookText_Then_HandlesMessageNormally`;
    `git grep -n "throw-fake" -- src` -> no match.
- [x] Data: the migration changes no existing rows; legacy sagas stay as they are.
  - Evidence: scratch Postgres 16, database at master with two legacy rows for one cart, after
    `dotnet ef database update`: `legacy_rows 2` (Session Log, 2026-12-05 merge).
- [x] Build: no new compiler warnings against master.
  - Evidence: `dotnet build MangoAspire.sln --no-incremental` -> `108 Warning(s)`, `0 Error(s)` on
    both origin/master and this branch; the sets of warning lines are identical.

## Out of scope (reminder)
- Payments.API de-duplication of `CreatePaymentCommand` (no database yet).
- Automated Postgres-backed tests (TEST-INT-001).
- Re-sending commands that pre-outbox code lost, or outbox rows that ended `Failed`.
