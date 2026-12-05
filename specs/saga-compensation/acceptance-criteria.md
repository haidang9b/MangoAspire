# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a saga in `StockReserved`, when `PaymentSucceededEvent` arrives, then the saga
  moves to `CompletingOrder` (not `Completed`) and `CompleteOrderCommand` with its `complete-order`
  step id is enqueued before the save; a redelivered `PaymentSucceededEvent` saves and enqueues
  nothing.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `OnPaymentSucceededAsync_When_StockReserved_Then_WaitsForOrdersInCompletingOrder`, `OnPaymentSucceededAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCompleteOrderOnce`.
- [x] AC-2: Given a saga in `CompletingOrder`, when `OrderCompletedEvent` arrives, then the saga
  moves to `Completed` and nothing is enqueued; a redelivery, or the event on a saga in any other
  status, saves and enqueues nothing.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `OnOrderCompletedAsync_When_CompletingOrder_Then_CompletesWithoutEnqueueing`, `OnOrderCompletedAsync_When_DeliveredTwice_Then_CompletesOnce`, `OnOrderCompletedAsync_When_EventIsOutOfOrder_Then_DoesNothing`, `OnOrderCompletedAsync_When_PaymentSucceededThenOrderCompleted_Then_CommitsCompletedWithOneCompleteOrder`. The out-of-order theory has 3 cases.
