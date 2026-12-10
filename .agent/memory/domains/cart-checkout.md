# Cart and Checkout (`Mango.Web`)

- `CartController.Checkout [POST]` checks the pick-up time is in the future **server-side**, in
  UTC, before calling the API. The client-side `min` attribute is not trusted. `datetime-local`
  posts browser wall time without an offset, so the page's script fills the hidden
  `pickupUtcOffsetMinutes` with `Date.getTimezoneOffset()` on submit; without a usable offset the
  server reads the time in its own zone (the pre-BUGHUNT-001 behaviour). The API gets the UTC time.
- On a refusal (the future check, or an API error) `CheckoutAgainAsync` reloads a fresh cart (the
  posted form has no lines, so `View(cartDto)` showed "Nothing to checkout"), keeps the entered
  `PickupDateTime`, and shows the service's reason from a 4xx body (`errorMessage`, else ProblemDetails
  `detail`); a 5xx gets the generic message, since its detail is internal.
- Remove, ApplyCoupon and RemoveCoupon redirect back to the cart with `TempData["Error"]` when the
  service answers with an error (`BackToCartWithError`); there are no views of their own.
- The coupon discount is recalculated in `LoadCartDtoBasedOnLoggedInUser()`. It is **not** taken
  from the cart header sent by the client.

The `datetime-local` binding trap that affects this page is documented in
`.agent/memory/domains/ui-web.md`.
