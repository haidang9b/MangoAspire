# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a shopper checks out a cart with a card, when ShoppingCart.API publishes
  `CartCheckedOutEvent`, then the event carries a `tok_…` payment token and the card's last four
  digits, and has no card number, CVV or expiry field; the token is random, so the same card checked
  out twice gets two different tokens, and it never contains the card number.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 33, Failed: 0.
    xUnit `HandleAsync_When_CheckoutSucceeds_Then_PublishesPaymentTokenAndLast4InsteadOfCard`,
    `HandleAsync_When_SameCardChecksOutTwice_Then_PublishesDifferentTokens`,
    `CartCheckedOutEvent_When_Inspected_Then_HasNoCardDataProperty`.
- [x] AC-2: Given a card number with spaces or dashes, when the checkout handler derives
  `CardLast4`, then it holds the last four digits only (`4111 1111 1111 1234` gives `1234`); given
  fewer than four digits, `CardLast4` is `null` and the payment token is still set.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 33, Failed: 0.
    xUnit `HandleAsync_When_CheckoutSucceeds_Then_PublishesPaymentTokenAndLast4InsteadOfCard`,
    `HandleAsync_When_CardNumberHasFewerThanFourDigits_Then_PublishesNullCardLast4`.
- [x] AC-3: Given a checkout request with an empty card number or an empty CVV, when ShoppingCart.API
  validates it, then validation fails on that field (returned as `400 Bad Request` by the existing
  validation pipeline); with both present it passes.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 33, Failed: 0.
    xUnit `Validate_When_CardDetailMissing_Then_FailsOnThatField`, `Validate_When_CardDetailsPresent_Then_IsValid`.
- [x] AC-4: Given a `CartCheckedOutEvent`, when the orchestrator starts the saga, then the stored
  `context_data` holds the payment token and no card number, CVV or expiry; given an event queued
  before the change (with card fields), the saga still starts and its stored state holds no card data.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 83, Failed: 0.
    xUnit `StartAsync_When_CartCheckedOut_Then_StoresContextWithTokenAndNoCardData`,
    `StartAsync_When_PreTokenMessageArrives_Then_StartsSagaAndStoresNoCardData`.
- [x] AC-5: Given a checkout event, when Orders.API creates the order, then the order keeps the
  card's last four digits only: `OrderHeader` has no card number, CVV, expiry or payment-token
  property, and the database schema matches that model.
  - Evidence: `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> Passed: 20, Failed: 0.
    xUnit `HandleAsync_When_ValidCommand_Then_CreatesOrderAndPublishesEvent`,
    `OrderHeader_When_Inspected_Then_StoresNoCardDataOrToken`.
    `dotnet ef migrations has-pending-model-changes --project src/Services/Orders.API/Orders.API.csproj --startup-project src/Services/Orders.API/Orders.API.csproj`
    -> "No changes have been made to the model since the last migration."
- [x] AC-6: Given a `CreateOrder` command, when Orders.API validates it, then `CardLast4` is accepted
  only as exactly four ASCII digits or `null`; three digits, five digits, letters or a full card
  number are rejected.
  - Evidence: `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> Passed: 20, Failed: 0.
    xUnit `Validate_When_CardLast4Given_Then_ValidOnlyForFourDigitsOrNull`.
- [x] AC-7: Given stock is reserved, when the orchestrator publishes `CreatePaymentCommand` and
  Payments.API turns it into `ProcessPayment.Command`, then both carry the payment token and the
  last four digits, and neither type has a card number, CVV or expiry field.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 83, Failed: 0.
    xUnit `OnStockReservedAsync_When_StockReserved_Then_PublishesPaymentCommandWithTokenAndLast4`.
    `dotnet test tests/Services/Payments.API.Tests/Payments.API.Tests.csproj` -> Passed: 21, Failed: 0.
    xUnit `HandleAsync_When_CommandReceived_Then_SendsProcessPaymentWithTokenAndLast4`,
    `CreatePaymentCommand_When_Inspected_Then_HasNoCardDataProperty`, `Command_When_Inspected_Then_HasNoCardDataProperty`.
