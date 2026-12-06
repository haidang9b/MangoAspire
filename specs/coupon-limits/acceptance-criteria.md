# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks.

- [x] AC-1: Given a cart without a coupon whose subtotal is zero, when the shopper checks out
  (`POST /api/carts/checkout`), then it is refused with 400 ("The order total must be greater than
  zero."), the cart is kept and no `CartCheckedOutEvent` is written.
  - Evidence: `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 48, Failed: 0. xUnit `HandleAsync_When_SubtotalIsZero_Then_RefusesAndKeepsCartWithoutWritingEvent`.
- [x] AC-2: Given a `CreatePaymentCommand` with an order total of zero or less, no payment token, or
  an empty order id, when Payments.API handles it, then it publishes `PaymentFailedEvent` with a
  reason naming the problem, logs no charge and returns without throwing, so the message is
  acknowledged rather than dead-lettered.
  - Evidence: `dotnet test tests/Services/Payments.API.Tests/Payments.API.Tests.csproj` -> Passed: 26, Failed: 0. xUnit `HandleAsync_When_OrderTotalNotPositive_Then_PublishesFailedEventWithoutCharging`, `HandleAsync_When_OrderIdMissing_Then_PublishesFailedEventWithoutCharging`, `HandleAsync_When_PaymentTokenMissing_Then_PublishesFailedEventEvenIfPaymentsWouldSucceed`, `Validate_When_CommandHasCorrelationId_Then_LeavesTokenAndTotalToHandler`; the consumer acks any message whose handler returns (`RabbitMQEventBus.OnMessageReceived`).
- [x] AC-3: Given a checkout whose `CreatePaymentCommand` carries a zero total (sent straight to the
  broker, past the cart), when the saga runs, then it ends `PaymentFailed`, the order is cancelled
  and the product's stock returns to its value before the checkout.
  - Evidence: `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05), including "a zero-total payment is declined and the saga gives the stock back (AC-3)" in `tests/e2e/tests/coupon-limits.spec.ts` (checkout health `failedAtPayment` +1, the product's stock back to its value before). Unit side: AC-2 evidence and the existing orchestrator compensation tests.
- [x] AC-4: Given a coupon whose `ExpiresAt` has passed, when anyone looks it up by code, then the
  payload is null (so the cart refuses to apply it); and when a cart that already holds it checks
  out, then checkout is refused with 400 ("has expired") and nothing is counted or published.
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_CouponHasExpired_Then_ReturnsNullData`, `HandleAsync_When_CouponExpired_Then_RefusesAndCountsNothing`, `HandleAsync_When_CouponExpiresLater_Then_CountsUse`; `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 48, Failed: 0. `HandleAsync_When_CouponsApiRefusesTheCoupon_Then_RefusesWithItsReasonAndKeepsCart` (the refusal reason reaches the shopper, nothing is written). E2e: "an expired coupon is unknown to the lookup and refused by the cart (AC-4)" passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05).
- [x] AC-5: Given a coupon with `MaxUses` = N and N uses counted, when any shopper checks out with
  it, then checkout is refused with 400 ("fully redeemed"), no use is counted and no
  `CartCheckedOutEvent` is written. A coupon without `MaxUses` has no total limit. (OQ-2)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_MaxUsesReached_Then_RefusesAsFullyRedeemed`, `HandleAsync_When_OnlyGivenBackUsesFillMaxUses_Then_CountsUse`, `HandleAsync_When_NoLimitsSet_Then_CountsEveryUse`; the race for the last use (the row lock on Postgres): e2e "two shoppers racing for the last use: exactly one checkout counts it (AC-5)" passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05); ShoppingCart `HandleAsync_When_CouponsApiRefusesTheCoupon_Then_RefusesWithItsReasonAndKeepsCart` ("fully redeemed" case: no event).
- [x] AC-6: Given an admin, when they create or update a coupon with `minOrderAmount`, `expiresAt`,
  `maxUses` and `maxUsesPerUser` (each optional), then the values are saved and `GET /api/coupons`
  returns them with each coupon's number of counted uses; `maxUses` or `maxUsesPerUser` below 1, or
  `maxUsesPerUser` above `maxUses`, is refused with 400.
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_LimitsGiven_Then_SavesThemWithExpiryInUtc`, `HandleAsync_When_LimitsGiven_Then_ReplacesTheTermsTogether`, `Validate_When_UseLimitsInvalid_Then_IsInvalid`, `Validate_When_LimitsInvalid_Then_IsInvalid`, `HandleAsync_When_CouponHasLimitsAndUses_Then_ReturnsThemWithCountedUses`. E2e: "an admin sets limits; bad ones are refused (AC-6, AC-11)" passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05).
- [x] AC-7: Given the `coupondb` and `orderdb` databases at master, when this branch's migrations run,
  then they only add nullable columns and new tables, and every existing coupon keeps working with
  no expiry, no minimum and no use limit (apart from the seeded codes' per-customer limit, AC-19).
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `Up_When_Inspected_Then_AddsOnlyNullableColumnsAndNewTables`, `HandleAsync_When_LimitsOmitted_Then_SavesCouponWithoutLimits`, `HandleAsync_When_NoLimitsSet_Then_CountsEveryUse`; `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> Passed: 26, Failed: 0. `Up_When_Inspected_Then_AddsOneNullableColumnOnly`. Lead run: the AppHost started on the shared dev volume with these migrations applied, and the existing coupon flows in `tests/e2e/tests/coupons.spec.ts` passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05).
- [x] AC-8: Given `POST /api/coupon-redemptions`, when it is called without a token, then it answers
  401; and when it is called through the gateway, then the gateway has no route for it (404).
  - Evidence: `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05), including "the redemption endpoint is not routed by the gateway (AC-8)". Lead's manual probe: `POST https://localhost:7000/api/coupon-redemptions` (gateway) -> 404; `POST https://localhost:7002/api/coupon-redemptions` (Coupons.API directly, no token) -> 401. Unit side: `MapCouponRedemptionEndpoints_When_Mapped_Then_RequiresAnAuthenticatedCaller`, `MapCouponRedemptionEndpoints_When_Mapped_Then_SitsOutsideTheGatewaysCouponRoute`.
