# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks.

- [x] AC-1: Given coupons that are active and inactive, when an admin lists coupons
  (`GET /api/coupons`), then every coupon is returned, ordered by code, with its id, code, discount
  amount and active flag.
  - Evidence: `dotnet test tests/Services/Coupons.API.Tests/Coupons.API.Tests.csproj` -> Passed: 35. xUnit `HandleAsync_When_ActiveAndInactiveCouponsExist_Then_ReturnsAllOrderedByCode`.
- [x] AC-2: Given a valid code and a positive amount, when an admin creates a coupon
  (`POST /api/coupons`), then an active coupon is saved with the code trimmed and upper-cased, and
  its id is returned.
  - Evidence: xUnit `HandleAsync_When_CodeIsNew_Then_SavesActiveCouponWithUpperCasedCode` (upper-casing); the SPA trims before sending and the validator refuses surrounding whitespace (`Validate_When_CodeIsMalformed_Then_IsInvalid`).
- [x] AC-3: Given a coupon `SUMMER10` exists, when an admin creates `summer10`, then the request is
  refused with "already exists" and nothing is saved.
  - Evidence: xUnit `HandleAsync_When_CodeExistsInAnotherCase_Then_ThrowsDataVerificationException`; when two admins create it at once, `HandleAsync_When_UniqueIndexRejectsAConcurrentDuplicate_Then_ThrowsDataVerificationException`.
- [x] AC-4: Given a create request with an empty code, a code over 50 characters, a code with
  characters other than letters, digits, `-` and `_`, or an amount of zero or less, when it is
  validated, then it is refused.
  - Evidence: xUnit `Validate_When_CodeIsMalformed_Then_IsInvalid`, `Validate_When_CodeIsLongerThan50_Then_IsInvalid`, `Validate_When_DiscountAmountIsNotPositive_Then_IsInvalid`.
- [x] AC-5: Given an existing coupon, when an admin updates its discount (`PUT /api/coupons/{id}`)
  with a positive amount, then its amount changes and its code and active flag do not. An unknown id
  is refused with "Coupon not found"; an amount of zero or less is refused by validation.
  - Evidence: xUnit `HandleAsync_When_CouponExists_Then_UpdatesDiscountButNotCodeOrStatus`, `HandleAsync_When_CouponIsInactive_Then_StaysInactive`, `HandleAsync_When_CouponNotFound_Then_ThrowsDataVerificationException`, `Validate_When_DiscountAmountIsNotPositive_Then_IsInvalid`.
- [x] AC-6: Given an inactive coupon, when anyone looks it up by code (`GET /api/coupons/{code}`),
  then the payload is null, so ShoppingCart refuses to apply it and refuses checkout for a cart
  holding it.
  - Evidence (e2e): "the cart refuses to apply it, and checkout refuses a cart that already holds it" in `tests/e2e/tests/coupons.spec.ts`, part of `pnpm --dir tests/e2e test` -> `22 passed (32.0s)`.
  - Evidence: xUnit `HandleAsync_When_CouponIsInactive_Then_ReturnsNullData`; ShoppingCart xUnit `HandleAsync_When_CouponUnknownOrInactive_Then_ThrowsAndLeavesCartUnchanged` and `HandleAsync_When_CouponNoLongerExists_Then_ThrowsDataVerificationException` (`dotnet test tests/Services/ShoppingCart.API.Tests/ShoppingCart.API.Tests.csproj` -> Passed: 16).
- [x] AC-7: Given a caller that is anonymous, lacks the admin role, or lacks the `mango` scope, when
  it lists, creates or updates coupons, then it is refused. The admin role is matched in any letter
  case and under both claim types. `GET /api/coupons/{code}` stays open.
  - Evidence: xUnit (shared policy, tested in `Mango.Orchestrators.Tests`) `AddAdminPolicy_When_Anonymous_Then_Denies`, `AddAdminPolicy_When_CustomerRole_Then_Denies`, `AddAdminPolicy_When_AdminWithoutMangoScope_Then_Denies`, `AddAdminPolicy_When_AdminWithMangoScope_Then_Allows`, `MapCouponEndpoints_When_AdminEndpoint_Then_RequiresAdminPolicy`.
  - Evidence (real tokens through the gateway): `pnpm --dir tests/e2e test` -> `22 passed (32.0s)`, including "reject an anonymous caller with 401", "forbid a customer with 403" and "leave the lookup by code open to anonymous callers".
  - Superseded in part (2026-12-05): the last sentence no longer holds. SEC-AUTH-002 decided that the
    lookup by code requires the `mango` scope (`specs/token-audience/open-questions.md`, OQ-1), so its
    anonymous-lookup unit and e2e tests were replaced. The admin part of this AC is unchanged.
- [x] AC-8: Given an admin in the SPA, when they open `/admin/coupons` (linked from the navbar), then
  they can list, create, edit, deactivate and reactivate coupons; a non-admin is sent home by
  `AdminRoute`.
  - Evidence: `pnpm --dir tests/e2e test` -> `22 passed (32.0s)`: "creates, edits, deactivates and reactivates a coupon, with no console errors", "catches a malformed code, extra decimals and a duplicate code without sending anything", "says a code is taken in Vietnamese when the page is in Vietnamese", "is not linked, and opening it sends the customer home".
- [x] AC-9: Given an existing coupon, when an admin sets its status (`PUT /api/coupons/{id}/status`),
  then only its active flag changes; an unknown id is refused with "Coupon not found".
  - Evidence: xUnit `HandleAsync_When_Deactivated_Then_IsInactiveAndDiscountUnchanged`, `HandleAsync_When_Reactivated_Then_IsActive`, `HandleAsync_When_CouponNotFound_Then_ThrowsDataVerificationException` (in `SetCouponStatusTests.cs`).

- [x] AC-10: Given a discount amount with more than 2 decimal places, when an admin creates a coupon
  or updates its discount, then it is refused, so a fraction of a cent never reaches an order total.
  - Evidence: xUnit `Validate_When_DiscountHasMoreThanTwoDecimals_Then_IsInvalid` (CreateCoupon and UpdateCoupon), `Validate_When_DiscountHasAtMostTwoDecimals_Then_IsValid`; e2e API refusal of `2.555` and the form's refusal before sending, in `pnpm --dir tests/e2e test` -> `22 passed (32.0s)`.

## Non-functional
- [x] Security: no new unauthenticated surface; every write endpoint requires the `Admin` policy
  server-side. (Self-registration as Admin, which undercuts this, is SEC-REGISTER-001.)
  - Evidence: xUnit `MapCouponEndpoints_When_AdminEndpoint_Then_RequiresAdminPolicy`; e2e "reject an anonymous caller with 401" and "forbid a customer with 403".
- [x] Build: no new nullable warnings; `pnpm lint` and `pnpm build` clean.
  - Evidence: `pnpm --dir src/UI/mango-ui build` -> `✓ built in 594ms`; `dotnet build MangoAspire.sln` -> `0 Error(s)`, no warnings in Coupons.API.

## Out of scope (reminder)
- Deleting coupons, renaming codes, percentage discounts, expiry, usage limits, Mango.Web admin,
  product-admin auth.