- [x] AC-8: Given ShoppingCart's checkout command (which still holds the card) or Orders'
  `CreateOrder.Command`, when the logging, validation and transaction behaviours handle it, then
  their log entries name the command type and contain no request body: no card number or CVV for
  checkout, no payment token or e-mail for the order.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 33, Failed: 0.
    xUnit `HandleAsync_When_TxBehaviorRunsCheckoutCommand_Then_LogsNoCardData`,
    `HandleAsync_When_LoggingBehaviorRunsCheckoutCommand_Then_LogsNoCardData`,
    `HandleAsync_When_ValidationBehaviorRunsCheckoutCommand_Then_LogsNoCardData`.
    `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> Passed: 20, Failed: 0.
    xUnit `HandleAsync_When_CommandRuns_Then_LogsTypeNameButNoRequestBody`.
    Since PERF-API-001 the checkout is not a transaction request;
    `HandleAsync_When_TxBehaviorRunsCheckoutCommand_Then_LogsNoCardData` proves TxBehavior logs nothing for it.
- [x] AC-9: Given a saga started before the change (scrubbed state, no payment token), when its
  stock is reserved, then the orchestrator publishes no `CreatePaymentCommand`; it releases the
  stock, cancels the order with the reason `Saga started before SEC-PCI-001: no payment token` and
  saves `PaymentFailed`. Earlier steps of such a saga (stock reservation) still run without errors.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 83, Failed: 0.
    xUnit `OnStockReservedAsync_When_ContextPredatesPaymentToken_Then_CompensatesInsteadOfPaying`,
    `OnOrderCreatedAsync_When_ContextPredatesPaymentToken_Then_ReservesStockWithoutThrowing`,
    `OnPaymentFailedAsync_When_ContextPredatesPaymentToken_Then_ReleasesStockAndCancelsOrder`,
    `OnStockReservedAsync_When_PreTokenSagaDeliveredTwice_Then_CommitsCompensationOnceWithStepIds`,
    `OnStockReservedAsync_When_PreTokenSagaAlreadyCompensated_Then_EnqueuesNothing`,
    `OnStockReservedAsync_When_PreTokenSagaSaveConflictsOnce_Then_EnqueuesCompensationAgainBeforeTheRetriedSave`,
    `OnStockReservedAsync_When_PreTokenSagaEventIsOutOfOrder_Then_DoesNothing`.
- [x] AC-10: Given a `CreatePaymentCommand` without a payment token (queued before the change, card
  fields included), when Payments.API handles it, then it passes validation, is never charged, and
  publishes `PaymentFailedEvent` with `Payment declined: no payment token`, even when payments are
  configured to succeed.
  - Evidence: `dotnet test tests/Services/Payments.API.Tests/Payments.API.Tests.csproj` -> Passed: 21, Failed: 0.
    xUnit `HandleAsync_When_PreTokenMessageArrives_Then_ForwardsWithoutTokenOrCard`,
    `Validate_When_CommandHasCorrelationId_Then_LeavesTokenAndTotalToHandler` (renamed by BUG-COUPON-001, which also moved the total check to the handler),
    `HandleAsync_When_PaymentTokenMissing_Then_PublishesFailedEventEvenIfPaymentsWouldSucceed`,
    `HandleAsync_When_PaymentTokenMissing_Then_DeclinesWithoutLoggingACharge` (no "Charging order" log).
- [ ] AC-11: Given a shopper on Mango.Web's checkout page, when they submit with the card number or
  the CVV empty, then the browser blocks the submit and no checkout request is sent.
  - Not yet verified: in Mango.Web, open Cart → Checkout, clear the card number (then, separately,
    the CVV) and submit; the browser shows its required-field prompt and ShoppingCart.API receives
    no `POST /api/carts/checkout`.
- [ ] AC-12: Given a shopper on Mango.Web's checkout page, when ShoppingCart.API rejects the
  checkout, then the page is shown again with the message "We could not place your order. Please
  check your details, including the card number and CVV, and try again."
  - Not yet verified: in Mango.Web, remove the `required` attribute from the CVV input with the
    browser's dev tools, submit with an empty CVV, and check the message appears in the page's
    alert banner (`TempData["Error"]`, rendered by `_Layout.cshtml`) above the re-shown form.
- [x] AC-13: Given `order_headers` rows written before the change, when the Orders migration
  `ReplaceCardDataWithLast4` runs, then each row's `card_last4` holds the last four digits of its old
  card number (separators ignored, `null` below four digits), and the `card_number`, `cvv` and
  `expiry_month_year` columns are gone.
  - Evidence: throwaway `pgvector/pgvector:pg18`; `orderdb` built from master's migrations only
    (`dotnet ef migrations script`, `…181508_MoveIntegrationEventLogToOutbox` applied), rows with card
    numbers `4111 1111 1111 1111`, `12-3`, `5555-5555-5555-4444`. `dotnet ef database update --connection …`
    -> "Applying migration '20261204172447_ReplaceCardDataWithLast4'."; `SELECT card_last4 FROM order_headers`
    -> `1111`, NULL, `4444`; `information_schema.columns` lists only `card_last4` of the four.
- [x] AC-14: Given `checkout_saga_states` rows written before the change, when the saga migration
  `ScrubCardDataFromContext` runs, then no `context_data` holds a `CardNumber`, `CVV` or
  `ExpiryMonthYear` key, and its other keys are unchanged.
  - Evidence: same throwaway PostgreSQL; saga databases at master `3f28b2b` and at master `bb6706f`
    (`AddSagaIdempotency`, `AddOutbox` applied), each with a pre-change and a clean saga row.
    `dotnet ef database update --connection …` -> "Applying migration '20261204172536_ScrubCardDataFromContext'.";
    `context_data::jsonb ?| ARRAY['CardNumber','CVV','ExpiryMonthYear']` t -> f; `CartId`, `OrderTotal`
    (42.50) and the cart line kept; a second run of the `UPDATE` -> "UPDATE 0". Re-run after the NUL fix
    on a database at `bb6706f` with rows holding `\u0000`: the pre-change row with a NUL (e1) is scrubbed
    (card keys t -> f, its typed `\\u0000` kept), the token row with a NUL (e2) and the clean row (e3) keep
    their md5; second run -> "UPDATE 0".
- [x] AC-15: Given the full stack on a fresh database with every migration applied, when a customer
  checks out a cart through the gateway, then the saga reaches payment succeeded; and a checkout
  event in the new shape for more than the stock stops at stock reservation.
  - Evidence: `pnpm --dir tests/e2e test` against this branch at `2a6107e` (merged with master
    `bb6706f`; the lead's run on an isolated AppHost with throwaway volumes, 2026-12-05) ->
    `47 passed (56.9s)`, including "the saga records how far each checkout got › a checkout through
    the cart completes and counts as payment succeeded" and "› a checkout for more than the stock
    stops at stock reservation". ShoppingCart.API, Orders.API and Mango.Orchestrators started with
    every migration applied, the three scrub migrations included.
- [x] AC-16: Given a shopper checks out with a card, or a `CartCheckedOutEvent` queued before the
  change (card fields included) reaches the orchestrator, when the resulting message is written to
  `outbox_messages`, then its `content` holds no card number, CVV, expiry or card field name; the
  checkout row still carries the `tok_…` token and the last four digits.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 33, Failed: 0.
    xUnit `HandleAsync_When_CheckoutSucceeds_Then_OutboxRowHoldsNoCardData`.
    `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 83, Failed: 0.
    xUnit `StartAsync_When_PreTokenMessageArrives_Then_StartsSagaAndStoresNoCardData`.
