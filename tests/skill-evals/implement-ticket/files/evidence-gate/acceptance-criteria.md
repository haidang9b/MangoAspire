# Acceptance criteria

Tick an AC (`[x]`) only with cited evidence: a test name, or a command plus its output line.

- [ ] AC-1: Given a coupon with code SAVE10 exists, when GetCoupon handles a query for SAVE10, then it returns that coupon's DTO.
- [ ] AC-2: Given a coupon whose expiry date has passed, when GetCoupon handles a query for its code, then it throws a DataVerificationException with the message "Coupon expired".