- [x] AC-3: Given an order in Orders.API, when `CompleteOrderCommand` completes it, then
  `OrderCompletedEvent` (the command's correlation id and the order id) is enqueued in Orders'
  outbox before the save that completes the order; for an unknown order no event is enqueued.
  - Evidence: `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    24`. xUnit `HandleAsync_When_OrderCompleted_Then_SavesOrderCompletedEventWithTheCompletion`, `HandleAsync_When_OrderDoesNotExist_Then_EnqueuesNoEvent`.
- [x] AC-4: Given sagas in `CompletingOrder`, when an admin reads `GET /api/checkout-health`, then
  they count as in progress and as having reached order created and stock reserved, and not as
  payment succeeded (the Completed tile) until they are `Completed`.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `HandleAsync_When_SagasCompletingOrTimedOut_Then_CountsCompletingAsInProgressAndTimedOutApart`.
- [x] AC-5: Given the running stack, when a customer checks out through the cart, then the checkout
  still reaches `Completed` and counts once as payment succeeded on the dashboard.
  - Evidence: Lead e2e on `615a16f` (AppHost from this worktree, Duende), `pnpm --dir tests/e2e test` -> `47 passed (1.1m)`, exit 0: `checkout-health.spec.ts` "a checkout through the cart completes and counts as payment succeeded" passed, the saga completing through `OrderCompletedEvent`; the tolerant step-delta asserts held with a temporary 30 s saga timeout active.
- [x] AC-6: Given a saga that fails at stock reservation, at payment, or for a missing payment token,
  when the failure transition runs, then `CheckoutFailedEvent` (id
  `SagaCommandId.For(sagaId, "checkout-failed")`, carrying the cart id, user id, coupon code, every
  cart line's product id and count, and the reason) is enqueued with the other compensation commands
  before the one save; a redelivered failure event enqueues nothing. (OQ-1)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `OnStockFailedAsync_When_StockReservationFails_Then_EnqueuesCheckoutFailedEventWithTheCart`, `OnPaymentFailedAsync_When_PaymentFails_Then_EnqueuesCheckoutFailedEventWithTheReason`, `OnStockReservedAsync_When_SagaHasNoPaymentToken_Then_EnqueuesCheckoutFailedEvent`, `OnPaymentFailedAsync_When_DeliveredTwice_Then_CommitsOneCheckoutFailedEvent`, `OnStockFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCancelOrderOnce`.
- [x] AC-7: Given a customer without a cart, when ShoppingCart handles a `CheckoutFailedEvent` for
  them, then a new cart holds the event's lines and coupon. (OQ-1)
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    51`. xUnit `HandleAsync_When_CustomerHasNoCart_Then_CreatesCartWithTheLinesAndCoupon`.
- [x] AC-8: Given a `CheckoutFailedEvent` already handled, when the same event (same id) is delivered
  again, then the cart is not restored a second time: `RestoreCart` is an identified command and
  ShoppingCart registers `IdentifiedBehavior` after `TxBehavior`, with `processed_messages` in its
  model and migrations. (OQ-1)
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    51`. xUnit `AddServices_When_Registered_Then_RestoreCartRunsOnceThroughIdentifiedBehaviorInsideTheTransaction`, `HandleAsync_When_CheckoutFailedEventArrives_Then_SendsRestoreCartKeyedOnTheEventId`, `ProcessedMessages_When_ModelBuiltWithNpgsql_Then_MapsToTheProcessedMessagesTable`, `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse`. `IdentifiedBehavior` itself is covered by `tests/Mango.Infrastructure.Tests`.
- [x] AC-9: Given a `CheckoutFailedEvent` with lines for products that are unknown or delisted in the
  cart's product replica, or with counts over 100 or under 1, when it is handled, then those products
  are skipped, counts are capped at 100 and non-positive lines dropped; an event with nothing left to
  restore creates no cart. (OQ-1)
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    51`. xUnit `HandleAsync_When_ProductsAreUnknownOrDelisted_Then_SkipsThem`, `HandleAsync_When_LinesAreOutOfRange_Then_CapsLargeCountsAndDropsTheRest`, `HandleAsync_When_NothingIsLeftToRestore_Then_CreatesNoCart`, `HandleAsync_When_SameProductListedTwice_Then_RestoresOneLineWithTheSum`.
- [x] AC-10: Given the running stack, when a checkout for more than the stock fails at stock
  reservation, then the customer's cart holds that product again. (OQ-1)
  - Evidence: Lead e2e on `615a16f` (AppHost from this worktree, Duende), `pnpm --dir tests/e2e test` -> `47 passed (1.1m)`, exit 0: `checkout-health.spec.ts` "a checkout for more than the stock stops at stock reservation and gives the cart back" passed, including its restored-cart assertion (the product back in the customer's cart, count capped at 100).
- [x] AC-11: Given a customer who already has a cart, when a `CheckoutFailedEvent` is restored, then
  its lines are merged into that cart (a matching line's count is increased, capped at 100; other
  products are added) and the cart keeps its own coupon, or takes the restored one when it has
  none. (OQ-7)
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    51`. xUnit `HandleAsync_When_CustomerHasACart_Then_MergesTheLinesAndKeepsItsCoupon`, `HandleAsync_When_CurrentCartHasNoCoupon_Then_TakesTheRestoredCoupon`, `HandleAsync_When_MergedCountPassesTheLineLimit_Then_CapsIt`.
- [x] AC-12: Given no `SagaTimeout` settings, when the orchestrator starts, then the sweeper uses a
  15-minute timeout, a 1-minute sweep interval and 50 sagas per sweep; `SagaTimeout:Timeout`,
  `SweepInterval` and `BatchSize` override them, and a non-positive value fails start-up
  validation. (OQ-2)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `SagaTimeoutOptions_When_NotConfigured_Then_UsesTheDecidedDefaults`, `SagaTimeoutOptions_When_Configured_Then_BindsTheSagaTimeoutSection`, `SagaTimeoutOptions_When_NotPositive_Then_FailsValidation`, `SweepAsync_When_Sweeping_Then_LooksForSagasOlderThanTheTimeoutInBatches`. The validation theory has 3 cases.
- [x] AC-13: Given a saga in `Started` not updated for longer than the timeout, when the sweeper runs,
  then the saga moves to `TimedOut` and only `CheckoutFailedEvent` is enqueued, before the same
  save. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TimeOutAsync_When_StuckInStarted_Then_TimesOutAndOnlyGivesTheCartBack`, `SweepAsync_When_SagasStuckPastTheTimeout_Then_TimesOutEachAndLeavesTheRest`.
- [x] AC-14: Given a saga in `OrderCreated` not updated for longer than the timeout, when the sweeper
  runs, then it moves to `TimedOut` with `CancelOrderCommand` (`cancel-order` id) and
  `CheckoutFailedEvent` enqueued, and no `ReleaseProductStockCommand`. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TimeOutAsync_When_StuckInOrderCreated_Then_CancelsTheOrderWithoutReleasingStock`.
- [x] AC-15: Given a saga in `StockReserved` not updated for longer than the timeout, when the
  sweeper runs, then it moves to `TimedOut` with `ReleaseProductStockCommand` (`release-stock` id),
  `CancelOrderCommand` (`cancel-order` id) and `CheckoutFailedEvent` enqueued. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TimeOutAsync_When_StuckInStockReserved_Then_ReleasesStockCancelsOrderAndGivesTheCartBack`, `TimeOutAsync_When_TwoSweepsTimeOutTheSameSaga_Then_CommitsTheCompensationOnce`.
- [x] AC-16: Given a saga in `CompletingOrder` not updated for longer than the timeout, when the
  sweeper runs, then its status is unchanged, nothing is enqueued, an Error is logged naming the saga
  and the order, and its `UpdatedDate` is refreshed so it is reported again one timeout later. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TimeOutAsync_When_StuckInCompletingOrder_Then_ReportsItWithoutCompensating`, `TimeOutAsync_When_StuckInCompletingOrder_Then_RefreshesUpdatedDateSoTheNextReportIsATimeoutLater`.
- [x] AC-17: Given sagas updated within the timeout or in a final status, when the sweeper runs, then
  they are left alone; a saga that moves on between the sweep's query and its timeout is skipped
  with no save. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TimeOutAsync_When_UpdatedAfterTheCutOff_Then_SkipsWithoutSaving`, `TimeOutAsync_When_SagaIsFinal_Then_SkipsWithoutSaving`, `TimeOutAsync_When_ReplyWinsTheRace_Then_RechecksAndLeavesTheSagaToTheReply`, `FindStuckAsync_When_SagasWaitPastTheCutOff_Then_ReturnsThoseInTimeoutStatusesOldestFirst`, `FindStuckAsync_When_MoreStuckThanTheBatch_Then_ReturnsTheLongestWaiting`. The final-status theory has 5 cases.
- [x] AC-18: Given two sweeps (two orchestrator instances) timing out the same saga, when the second
  save loses the race (`xmin` or the outbox primary key), then it reloads, finds `TimedOut` and does
  nothing: the compensation is committed once. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TimeOutAsync_When_AnotherInstanceTimesItOutFirst_Then_RechecksAndDoesNothing`, `TimeOutAsync_When_TwoSweepsTimeOutTheSameSaga_Then_CommitsTheCompensationOnce`, `SaveAsync_When_StepCommandIdAlreadyCommitted_Then_ThrowsConcurrencyExceptionAndClearsTracker`. (the last: the outbox-key race surfaces as a concurrency conflict, REL-SAGA-001).
- [x] AC-19: Given a `TimedOut` saga without an order, when a late `OrderCreatedEvent` arrives, then
  the saga records the order id and enqueues `CancelOrderCommand` (`cancel-order` id) for it; a
  redelivery, or the event on a `TimedOut` saga that already has an order, enqueues nothing. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `OnOrderCreatedAsync_When_SagaTimedOutBeforeTheOrder_Then_RecordsAndCancelsTheLateOrder`, `OnOrderCreatedAsync_When_TimedOutSagaAlreadyHasItsOrder_Then_DoesNothing`, `OnOrderCreatedAsync_When_LateOrderDeliveredTwice_Then_CommitsOneCancelOrder`.
- [x] AC-20: Given a `TimedOut` saga, when a late `StockReservedEvent` arrives, then
  `ReleaseProductStockCommand` with the saga's `release-stock` id is enqueued and the status stays
  `TimedOut`. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `OnStockReservedAsync_When_SagaTimedOut_Then_ReleasesTheLateReservation`.
- [x] AC-21: Given a `TimedOut` saga, when a late `PaymentSucceededEvent` arrives, then an Error is
  logged (a refund is needed), no command is enqueued and the status stays `TimedOut`. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `OnPaymentSucceededAsync_When_SagaTimedOut_Then_ReportsTheRefundAndEnqueuesNothing`.
- [x] AC-22: Given a cart whose saga ended `TimedOut`, when it checks out again, then a new saga
  starts: `TimedOut` is one of `FailedStatuses`, the partial unique index on `cart_id` excludes it,
  and the model has no pending changes against the migrations. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `TryStartAsync_When_CartsEarlierSagaFailed_Then_StartsNewSaga`, `CartIndexFilter_When_ModelIsBuiltForPostgres_Then_LeavesOutEveryFailedStatusIncludingTimedOut`, `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse`. The first theory now includes `TimedOut`.
- [x] AC-23: Given a sweep in which one saga's timeout throws, when the sweeper continues, then the
  error is logged and the other stuck sagas in the batch are still timed out. (OQ-3)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `SweepAsync_When_OneSagaFails_Then_StillTimesOutTheOthers`.
- [x] AC-24: Given the running stack with a short `SagaTimeout:Timeout`, when a checkout's saga is
  stuck in `Started` (e.g. a `CartCheckedOutEvent` whose first name holds a NUL), then after the
  timeout the saga is `TimedOut`, the dashboard counts it as timed out and the customer's cart is
  back. (OQ-3)
  - Evidence: lead manual check on `615a16f`, with a temporary, uncommitted `SagaTimeout: { Timeout: 00:00:30, SweepInterval: 00:00:10 }` in the orchestrator's `appsettings.Development.json` (reverted afterwards): a `CartCheckedOutEvent` published to `carts.events` for the seed customer with `FirstName: "A\u0000B"`, cart id `af6947b1-f37a-4947-87f3-4b3b135a1f82`, 1 × Aloo Gobi. The saga stuck in Started and, after the gate (consumer consuming for at least 30 s), `checkout_saga_states` row `998f0598-be66-4d61-acdf-ef6a21268f7d` showed `status_id = 10` (TimedOut, `updated_date` 07:59:19Z); the customer's cart line for that product went 0 -> 1 at about t+40 s (checkout under 1 h old). The dashboard's "Timed out" count follows from that status-10 row (`HandleAsync_When_SagasCompletingOrTimedOut_Then_CountsCompletingAsInProgressAndTimedOutApart`); it was not read separately for this saga.
- [x] AC-25: Given a consumer whose setup throws after the connection opens, when the bus has
  started, then `StartAsync` returned without waiting for the setup and the `rabbitmq-consumer`
  health check reports Unhealthy with the exception. (OQ-4)
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    14`. xUnit `StartAsync_When_ConsumerSetupThrowsAfterConnecting_Then_ReportsUnhealthyWithTheError`, `StartAsync_When_BrokerNotReachableYet_Then_ReturnsAtOnceAndReportsDegradedUntilStopped`.
- [x] AC-26: Given a consumer whose setup completed, when the health check runs, then it reports
  Healthy; while the setup is still running it reports Degraded; once the consumer channel is
  closed it reports Unhealthy. (OQ-4)
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    14`. xUnit `CheckHealthAsync_When_ConsumerStarted_Then_ReportsHealthyUntilTheChannelCloses`, `StartAsync_When_BrokerNotReachableYet_Then_ReturnsAtOnceAndReportsDegradedUntilStopped`.
- [x] AC-27: Given a service that calls `AddRabbitMQEventBus`, when its health checks are built, then
  `rabbitmq-consumer` is registered without the `live` tag, so `/health` includes it and `/alive`
  does not. (OQ-4)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `AddRabbitMQEventBus_When_Registered_Then_AddsTheConsumerCheckToHealthButNotToAlive`.
- [x] AC-28: Given the running stack, when `/health` of a consuming service (e.g. the orchestrator)
  is requested, then it answers Healthy with the consumer up. (OQ-4)
  - Evidence: lead manual check on `615a16f`: `GET https://localhost:7006/health` on mango-saga-orchestrators -> `Healthy`. `/health` aggregates every check, so `rabbitmq-consumer` was Healthy too (Degraded or Unhealthy would show).
- [x] AC-29: Given `TimedOut` sagas, when an admin reads `GET /api/checkout-health`, then
  `failedByTimeout` counts them, they count as checked out and in no other step, and checked out
  equals payment succeeded + in progress + every failure bucket. (OQ-6)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   141`. xUnit `HandleAsync_When_SagasCompletingOrTimedOut_Then_CountsCompletingAsInProgressAndTimedOutApart`, `HandleAsync_When_NoSagas_Then_ReturnsAllZeros`.
- [x] AC-30: Given the admin checkout-health page, when it renders, then "Timed out" (vi "Hết thời
  gian chờ") is listed among the failure rows and included in the Failed tile;
  `pnpm --dir src/UI/mango-ui lint` and `build` pass. (OQ-6)
  - Evidence: `pnpm --dir src/UI/mango-ui lint` -> `eslint .` with no findings; `pnpm --dir src/UI/mango-ui build` -> `built in 246ms`. The "Timed out" row and Failed tile are in `AdminCheckoutHealthPage.tsx` (`FAILURES`).
- [x] AC-31: Given the e2e checkout-health spec, when it checks the API and the page, then it expects
  the `failedByTimeout` key and includes it in the Failed tile; it typechecks. (OQ-6)
  - Evidence: `pnpm --dir tests/e2e typecheck` -> `tsc --noEmit`, exit 0. `checkout-health.spec.ts` lists `failedByTimeout` in the key list and in the Failed tile sum; the run itself is with the lead's e2e (AC-5, AC-10).

- [x] AC-32: Given the orchestrator's event-bus consumer is not consuming, or has consumed without
  a break for less than `SagaTimeout:Timeout` (just after a restart, during or after a broker
  outage), when a sweep is due, then no saga is timed out. (OQ-8)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   166`. xUnit `SweepAsync_When_ConsumerHasNotConsumedForAWholeTimeout_Then_TimesOutNothing`, `SweepAsync_When_ConsumerHasConsumedForAWholeTimeout_Then_Sweeps`, `SweepAsync_When_OrchestratorJustRestartedWithAPaidSagaStuck_Then_LeavesItForItsQueuedReply`. The first theory has 3 cases.
- [x] AC-33: Given the RabbitMQ consumer, then `ConsumingSince` is null before it consumes and after
  a failed start-up, set once it consumes, null while its channel is closed, and a new, later value
  once the channel is open again. (OQ-8)
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    26`. xUnit `ConsumingSince_When_ConsumerStartsThenItsChannelCloses_Then_IsSetResetAndRestarted` (a manual clock: the reopened period starts 6 minutes later), `ConsumingSince_When_ChannelShutsDownAndRecoversBetweenTwoReads_Then_StartsALaterPeriod` (the shutdown event alone restarts it), `ConsumingSince_When_ConsumerIsCancelledAndRegisteredAgainBetweenTwoReads_Then_StartsALaterPeriod`, `ConsumingSince_When_SetupFails_Then_StaysNull`.
- [x] AC-34: Given a stuck saga whose awaited command (`create-order` in Started, `reserve-stock` in
  OrderCreated, `create-payment` in StockReserved) is still Pending or Failed in the outbox, when it
  times out, then that row is deleted in the same save as the compensation. (OQ-8)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   166`. xUnit `TimeOutAsync_When_AwaitedCommandNeverLeftTheOutbox_Then_DeletesItWithTheCompensation`, `TimeOutAsync_When_AwaitedCommandEndedFailed_Then_DeletesItSoAnOperatorRetryCannotSendIt`, `TimeOutAsync_When_AwaitedCommandWasAttemptedButIsStillPending_Then_DeletesItWithTheCompensation`, `DiscardUnsentCommandAsync_When_CommandNeverLeftTheOutbox_Then_TheNextSaveDeletesIt`, `DiscardUnsentCommandAsync_When_CommandWasAttempted_Then_DeletesItButReportsItMayHaveGoneOut`, `DiscardUnsentCommandAsync_When_CommandPublishedOrNotStored_Then_ReportsItWentOut`. The first theory has 3 cases.
- [x] AC-35: Given that command InProgress (a relay is publishing it), or claimed by a relay between
  the timeout's read and its save, when the sweep reaches the saga, then the saga is left unchanged
  for the next sweep. (OQ-8)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   166`. xUnit `TimeOutAsync_When_AwaitedCommandIsBeingPublished_Then_LeavesTheSagaForTheNextSweep`, `TimeOutAsync_When_RelayClaimsTheCommandBeforeTheSave_Then_RechecksAndLeavesTheSaga`, `DiscardUnsentCommandAsync_When_CommandIsBeingPublished_Then_ReportsItAndKeepsIt`, `DiscardUnsentCommandAsync_When_RelayClaimsTheRowBeforeTheSave_Then_TheSaveIsALostRaceAndTheRowStays`. What is proven: the orchestrator's re-check after a lost save (mocks), and that a relay claim between the read and the save makes the save fail on the row's concurrency stamp with the row kept (EF InMemory). Not exercised: that PostgreSQL rolls back the saga's half of that same `SaveChanges` (transaction semantics; InMemory has none) — pending lead live check / TEST-INT-001.
- [x] AC-36: Given a saga timing out in StockReserved whose `CreatePaymentCommand` was published, or
  was attempted at least once (a Pending row with attempts, or a Failed row, which may have reached
  Payments), when it is compensated, then the timeout is logged at Error with "payment outcome
  unknown" and the correlation id, and an attempted row's attempts and last error are logged before
  it is deleted; when the command was discarded without any publish attempt, at Warning. (OQ-8)
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   166`. xUnit `TimeOutAsync_When_StockReservedAndThePaymentCommandWentOut_Then_LogsPaymentOutcomeUnknownAtError`, `TimeOutAsync_When_PaymentCommandWasAttemptedThenDiscarded_Then_LogsTheAttemptsAndPaymentOutcomeUnknown`, `TimeOutAsync_When_PaymentCommandWasNeverSent_Then_LogsAWarningNotAnError`.
- [x] AC-37: Given the connection drops while the consumer is being set up, when the start-up
  continues, then it drops the half set-up channel, waits for the connection again and ends
  consuming (Healthy); a refusal that is not a lost connection (403, 406, 530) ends Unhealthy
  without a retry.
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    26`. xUnit `StartAsync_When_ConnectionDropsDuringSetup_Then_WaitsForItAgainAndConsumes`, `StartAsync_When_ABindingFailsBecauseTheConnectionClosed_Then_DropsThatChannelAndSetsUpAgain`, `StartAsync_When_ChannelRefusesTheSetup_Then_ReportsUnhealthyWithoutRetrying`. The theory has 3 cases.
- [x] AC-38: Given a `TimedOut` saga whose `release-stock` command is already in the outbox, when a
  late `StockReservedEvent` arrives (or is redelivered), then nothing is enqueued or saved.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> `Passed!  - Failed:     0, Passed:   166`. xUnit `OnStockReservedAsync_When_ReleaseIsAlreadyInTheOutbox_Then_ChangesNothing`, `OnStockReservedAsync_When_LateReservationDeliveredTwice_Then_CommitsOneReleaseAndSavesOnce`.
- [x] AC-39: Given a failure, then `CheckoutFailedEvent.CheckedOutAt` is the checkout time (the
  `CartCheckedOutEvent`'s creation time); when ShoppingCart handles an event whose checkout is more
  than 1 hour old, then no cart is created or changed and it is logged, and within 1 hour the cart
  is restored. (OQ-9)
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    54`. xUnit `HandleAsync_When_CheckoutIsOlderThanTheRestoreBound_Then_LeavesTheCartAlone`, `HandleAsync_When_CheckoutIsWithinTheRestoreBound_Then_RestoresTheCart`, `HandleAsync_When_CheckoutFailedEventArrives_Then_SendsRestoreCartKeyedOnTheEventId`. Orchestrator: `OnStockFailedAsync_When_StockReservationFails_Then_EnqueuesCheckoutFailedEventWithTheCart` asserts `CheckedOutAt`.
- [x] AC-40: Given a restore whose new cart collides with the customer's concurrent first add-to-cart
  on `ix_cart_headers_user_id`, when it is saved, then it rolls back to its savepoint and merges the
  lines into the cart that won, instead of being dead-lettered.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    54`. xUnit `HandleAsync_When_FirstAddToCartWinsTheRace_Then_MergesIntoThatCart`. What is proven: on the unique violation the rejected cart and lines are detached and the lines merge into the winner's cart (EF InMemory, the violation simulated by an interceptor). Not exercised: the savepoint rollback, since InMemory has no transaction — pending lead live check / TEST-INT-001.

- [x] AC-41: Given the consumer channel stays open, when the broker cancels the consumer (e.g. its
  queue was deleted), then `ConsumingSince` is null and the `rabbitmq-consumer` check reports
  Unhealthy; a consumer that is registered again starts a later period.
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    26`. xUnit `ConsumingSince_When_BrokerCancelsTheConsumer_Then_IsNullAndHealthIsUnhealthy`, `ConsumingSince_When_ConsumerIsCancelledAndRegisteredAgainBetweenTwoReads_Then_StartsALaterPeriod`.
- [x] AC-42: Given a delivered message, when its handler succeeds or throws, then the ack (and the
  dead-letter publish) go to the channel that delivered it, not to whichever consumer channel the bus
  holds now.
  - Evidence: `dotnet test tests/EventBus.RabbitMQ.Tests/EventBus.RabbitMQ.Tests.csproj` -> `Passed!  - Failed:     0, Passed:    26`. xUnit `OnMessageReceived_When_Handled_Then_AcksOnTheChannelThatDeliveredIt`, `OnMessageReceived_When_HandlerThrows_Then_DeadLettersAndAcksOnTheChannelThatDeliveredIt`.

## Non-functional
- [x] Security: no new endpoint or unauthenticated surface; `CheckoutFailedEvent` carries no card
  data or payment token.
  - Evidence: `git diff origin/master --name-only -- "src/Services/*/Routes"` -> no files; `grep -c PaymentToken src/Shared/Mango.Events/Orders/CheckoutFailedEvent.cs` -> `0`.
- [x] Data: the migrations add no column (an index rebuild in the orchestrator, a new table in
  ShoppingCart), so other branches keep running on the shared dev database.
  - Evidence: `grep -c AddColumn` on `20261205063207_AddSagaTimeout.cs` and `20261205063340_AddProcessedMessages.cs` -> `0` and `0`.
- [x] Build: no new compiler warnings against the 107-warning baseline.
  - Evidence: `dotnet build MangoAspire.sln --no-incremental` -> `107 Warning(s)`, `0 Error(s)` (baseline on `origin/master` `2237ea0`: `107 Warning(s)`).

## Out of scope (reminder)
- Rejecting control characters at checkout (follow-up 6, OQ-5).
- Refunding a payment that lands after its saga timed out (manual).
- Payments idempotency (REL-PAY-001); failure events for business-invalid saga commands
  (BUG-COUPON-001).
- Health reporting for `RabbitMqStreamConsumer`; probing `/health` from the AppHost.