- [x] AC-9: Given a cart holding a coupon whose discount is at least the cart subtotal (a "100%"
  coupon), when the shopper checks out, then it is refused with 400 ("covers the whole order"),
  the cart is kept, no use is counted and no `CartCheckedOutEvent` is written. (OQ-1)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_DiscountCoversSubtotal_Then_RefusesAndCountsNothing`; `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 48, Failed: 0. `HandleAsync_When_CouponsApiRefusesTheCoupon_Then_RefusesWithItsReasonAndKeepsCart`, `HandleAsync_When_RedeemedDiscountCoversSubtotal_Then_RefusesRatherThanPublishZeroTotal`. E2e: "a coupon worth the whole cart is refused and the cart is kept (AC-9)" passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05).
- [x] AC-10: Given a coupon with a `MinOrderAmount` of M, when a cart whose subtotal is below M checks
  out with it, then it is refused with 400 ("needs an order of at least"); and when the subtotal is at
  least M, then checkout succeeds. (OQ-1)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_SubtotalBelowMinimumOrder_Then_RefusesNamingTheMinimum`, `HandleAsync_When_SubtotalAtMinimumOrder_Then_CountsUse`, `HandleAsync_When_CountedCartNowBelowMinimum_Then_StillRefuses`.
- [x] AC-11: Given an admin creating or updating a coupon, when `minOrderAmount` is set to a value not
  greater than the discount, or with more than 2 decimal places, then it is refused with 400. (OQ-1)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `Validate_When_MinOrderAmountNotAboveDiscountOrFractional_Then_IsInvalid` (create), `Validate_When_LimitsInvalid_Then_IsInvalid` (update).
- [x] AC-12: Given a checkout with a valid coupon, when it succeeds, then exactly one use is counted
  for that shopper and cart before the checkout event is written; and when the same cart's
  redemption is sent again (an HTTP retry or a double submit), then it is still counted once. (OQ-2)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_CouponValid_Then_CountsOneUseAndReturnsDiscount`, `HandleAsync_When_SameCartRedeemedTwice_Then_CountsOneUse`, `HandleAsync_When_CountedCartRetriedAfterDeactivationOrExpiry_Then_HonoursTheCountedUse`; `dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 48, Failed: 0. `HandleAsync_When_CartHoldsCoupon_Then_RedeemsItForThisCartAtTheServerSubtotal`; if Coupons.API cannot be asked, nothing is checked out: `HandleAsync_When_CouponsApiUnreachableOrTimesOut_Then_FailsClosedWithoutWritingEvent`, `HandleAsync_When_CouponsApiFails_Then_FailsClosedWithoutWritingEvent`. E2e: "a once-per-customer coupon works once, then is refused for that customer (AC-12, AC-16)" passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05).
- [x] AC-13: Given a counted use whose checkout's order is cancelled, when Coupons.API receives the
  `OrderCancelledEvent` carrying that cart id and coupon code, then the use is given back and no
  longer counts toward any limit; the same event delivered again changes nothing; and an event
  without a cart id or coupon code changes nothing. (OQ-2)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_EventCarriesCartAndCoupon_Then_GivesTheUseBackKeyedByTheEventId`, `HandleAsync_When_CartHasCountedUse_Then_GivesItBack`, `HandleAsync_When_SameCancellationHandledAgain_Then_ChangesNothing`, `HandleAsync_When_NoCartIdOrNoCoupon_Then_GivesNothingBack`, `AddServices_When_Registered_Then_IdentifiedBehaviorRunsInsideTheTransaction`. The whole loop over the event bus: e2e "a checkout whose saga fails gives the coupon use back (AC-13)" passed in `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05).
- [x] AC-14: Given an order created from a `CartCheckedOutEvent`, when the saga cancels it, then
  Orders.API stores the event's cart id on the order and the `OrderCancelledEvent` it publishes
  carries that cart id and the order's coupon code. (OQ-2)
  - Evidence: `dotnet test tests/Services/Orders.API.Tests/Orders.API.Tests.csproj` -> Passed: 26, Failed: 0. xUnit `HandleAsync_When_EventCarriesCartId_Then_StoresItOnTheOrder`, `HandleAsync_When_OrderCancelled_Then_EventCarriesCartIdAndCouponCode`.
- [x] AC-15: Given a cart whose coupon use was given back, when the same cart checks out again with
  that coupon, then the use is counted again, subject to the limits. (OQ-2)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_CartUseWasGivenBack_Then_CountsItAgain`, `HandleAsync_When_GivenBackCartUseButLimitReachedSince_Then_Refuses`.
