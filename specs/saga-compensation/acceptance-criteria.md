# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given a saga in `StockReserved`, when `PaymentSucceededEvent` arrives, then the saga
  moves to `CompletingOrder` (not `Completed`) and `CompleteOrderCommand` with its `complete-order`
  step id is enqueued before the save; a redelivered `PaymentSucceededEvent` saves and enqueues
  nothing.
- [ ] AC-2: Given a saga in `CompletingOrder`, when `OrderCompletedEvent` arrives, then the saga
  moves to `Completed` and nothing is enqueued; a redelivery, or the event on a saga in any other
  status, saves and enqueues nothing.
- [ ] AC-3: Given an order in Orders.API, when `CompleteOrderCommand` completes it, then
  `OrderCompletedEvent` (the command's correlation id and the order id) is enqueued in Orders'
  outbox before the save that completes the order; for an unknown order no event is enqueued.
- [ ] AC-4: Given sagas in `CompletingOrder`, when an admin reads `GET /api/checkout-health`, then
  they count as in progress and as having reached order created and stock reserved, and not as
  payment succeeded (the Completed tile) until they are `Completed`.
- [ ] AC-5: Given the running stack, when a customer checks out through the cart, then the checkout
  still reaches `Completed` and counts once as payment succeeded on the dashboard.
- [ ] AC-6: Given a saga that fails at stock reservation, at payment, or for a missing payment token,
  when the failure transition runs, then `CheckoutFailedEvent` (id
  `SagaCommandId.For(sagaId, "checkout-failed")`, carrying the cart id, user id, coupon code, every
  cart line's product id and count, and the reason) is enqueued with the other compensation commands
  before the one save; a redelivered failure event enqueues nothing. (OQ-1)
- [ ] AC-7: Given a customer without a cart, when ShoppingCart handles a `CheckoutFailedEvent` for
  them, then a new cart holds the event's lines and coupon. (OQ-1)
- [ ] AC-8: Given a `CheckoutFailedEvent` already handled, when the same event (same id) is delivered
  again, then the cart is not restored a second time: `RestoreCart` is an identified command and
  ShoppingCart registers `IdentifiedBehavior` after `TxBehavior`, with `processed_messages` in its
  model and migrations. (OQ-1)
- [ ] AC-9: Given a `CheckoutFailedEvent` with lines for products that are unknown or delisted in the
  cart's product replica, or with counts over 100 or under 1, when it is handled, then those products
  are skipped, counts are capped at 100 and non-positive lines dropped; an event with nothing left to
  restore creates no cart. (OQ-1)
- [ ] AC-10: Given the running stack, when a checkout for more than the stock fails at stock
  reservation, then the customer's cart holds that product again. (OQ-1)
- [ ] AC-11: Given a customer who already has a cart, when a `CheckoutFailedEvent` is restored, then
  its lines are merged into that cart (a matching line's count is increased, capped at 100; other
  products are added) and the cart keeps its own coupon, or takes the restored one when it has
  none. (OQ-7)
- [ ] AC-12: Given no `SagaTimeout` settings, when the orchestrator starts, then the sweeper uses a
  15-minute timeout, a 1-minute sweep interval and 50 sagas per sweep; `SagaTimeout:Timeout`,
  `SweepInterval` and `BatchSize` override them, and a non-positive value fails start-up
  validation. (OQ-2)
- [ ] AC-13: Given a saga in `Started` not updated for longer than the timeout, when the sweeper runs,
  then the saga moves to `TimedOut` and only `CheckoutFailedEvent` is enqueued, before the same
  save. (OQ-3)
- [ ] AC-14: Given a saga in `OrderCreated` not updated for longer than the timeout, when the sweeper
  runs, then it moves to `TimedOut` with `CancelOrderCommand` (`cancel-order` id) and
  `CheckoutFailedEvent` enqueued, and no `ReleaseProductStockCommand`. (OQ-3)
- [ ] AC-15: Given a saga in `StockReserved` not updated for longer than the timeout, when the
  sweeper runs, then it moves to `TimedOut` with `ReleaseProductStockCommand` (`release-stock` id),
  `CancelOrderCommand` (`cancel-order` id) and `CheckoutFailedEvent` enqueued. (OQ-3)
- [ ] AC-16: Given a saga in `CompletingOrder` not updated for longer than the timeout, when the
  sweeper runs, then its status is unchanged, nothing is enqueued, an Error is logged naming the saga
  and the order, and its `UpdatedDate` is refreshed so it is reported again one timeout later. (OQ-3)
- [ ] AC-17: Given sagas updated within the timeout or in a final status, when the sweeper runs, then
  they are left alone; a saga that moves on between the sweep's query and its timeout is skipped
  with no save. (OQ-3)
- [ ] AC-18: Given two sweeps (two orchestrator instances) timing out the same saga, when the second
  save loses the race (`xmin` or the outbox primary key), then it reloads, finds `TimedOut` and does
  nothing: the compensation is committed once. (OQ-3)
- [ ] AC-19: Given a `TimedOut` saga without an order, when a late `OrderCreatedEvent` arrives, then
  the saga records the order id and enqueues `CancelOrderCommand` (`cancel-order` id) for it; a
  redelivery, or the event on a `TimedOut` saga that already has an order, enqueues nothing. (OQ-3)
- [ ] AC-20: Given a `TimedOut` saga, when a late `StockReservedEvent` arrives, then
  `ReleaseProductStockCommand` with the saga's `release-stock` id is enqueued and the status stays
  `TimedOut`. (OQ-3)
- [ ] AC-21: Given a `TimedOut` saga, when a late `PaymentSucceededEvent` arrives, then an Error is
  logged (a refund is needed), no command is enqueued and the status stays `TimedOut`. (OQ-3)
- [ ] AC-22: Given a cart whose saga ended `TimedOut`, when it checks out again, then a new saga
  starts: `TimedOut` is one of `FailedStatuses`, the partial unique index on `cart_id` excludes it,
  and the model has no pending changes against the migrations. (OQ-3)
- [ ] AC-23: Given a sweep in which one saga's timeout throws, when the sweeper continues, then the
  error is logged and the other stuck sagas in the batch are still timed out. (OQ-3)
- [ ] AC-24: Given the running stack with a short `SagaTimeout:Timeout`, when a checkout's saga is
  stuck in `Started` (e.g. a `CartCheckedOutEvent` whose first name holds a NUL), then after the
  timeout the saga is `TimedOut`, the dashboard counts it as timed out and the customer's cart is
  back. (OQ-3)
- [ ] AC-25: Given a consumer whose setup throws after the connection opens, when the bus has
  started, then `StartAsync` returned without waiting for the setup and the `rabbitmq-consumer`
  health check reports Unhealthy with the exception. (OQ-4)
- [ ] AC-26: Given a consumer whose setup completed, when the health check runs, then it reports
  Healthy; while the setup is still running it reports Degraded; once the consumer channel is
  closed it reports Unhealthy. (OQ-4)
- [ ] AC-27: Given a service that calls `AddRabbitMQEventBus`, when its health checks are built, then
  `rabbitmq-consumer` is registered without the `live` tag, so `/health` includes it and `/alive`
  does not. (OQ-4)
- [ ] AC-28: Given the running stack, when `/health` of a consuming service (e.g. the orchestrator)
  is requested, then it answers Healthy with the consumer up. (OQ-4)
- [ ] AC-29: Given `TimedOut` sagas, when an admin reads `GET /api/checkout-health`, then
  `failedByTimeout` counts them, they count as checked out and in no other step, and checked out
  equals payment succeeded + in progress + every failure bucket. (OQ-6)
- [ ] AC-30: Given the admin checkout-health page, when it renders, then "Timed out" (vi "Hết thời
  gian chờ") is listed among the failure rows and included in the Failed tile;
  `pnpm --dir src/UI/mango-ui lint` and `build` pass. (OQ-6)
- [ ] AC-31: Given the e2e checkout-health spec, when it checks the API and the page, then it expects
  the `failedByTimeout` key and includes it in the Failed tile; it typechecks. (OQ-6)

## Non-functional
- [ ] Security: no new endpoint or unauthenticated surface; `CheckoutFailedEvent` carries no card
  data or payment token.
- [ ] Data: the migrations add no column (an index rebuild in the orchestrator, a new table in
  ShoppingCart), so other branches keep running on the shared dev database.
- [ ] Build: no new compiler warnings against the 107-warning baseline.

## Out of scope (reminder)
- Rejecting control characters at checkout (follow-up 6, OQ-5).
- Refunding a payment that lands after its saga timed out (manual).
- Payments idempotency (REL-PAY-001); failure events for business-invalid saga commands
  (BUG-COUPON-001).
- Health reporting for `RabbitMqStreamConsumer`; probing `/health` from the AppHost.
