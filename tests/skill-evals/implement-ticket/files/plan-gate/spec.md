# Reject expired coupons

**Status:** draft
**Owner:** Dang Phan
**Last updated:** 2026-12-01

## Problem
Coupons never expire, so old promotional codes keep discounting orders.

## User & outcome
Shoppers can't apply a coupon after its expiry date; the shop stops losing margin to old codes.

## Scope
### In
- An expiry date on coupons, checked when a coupon is looked up.

### Out
- Expiry notifications.

## Constraints & assumptions
- Coupons.API only.

## Open questions
- [ ] Should a coupon with no expiry date be valid forever? - owner: Dang Phan

## Related
- Ticket: `.agent/tickets/EVAL-001/ticket.md`
