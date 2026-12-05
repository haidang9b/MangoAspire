# Coupon admin

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-04

## Problem
Coupons.API can only look a coupon up by code (`GET /api/coupons/{code}`). There is no way to create a
coupon, change its discount, or switch one off: the four codes that exist were seeded by a migration.
An admin who wants a new promotion, or needs to stop a leaked code, has to change the database by hand.

## User & outcome
An admin opens **Coupons** in the SPA's admin area and can list every coupon, create one, change its
discount, and deactivate or reactivate it. A deactivated code stops working for shoppers straight
away: it can no longer be applied to a cart, and a cart that already holds it is refused at checkout.

## Scope
### In
- Coupons.API: admin-only `GET /api/coupons` (all coupons), `POST /api/coupons` (create),
  `PUT /api/coupons/{id}` (discount amount) and `PUT /api/coupons/{id}/status` (active flag). The
  two writes are separate so a stale admin page cannot write back the field it did not change.
- An `IsActive` flag on `Coupon` (existing rows stay active) and a unique index on `Code`.
- The public lookup `GET /api/coupons/{code}` returns no coupon for an inactive code.
  - Superseded in part (2026-12-05): the lookup now requires a signed-in caller with the `mango`
    scope (`specs/token-audience/`, OQ-1). The inactive-coupon rule is unchanged.
- JWT bearer authentication in Coupons.API and an `Admin` policy: the `mango` scope plus the admin role.
- SPA page `/admin/coupons`, linked from the navbar for admins, EN + VI strings.

### Out
- Deleting coupons. Orders keep the code as text, so a coupon is deactivated instead.
- Changing a coupon's code after creation. Carts hold the code, and a renamed coupon would fail at
  checkout for every cart that already applied it.
- Percentage discounts, expiry dates, usage limits, per-user limits.
- A coupon admin in `Mango.Web`, and server-side auth for the product admin endpoints.
- Paging the coupon list (there are a handful of coupons).

## Constraints & assumptions
- **Server-side admin check.** Without one, anyone could mint a coupon that zeroes an order. Both
  identity providers put the `role` claim in the access token (Duende `ProfileService`, OpenIddict
  `AuthorizationController.GetDestinations`). The check is only as strong as registration: today
  both providers let a new account pick the Admin role, tracked in
  `.agent/tickets/SEC-REGISTER-001/ticket.md`.
- The admin policy is shared with Mango.Orchestrators' checkout health endpoint, in
  `Mango.Infrastructure/Extensions/AuthorizationOptionsExtensions.cs`. (It started as a copy while
  the two branches were unmerged, and was moved after the merge.)
- Deactivation needs no change in ShoppingCart: `ApplyCoupon` and `CheckoutHandler` already treat a
  null lookup payload as an invalid coupon.
- Codes are stored upper-case and limited to letters, digits, `-` and `_` (max 50, matching
  `ApplyCoupon`'s limit), because the code travels in the lookup URL path and shoppers type it.
  The lookup itself stays case-sensitive, as today.
- No upper bound on the discount amount: checkout already floors the order total at zero.

## Open questions
- None.

## Related
- Ticket: `.agent/tickets/COUPON-ADMIN-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
