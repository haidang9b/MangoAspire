# Product reviews

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-01

## Problem
Shoppers can't see what other buyers think of a product, so they leave to look for reviews elsewhere.

## User & outcome
Shoppers read ratings on the product page and buyers leave one. More product page visits end in a cart.

## Scope
### In
- A rating from 1 to 5 with an optional comment, left by a customer who received the product.
- The average rating and the reviews on the SPA's product details page.
- An admin can hide a review.

### Out
- Editing or deleting one's own review.
- Photos.
- Reviews in Mango.Web.

## Constraints & assumptions
- Products.API stores the reviews. Orders.API knows who bought what, and Products.API can't read its
  database: an integration event has to carry the purchase over.
- English and Vietnamese.

## Open questions
None.

## Related
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
