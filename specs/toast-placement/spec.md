# Toasts cover the Add to Cart button

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-30

## Problem
On a laptop-sized window, the "added to cart" toast lands on the **Add to Cart** button that was just
clicked. The next click hits the toast, so nothing is added and nothing says so.

- **Repro:** signed in, 1280×720 window, open "Chicken Seekh Kebab", click the middle of **Add to Cart**
  four times, about half a second apart.
- **Expected:** four adds.
- **Observed:** one add. The other three clicks land on the toast. It also stays open while the mouse
  moves over it (CART-TOAST-001 AC-6), so trying again keeps the button hidden.

Measured on 2026-12-29 (Edge, Duende, `master` at `aef334b`):

| Window | Add to Cart covered in the middle |
|---|---|
| 1280×720, 1366×650, 1536×730 | from the first toast |
| 1440×780 | from the second toast |
| 1920×950 | not covered |
| 768×1024, 375×740 | not covered in the middle; on the phone size, the quantity buttons are |

At 1280×720 one toast is enough to lose the second click on 9 of 34 products: those with a longer name
(a two-line toast) or a longer description (a lower button). On the cart page, two or three
toasts cover **Proceed to Checkout** on the same windows.

Two e2e tests fail because of it. They passed on 2026-12-10 by one pixel: they clicked at y=540 on a
product whose toast starts at y=541. That product has since sold out in the dev data, and the tests
moved on to one with a longer name.

## User & outcome
Shoppers on laptops. They can click **Add to Cart** again straight away, for any product, and every click
counts. The toast still tells them what happened and links to the cart.

## Scope
### In
- Move the toasts, on windows wider than 900px, to the bottom-left corner, where they don't cover the page's
  main action (OQ-1, OQ-2).
- Make the toast tests independent of which product is first in stock.
- Update `docs/frontend/components.md` and the frontend memory.

### Out
- Windows from 481px to 900px wide: unchanged, at the bottom right above the chat button (OQ-2).
- Windows 480px wide or less: unchanged. **Add to Cart** stays free there, but a toast covers the quantity
  buttons for its 3 seconds. A follow-up, if you want it.
- What a toast says, how long it stays, how many stack and when it pauses (CART-TOAST-001).
- The chat button and the page layouts.

## Constraints & assumptions
- **Technical impact:** `src/UI/mango-ui/src/components/Toast/Toast.css` (the `.toast-viewport` position)
  and the comment in `ToastViewport.tsx`; `tests/e2e/tests/cart-toast.spec.ts`; docs and memory. No
  backend, API, translation or dependency change.
- CART-TOAST-001 asked for the bottom-right corner, and its AC-8 says so. AC-7 replaces that AC for
  windows wider than 900px (OQ-1, OQ-2).
- The corner already holds the chat button (`bottom: 30px; right: 30px`), and the navbar is sticky: 69px
  high on desktop, 155px on a 375px phone.
- Up to 900px wide, both pages have one column (`ProductDetailsPage.css`, `CartPage.css`), so the main button
  spans the page's end and a toast in the bottom-left corner covers it.
- **Edge cases:** the Vietnamese message wraps like a long name. Toasts never read tokens, so both identity
  providers behave the same.

## Open questions
- [x] OQ-1: Where should toasts appear on windows wider than 480px? — owner: Dang Phan (repo owner, acting PO)
- [x] OQ-2: From which window width should toasts use the bottom-left corner? — owner: Dang Phan (repo owner, acting PO)

## Related
- Ticket: `.agent/tickets/BUG-TOAST-001/ticket.md`
- Original feature: `specs/cart-add-toast/` (CART-TOAST-001)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
