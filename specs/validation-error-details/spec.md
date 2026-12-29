# Validation error details: every failed field in the 400

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-29

## Problem
When a request fails its FluentValidation rules, the caller learns only the first error. A form with
three wrong fields is corrected one round trip at a time, and nothing says which field the message is
about.

REFACTOR-VALIDATION-001 also moved that limit inside the services. The `ValidationException` it removed
carried every failure; `ResultModel<T>` now carries the first message and an `IsValidationError` flag. The
other failures reach only the log (`ValidationBehavior`'s Warning), so our own code cannot read them, and
a dead-lettered message says less about why it was refused.

## User & outcome
- **Developers of the SPA and other API clients:** one 400 names every failed field and why, so a form
  can show each error beside its input.
- **Operators:** a dead-lettered command's reason lists every field and rule that failed.

## Scope
### In
- `ResultModel<T>` carries the list of validation failures inside the services. It replaces the
  `IsValidationError` flag.
- The 400 for a failed validation gains `validationErrors`, a list of `{ "field", "message" }`:

  ```json
  {
    "data": "",
    "isError": true,
    "errorMessage": "'Code' must not be empty.",
    "validationErrors": [
      { "field": "code", "message": "'Code' must not be empty." },
      { "field": "discountAmount", "message": "'Discount Amount' must be greater than '0'." }
    ]
  }
  ```
- `ThrowIfInvalid()` names every failed field and rule in the exception it throws.
- `docs/api/endpoints.md` describes the new field.

### Out
- Showing the errors beside the inputs in the SPA or `Mango.Web`. Both keep reading `errorMessage`.
- Translating the messages. They are English, as today.
- The wording of the messages. Checkout's still say "Checkout Request Dto Email".
- Business errors (`DataVerificationException`) and malformed JSON: their 400 bodies stay as they are.
- Passing Coupons.API's `validationErrors` on through ShoppingCart's checkout.

## Constraints & assumptions
- **A separate field, not `data`.** `data` is typed per command (`Guid`, `bool`), and ShoppingCart's checkout
  reads Coupons.API's 400 as `ResultModel<string>`. With a list in `data` that read throws a
  `JsonException`, and the shopper loses the reason. With a separate field it works. Both were tried in a
  scratch program on 2026-12-29.
- **`field` is the full path the client sent, in camelCase,** such as `lines[1].quantity`. Two routes,
  `POST /api/carts` and `POST /api/carts/checkout`, wrap the request body in a command, so their validators
  report `Cart.Count` and `CheckoutRequestDto.Email` for what the client sent as `count` and `email`. Those
  routes tell `ToHttpResult` which property holds the body, and it is left out. (The approved draft used
  only the last name of the path; the user asked on 2026-12-29 to fix its limit with lists.)
- **Messages go to the caller only.** Some repeat the submitted value ("You entered 7777"). The event bus
  writes a handler's exception text to logs, spans and dead-letter headers, so `ThrowIfInvalid()` uses
  field and rule names, as the Warning does.
- `errorMessage` stays the first validation error. Existing clients ignore the new field.
- No new endpoint, package, table, event or setting.

## Open questions
None.

## Related
- Ticket: `.agent/tickets/REFACTOR-VALIDATION-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- API errors: [docs/api/endpoints.md](../../docs/api/endpoints.md)