- [x] AC-17: Given `outbox_messages` rows written before the payment token, Pending or Failed
  (`CartCheckedOutEvent` in `shoppingcartdb`; `CreatePaymentCommand`, and `CreateOrderCommand` with the
  card in its nested `Event`, in `sagaorchestratorsdb`), when the `ScrubCardDataFromOutbox` migrations
  run, then no row holds a card number, CVV or expiry key or value, clean and NULL rows are unchanged,
  a second run changes nothing, and a scrubbed Pending row still deserialises into a message without a
  token, which the saga compensates and Payments declines. A row whose text holds a NUL escape
  (`\u0000`) does not stop the migration: with card keys it is scrubbed, without them it stays
  byte-identical, and an `"Event": null` row is left alone.
  - Evidence: same throwaway PostgreSQL, databases at master's schema with seeded rows.
    `dotnet ef database update --connection …` -> "Applying migration '20261205011543_ScrubCardDataFromOutbox'."
    (ShoppingCart) and "'20261205011549_ScrubCardDataFromOutbox'." (saga); card keys t -> f on the five
    pre-change rows, top level and nested; clean and NULL rows keep their md5; PAN/CVV/expiry value
    count 0; a second run of each `UPDATE` -> "UPDATE 0".
    NUL case (second throwaway PostgreSQL, databases at master's schema): the committed SQL failed with
    "unsupported Unicode escape sequence"; after the fix `dotnet ef database update --connection …` ->
    "Applying migration '20261205011543_ScrubCardDataFromOutbox'." and, for the saga at `bb6706f`,
    "'20261204172536_ScrubCardDataFromContext'." then "'20261205011549_ScrubCardDataFromOutbox'.". Rows
    with a NUL and card keys (c1, c2, d1 nested, d2) scrubbed, NUL read as U+FFFD, a typed
    `\\u0000` kept; NUL rows without card keys (c3, d4, d5), clean (c4), NULL (c5, d6) and
    `"Event": null` (d3) rows keep their md5; second run of each `UPDATE` -> "UPDATE 0". The round-2
    rows without NUL scrub to the same md5 as before.
    `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 33, Failed: 0.
    xUnit `Deserialize_When_PendingCheckoutEventWasScrubbed_Then_RelayRebuildsItWithoutTokenOrCard`.
    `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 83, Failed: 0.
    xUnit `Deserialize_When_PendingCreateOrderCommandWasScrubbed_Then_RelayRebuildsItWithoutTokenOrCard`,
    `Deserialize_When_PendingCreatePaymentCommandWasScrubbed_Then_RelayRebuildsItWithoutTokenOrCard`,
    `Create_When_CommandsSerialised_Then_KeysArePascalCaseAsTheScrubSqlExpects`,
    `Create_When_TextHoldsNulOrBackslash_Then_EscapesThemAsTheScrubSqlExpects`.
    `dotnet test tests/Services/Payments.API.Tests/Payments.API.Tests.csproj` -> Passed: 21, Failed: 0.
    xUnit `HandleAsync_When_PreTokenMessageArrives_Then_ForwardsWithoutTokenOrCard` (scrubbed payload case).

## Non-functional
- [x] Security (PCI DSS 3.3.1.2, 3.5.1): no card number, CVV or expiry field remains in Orders.API,
  Mango.Orchestrators, Payments.API or Mango.Events, outside migration history.
  - Evidence: `grep -rniE "CardNumber|\bCVV\b|ExpiryMonthYear" src/Services/Orders.API src/Services/Mango.Orchestrators src/Services/Payments.API src/Shared/Mango.Events --include=*.cs --exclude-dir=Migrations --exclude-dir=bin --exclude-dir=obj`
    -> no output, exit 1 (no matches).
- [x] Security: no new endpoint or unauthenticated surface; no route, the HTTP checkout contract
  (`Mango.RestApis`) or the SPA changed.
  - Evidence: `git diff --name-only origin/master...HEAD -- 'src/**/Routes/**' src/Shared/Mango.RestApis src/UI/mango-ui`
    -> no output (0 files).

## Out of scope (reminder)
- A real tokeniser or payment provider; Payments.API stays simulated.
- Purging dead-letter queues, `VACUUM FULL`, and expiring backups and WAL archives: operator steps
  in `docs/CHECKOUT_SAGA.md` → "Operator clean-up", tracked under the spec's Open questions.
- Changing the HTTP checkout contract or the SPA: the card still reaches ShoppingCart.API once.
- Restoring card data: both migrations are one-way.
- Completing checkouts started before the change: they are compensated, not paid.
- The unused DTOs `CheckoutHeaderDto` and `CheckOutCartRequestDto` (CHORE-CLEANUP-001).
