# Acceptance criteria

Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line.

- [x] AC-1: Given a new coupon with no code and a discount of 0, when it is posted to `/api/coupons`, then
  the answer is 400, `validationErrors` has one entry for `code` and one for `discountAmount`, each with its
  message, and `errorMessage` is the message for `code`.
  - Evidence: xUnit `MapCouponEndpoints_When_CreatingACouponWithTwoInvalidFields_Then_Answers400WithBothErrors`. Red before the change, green after.
- [x] AC-2: Given one field that breaks two rules, when the request is validated, then `validationErrors` has
  two entries for that field, one per message.
  - Evidence: xUnit `HandleAsync_When_AFieldBreaksTwoRules_Then_ReturnsEveryErrorInRuleOrder`. Red before the change, green after.
- [x] AC-3: Given a checkout with an invalid email and no phone, when it is posted to `/api/carts/checkout`,
  then `validationErrors` names the fields `email` and `phone`, as the client sent them.
  - Evidence: xUnit `MapCartApi_When_TheBodyIsInvalid_Then_NamesTheFieldsAsTheClientSentThem`, checkout case. Red before the change, green after.
- [x] AC-4: Given a request that a business rule refuses, when the service answers 400, then the body is
  exactly `data`, `isError` and `errorMessage`, with no `validationErrors`.
  - Evidence: xUnit `ToHttpResult_When_HandlerReturnedAnError_Then_Answers400` and
    `ToHttpResult_When_HandlerReturnedAnError_Then_AnswersAsTheExceptionHandlerDoes`. A regression guard: green before and after.
- [x] AC-5: Given a successful request, when the service answers, then the body is exactly `data`, `isError`
  and `errorMessage`, with no `validationErrors`.
  - Evidence: xUnit `ToHttpResult_When_Successful_Then_Answers200WithTheUnchangedBody`. A regression guard: green before and after.
- [x] AC-6: Given Coupons.API answers ShoppingCart's checkout with a 400 that has `validationErrors`, when the
  checkout is refused, then its reason is still Coupons.API's `errorMessage`.
  - Evidence: xUnit `HandleAsync_When_CouponsApiRefusesWithValidationErrors_Then_StillRefusesWithItsReason`. A regression guard: green before and after.
- [x] AC-7: Given a command from the event bus with two invalid fields, when its integration handler calls
  `ThrowIfInvalid()`, then the exception names both fields and their rules, and contains no validation
  message and no submitted value.
  - Evidence: xUnit `ThrowIfInvalid_When_RequestWasInvalid_Then_ThrowsEveryFieldAndRuleButNoMessage`. Red before the change, green after.
- [x] AC-8: Given a saga step that returned its own failure, when its integration handler calls
  `ThrowIfInvalid()`, then nothing is thrown.
  - Evidence: xUnit `ThrowIfInvalid_When_HandlerReturnedAnError_Then_DoesNotThrow`. A regression guard: green before and after.
- [x] AC-9: Given any failed validation, when it is logged, then the Warning still names the request, the
  fields and the rules, and no log entry contains a submitted value.
  - Evidence: xUnit `HandleAsync_When_RequestIsInvalid_Then_WarnsWithTheCommandAndEveryFailedRule`,
    `HandleAsync_When_ErrorMessageRepeatsTheSubmittedValue_Then_LogsNoValue` and
    `HandleAsync_When_CheckoutFailsValidation_Then_LogsTheFieldsButNoCustomerData`.
- [x] AC-10: Given an invalid value nested in the body or in a list, when the request is refused, then `field`
  is its full path as the client sent it: `cart.count` for `PUT /api/carts`, `count` for `POST /api/carts`,
  and `lines[1].quantity` for the second item of a list. Appended after approval, at the user's request.
  - Evidence: xUnit `ToHttpResult_When_AFieldIsNested_Then_NamesThePathTheClientSent` and
    `MapCartApi_When_TheBodyIsInvalid_Then_NamesTheFieldsAsTheClientSentThem`, both cart cases. Red before the change, green after.

## Non-functional
- [x] Compatibility: the existing API and client tests pass, changed only where they assert the exact body
  of a validation 400.
  - Evidence: `dotnet test` on all 10 test projects -> 1301 passed, 0 failed. Only tests that assert or build a
    validation failure changed.
- [x] Security: no submitted value or validation message reaches a log, span or dead-letter header.
  - Evidence: xUnit `ThrowIfInvalid_When_RequestWasInvalid_Then_ThrowsEveryFieldAndRuleButNoMessage` and
    `HandleAsync_When_CheckoutFailsValidation_Then_LogsTheFieldsButNoCustomerData`.
- [x] Build: no new compiler warnings against the baseline of 104.
  - Evidence: `dotnet build MangoAspire.sln --no-incremental` -> 104 distinct warnings, none new.

## Out of scope (reminder)
- Errors beside the inputs in the SPA or `Mango.Web`, translated messages, and new message wording.