- [x] AC-16: Given a coupon with `MaxUsesPerUser` = M and a shopper with M counted uses, when that
  shopper checks out with it, then checkout is refused with 400 ("already used"); another shopper
  can still use it; and a coupon without `MaxUsesPerUser` has no per-shopper limit. (OQ-3)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `HandleAsync_When_ShopperReachedMaxUsesPerUser_Then_RefusesThemButNotAnotherShopper`, `HandleAsync_When_NoLimitsSet_Then_CountsEveryUse`.
- [x] AC-17: Given an admin on `/admin/coupons`, when they create or edit a coupon, then the form
  offers minimum order, expiry date, maximum uses and maximum uses per customer, keeps the saved
  values when editing, and catches the AC-6 and AC-11 mistakes before sending; the list shows
  minimum order, uses (used of maximum) and expiry, and an expired coupon reads "Expired"; all in EN
  and VI. (OQ-4)
  - Evidence: `pnpm --dir tests/e2e test` -> `57 passed (1.4m)` (lead run at `bd4f3c8`, 2026-12-05), including "creates a coupon with limits, keeps them when editing, catches a bad minimum (AC-17)" and "marks an expired coupon, in English and Vietnamese (AC-17)" in `tests/e2e/tests/coupon-limits.spec.ts`. Build side: `pnpm --dir src/UI/mango-ui lint` -> no findings; `pnpm --dir src/UI/mango-ui build` -> `✓ built in 218ms`.
- [x] AC-18: Given a `ReserveProductStockCommand` listing the same product twice, when Products.API
  handles it, then the summed quantity is reserved once; given a quantity of zero or less, or no
  items, then it publishes `StockReservationFailedEvent` without throwing; and given a
  `ReleaseProductStockCommand` listing the same product twice, then the summed quantity is
  released. (OQ-5)
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 91, Failed: 0. xUnit `HandleAsync_When_ProductListedTwice_Then_ReservesTheSummedQuantityOnce`, `HandleAsync_When_QuantityNotPositive_Then_PublishesFailedEventAndKeepsStock`, `HandleAsync_When_NoItems_Then_PublishesFailedEvent`, `Validate_When_ItemsEmptyOrNotPositive_Then_LeavesThemToHandler`, `SumByProduct_When_ProductListedTwice_Then_ReleasesTheSummedQuantityOnce`, `Validate_When_ItemsEmpty_Then_IsValid` (release).
- [x] AC-19: Given the seeded coupons `10OFF`, `20OFF`, `30OFF` and `40OFF`, when this branch's
  migration runs, then each allows one use per customer, and their discount and active flag are
  unchanged. (OQ-6)
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `Up_When_Inspected_Then_LimitsTheFourSeededCodesToOneUsePerShopperOnly`.

## Non-functional
- [x] Security: no new endpoint reachable through the gateway; the redemption endpoint requires an
  authenticated caller and takes the shopper from the token, never from the body.
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 103, Failed: 0. xUnit `MapCouponRedemptionEndpoints_When_BodyNamesAnotherUser_Then_CountsTheUseForTheTokenSubject` (a body `userId` is ignored), `MapCouponRedemptionEndpoints_When_Mapped_Then_RequiresAnAuthenticatedCaller`, `MapCouponRedemptionEndpoints_When_Mapped_Then_SitsOutsideTheGatewaysCouponRoute`. At runtime (AC-8): a direct unauthenticated `POST https://localhost:7002/api/coupon-redemptions` -> 401 and the gateway -> 404 (lead's probe, 2026-12-05). Accepted risk: direct calls where Coupons' port is reachable (spec, Accepted risks and follow-ups).
- [x] Build: no new compiler warnings against the baseline (107); `dotnet format --verify-no-changes`
  reports nothing in the files this ticket touches; `pnpm --dir src/UI/mango-ui lint` and `build`
  clean.
  - Evidence: `dotnet build MangoAspire.sln --no-incremental` -> `107 Warning(s)`, `0 Error(s)` (baseline 107; no new warning line); `dotnet format --verify-no-changes MangoAspire.sln` -> 0 findings in the branch's files (20 in files it does not touch); `pnpm --dir src/UI/mango-ui lint` -> no findings; `pnpm --dir src/UI/mango-ui build` -> `✓ built in 218ms`.

## Out of scope (reminder)
- Saga timeout sweeper, cart restore on failure, later "Completed" (REL-SAGA-002); Payments
  idempotency (REL-PAY-001); auth policies on existing coupon routes and service identity
  (SEC-AUTH-002); percentage discounts; showing limits on the shopper's cart page.
