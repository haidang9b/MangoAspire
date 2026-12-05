# Coupon expiry

**Status:** in-review
**Owner:** PO
**Last updated:** 2026-12-05

## Problem
Coupons never expire, so a campaign cannot end. Coupons get an optional expiry date, and applying an
expired coupon to a cart must fail with a clear message.

## Constraints & assumptions
- Today a Coupon has only `Code` and `DiscountAmount`; a cart stores only a `CouponCode`.

## Open questions
- [ ] OQ-1: What should happen when a coupon expires while it is already applied to a customer's cart, before they check out? — owner: PO
