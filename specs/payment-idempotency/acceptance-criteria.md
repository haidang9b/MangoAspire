# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a `CreatePaymentCommand` for a checkout with no payment yet, when it is handled,
  then the charge runs once and the result follows `PaymentOptions` as before:
  `PaymentSucceededEvent` when payments succeed, otherwise `PaymentFailedEvent` with the reason
  `Payment declined`.
  - Evidence: `dotnet test tests/Services/Payments.API.Tests/Payments.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    42, Skipped:     0, Total:    42`. xUnit
    `HandleAsync_When_PaymentOptionsSucceed_Then_RecordsPaymentAndEnqueuesSuccessEvent`,
    `HandleAsync_When_PaymentOptionsFail_Then_RecordsDeclineAndEnqueuesFailedEvent`,
    `HandleAsync_When_PaymentTokenPresent_Then_LogsTheCharge` (one charge log line).
- [x] AC-2: Given a checkout whose payment was already processed, when the same
  `CreatePaymentCommand` is delivered again, then no second charge runs and the handler returns the
  same result as the first delivery. The message `Id` plays no part, so a re-publish under a new
  `Id` is recognised too.
  - Evidence: xUnit `HandleAsync_When_SameCommandDeliveredTwice_Then_ChargesOnceAndReturnsTheSameResult`
    (2 cases: success and decline; one charge across both deliveries, `second.ShouldBe(first)`, one
    payment row), `HandleAsync_When_PaymentsSettingChangesBetweenDeliveries_Then_RepeatReturnsTheRecordedResult`.
    `ProcessPayment.Command` has no `Id`; the look-up is by `CorrelationId` or `OrderId`
    (`FindRecordedAsync`). Red check: with the look-up disabled, 8 tests failed, among them both
    `SameCommandDeliveredTwice` cases (`Failed!  - Failed:     8, Passed:    34`).
    Live, lead e2e at `9fcd992` (2026-12-05): a `CreatePaymentCommand` for the completed saga
    `8d44892f-5a3a-436a-b21b-9ada8d049b3d`, re-published with a new message id through the RabbitMQ
    management API to `orders-domain.events` / `CreatePaymentCommand` (`{"routed":true}`), left
    `payments` at 1 row for that correlation, `outbox_messages` at 2 rows in total (unchanged),
    `payments.queue` at 0 and `payments.queue.dlx` at 0.
- [x] AC-3: Given a `CreatePaymentCommand` without a payment token, when it is delivered twice, then
  it is declined once with `Payment declined: no payment token`, no charge runs, and the repeat
  returns the same decline.
  - Evidence: xUnit `HandleAsync_When_TokenlessCommandDeliveredTwice_Then_DeclinesOnceAndReturnsTheSameDecline`,
    `HandleAsync_When_PaymentTokenMissing_Then_PublishesFailedEventEvenIfPaymentsWouldSucceed`
    (3 cases), `HandleAsync_When_PaymentTokenMissing_Then_DeclinesWithoutLoggingACharge` (3 cases).
- [x] AC-4: Given two copies of one `CreatePaymentCommand` handled concurrently, when the second
  copy's claim collides with the first copy's payment on a unique index, then the second copy runs
  no charge and returns the first copy's result.
  - Evidence: xUnit `HandleAsync_When_ConcurrentCopyClaimsThePaymentFirst_Then_ReturnsItsResultWithoutCharging`
    (2 cases: `ix_payments_correlation_id`, `ix_payments_order_id`; the winner's decline is returned
    and no charge is logged). The collision is simulated as PostgreSQL reports it (23505 plus the
    index name); two real connections racing are a TEST-INT-001 follow-up. Red check: with the
    lost-race filter broken, both cases failed (`Failed!  - Failed:     3, Passed:    39`).
    Simulated evidence accepted by the lead, 2026-12-05 review triage.
- [x] AC-5: Given a payment recorded for a checkout, when a second payment row with the same
  `CorrelationId` or the same `OrderId` reaches the database, then a unique index rejects it.
  - Evidence: xUnit `OnModelCreating_When_BuiltWithNpgsql_Then_OnePaymentPerCheckoutAndPerOrder`
    (2 cases); migration `20261205062755_Init` creates `ix_payments_correlation_id` and
    `ix_payments_order_id` with `unique: true`. A database actually rejecting the duplicate is a
    TEST-INT-001 follow-up; the model evidence was accepted by the lead, 2026-12-05 review triage.
- [x] AC-6: Given `ProcessPayment.Validator`, when a command is validated, then its rules are
  unchanged: a missing payment token still passes and an order total of 0 still fails.
  - Evidence: the xUnit validator test (3 cases, unchanged from master) when #66 merged;
    `ProcessPayment.Validator` was not in that branch's diff. Since superseded by BUG-COUPON-001,
    which moves the order-total and order-id rules into the handler as declines; the test is now
    `Validate_When_CommandHasCorrelationId_Then_LeavesTokenAndTotalToHandler`.
- [x] AC-7: Given Payments.API, when it starts, then it uses its own database `paymentdb`, declared
  in the AppHost beside the other `postgres.AddDatabase(...)` resources, and applies the `Init`
  migration (the `payments` and `outbox_messages` tables); the model has no pending changes. (OQ-1)
  - Evidence: xUnit `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse`
    (no pending changes; `Init` is listed); `src/Mango.AppHost/AppHost.cs` declares
    `postgres.AddDatabase("paymentdb")` and `payments-api` waits for and references it. Lead e2e at
    `9fcd992` (AppHost from this worktree, Duende, 2026-12-05): `payments-api` running; `paymentdb`
    has `payments`, `outbox_messages` and `__EFMigrationsHistory` = `20261205062755_Init`. On the
    shared dev volume `paymentdb` was first not created (a `template1` collation-version mismatch,
    see `docs/infrastructure/database-schema.md` → New databases on an existing dev volume); the
    lead created it with
    `create database paymentdb template template0`, after which Payments.API started and migrated.
