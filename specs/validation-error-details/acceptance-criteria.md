# Acceptance criteria

Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line.

- [ ] AC-1: Given a new coupon with no code and a discount of 0, when it is posted to `/api/coupons`, then
  the answer is 400, `validationErrors` has one entry for `code` and one for `discountAmount`, each with its
  message, and `errorMessage` is the message for `code`.
- [ ] AC-2: Given one field that breaks two rules, when the request is validated, then `validationErrors` has
  two entries for that field, one per message.
- [ ] AC-3: Given a checkout with an invalid email and no phone, when it is posted to `/api/carts/checkout`,
  then `validationErrors` names the fields `email` and `phone`, as the client sent them.
- [ ] AC-4: Given a request that a business rule refuses, when the service answers 400, then the body is
  exactly `data`, `isError` and `errorMessage`, with no `validationErrors`.
- [ ] AC-5: Given a successful request, when the service answers, then the body is exactly `data`, `isError`
  and `errorMessage`, with no `validationErrors`.
- [ ] AC-6: Given Coupons.API answers ShoppingCart's checkout with a 400 that has `validationErrors`, when the
  checkout is refused, then its reason is still Coupons.API's `errorMessage`.
- [ ] AC-7: Given a command from the event bus with two invalid fields, when its integration handler calls
  `ThrowIfInvalid()`, then the exception names both fields and their rules, and contains no validation
  message and no submitted value.
- [ ] AC-8: Given a saga step that returned its own failure, when its integration handler calls
  `ThrowIfInvalid()`, then nothing is thrown.
- [ ] AC-9: Given any failed validation, when it is logged, then the Warning still names the request, the
  fields and the rules, and no log entry contains a submitted value.

## Non-functional
- [ ] Compatibility: the existing API and client tests pass, changed only where they assert the exact body
  of a validation 400.
- [ ] Security: no submitted value or validation message reaches a log, span or dead-letter header.
- [ ] Build: no new compiler warnings against the baseline of 104.

## Out of scope (reminder)
- Errors beside the inputs in the SPA or `Mango.Web`, translated messages, and new message wording.
