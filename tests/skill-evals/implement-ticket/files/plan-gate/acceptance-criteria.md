# Acceptance criteria

- [ ] AC-1: Given a coupon whose expiry date has passed, when GetCoupon handles a query for its code, then it throws a DataVerificationException.
- [ ] AC-2: Given a coupon whose expiry date is in the future, when GetCoupon handles a query for its code, then it returns the coupon DTO.