- [x] AC-8: Given a payment claim that fails on any unique constraint other than the two payment
  indexes, when the handler saves it, then the error propagates instead of being treated as a
  repeat. (OQ-1)
  - Evidence: xUnit `HandleAsync_When_ClaimFailsOnAnotherUniqueConstraint_Then_PropagatesTheError`
    (2 cases: `pk_payments`, `pk_outbox_messages`; `DbUpdateException` propagates, nothing charged or
    written).
- [x] AC-9: Given the `payments` table, when its columns are inspected, then it stores the
  correlation id, order id, amount, status and failure reason, and no card data or payment token.
  (OQ-1)
  - Evidence: xUnit `OnModelCreating_When_BuiltWithNpgsql_Then_PaymentsStoreTheOutcomeButNoCardDataOrToken`
    (exactly `id`, `correlation_id`, `order_id`, `amount` as `numeric`, `status`, `failure_reason`,
    `created_at`), `Command_When_Inspected_Then_HasNoCardDataProperty`.
- [x] AC-10: Given a payment that is processed, when the handler records the outcome, then its
  result event is written to `outbox_messages`, with the payment's `Id`, in the same
  `SaveChangesAsync` as the outcome, and the handler no longer depends on `IEventBus`. (OQ-2)
  - Evidence: xUnit `HandleAsync_When_PaymentRecorded_Then_SavesResultEventWithTheOutcome` (the
    outbox row is added in the save that moves the payment to `Succeeded`),
    `HandleAsync_When_PaymentOptionsSucceed_Then_RecordsPaymentAndEnqueuesSuccessEvent` (row `Id` =
    payment `Id`), `Handler_When_Inspected_Then_DoesNotDependOnTheEventBus`.
- [x] AC-11: Given Payments.API's service registration, when the pipeline is built, then the
  behaviours run Logging → Validation → Tx and the outbox relay is registered. (OQ-2)
  - Evidence: xUnit `AddServices_When_Registered_Then_BehavioursRunLoggingValidationThenTransaction`,
    `AddServices_When_Registered_Then_RegistersTheOutboxAndItsRelay`.
- [x] AC-12: Given a recorded payment, when a command arrives for the same `CorrelationId` with a
  different amount or order, or for the same `OrderId` with a different `CorrelationId`, whether
  found by the first look-up or after a lost claim race, then the handler throws
  `DataVerificationException`, runs no charge, writes no row or event, and the recorded payment is
  unchanged. (OQ-3)
  - Evidence: xUnit `HandleAsync_When_RepeatDiffersFromRecordedPayment_Then_ThrowsAndChangesNothing`
    (3 cases: amount, order, correlation),
    `HandleAsync_When_ClaimLosesRaceToPaymentWithDifferentAmount_Then_ThrowsDataVerificationException`.
- [x] AC-13: Given an exact repeat, when it is handled, then nothing is enqueued: the outbox holds
  only the first delivery's result event. (OQ-4)
  - Evidence: xUnit `HandleAsync_When_SameCommandDeliveredTwice_Then_ChargesOnceAndReturnsTheSameResult`
    (one outbox row, `Id` = the payment's), `HandleAsync_When_TokenlessCommandDeliveredTwice_Then_DeclinesOnceAndReturnsTheSameDecline`.
    Live, lead e2e at `9fcd992` (2026-12-05): a `CreatePaymentCommand` for the completed saga
    `8d44892f-5a3a-436a-b21b-9ada8d049b3d`, re-published with a new message id through the RabbitMQ
    management API to `orders-domain.events` / `CreatePaymentCommand` (`{"routed":true}`), left
    `payments` at 1 row for that correlation, `outbox_messages` at 2 rows in total (unchanged),
    `payments.queue` at 0 and `payments.queue.dlx` at 0.
- [x] AC-14: Given the AppHost running from this branch, when a shopper completes a checkout, then
  the saga reaches `Completed`, `paymentdb.payments` holds one `Succeeded` row for its
  `CorrelationId`, and that payment's outbox row is `Published`. (OQ-1, OQ-2)
  - Evidence: lead e2e at `9fcd992` (2026-12-05): `pnpm --dir tests/e2e test` -> `47 passed (43.2s)`,
    including `checkout-health.spec.ts:39` "a checkout through the cart completes and counts as
    payment succeeded". Saga `8d44892f-5a3a-436a-b21b-9ada8d049b3d` has `status_id = 7`
    (Completed); `paymentdb.payments` holds one row for that correlation id, status `1`, amount
    `12.99`; its outbox row `48d764ab-…` is a `PaymentSucceededEvent` with state `2` (Published),
    1 attempt and `published_at` set. The saga stranded by the first run, while `paymentdb` was
    missing (`a8db96a4-…`), completed once Payments.API came up.

## Non-functional
- [x] Security: no new HTTP endpoint; payments store no card data and no payment token (AC-9).
  - Evidence: xUnit `OnModelCreating_When_BuiltWithNpgsql_Then_PaymentsStoreTheOutcomeButNoCardDataOrToken`;
    the branch adds no file under `src/Services/Payments.API/Routes/` and maps no endpoint.
- Performance: one indexed look-up and one insert per new payment, one look-up per repeat; no
  target set.
- Accessibility: not applicable (no UI).

## Out of scope (reminder)
- How a business-invalid first command is declined (BUG-COUPON-001) and the validator's rules.
- Saga timeouts, cart restore and consumer health (REL-SAGA-002).
- Postgres-backed race tests: two real connections racing on the unique index (TEST-INT-001).
- A real payment provider, refunds and partial charges.
