# Open questions — Toasts cover the Add to Cart button

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — Where should toasts appear on windows wider than 480px?

**Owner:** Dang Phan (repo owner, acting PO) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — Dang Phan (repo owner, acting PO), 2026-12-30, Claude Code session: "Bottom left" (A)
**Traced to:** AC-1, AC-3, AC-7

### Problem statement
Toasts need a place where they are noticed but don't block the page's main action. The fix cannot start
without it.

### Background & business context
- Fact: the bottom-right corner was the original request (`specs/cart-add-toast/spec.md`, CART-TOAST-001).
- Fact: the product page's **Add to Cart** and the cart page's **Proceed to Checkout** both sit in the right
  column (`ProductDetailsPage.css`, `.product-details__container`; measured 2026-12-29).
- Fact: only two pages show toasts: the product page and the cart page (`git grep showToast`). A toast stays
  visible if the shopper changes page within its 3 to 5 seconds.
- Goal: every click on **Add to Cart** counts.

### Business impact
- Users / UX: laptop shoppers lose clicks and may order fewer items than they meant to.
- Business process & revenue: possible lost add-to-cart clicks; not measured in production.
- Technical & data: one CSS rule and its tests.
- Operations & support: None
- Compliance & risk: None
- Downstream: CART-TOAST-001 AC-8, `docs/frontend/components.md`, the frontend memory.
- Cost of delay: the bug stays, and two e2e tests stay red.

### Assumptions & constraints
- Assumption: shoppers notice a toast in the bottom-left corner as well as in the bottom-right one — confirm
  with Dang Phan
- Constraint: the chat button keeps the bottom-right corner (`ChatPopup.css`).

### Available options
- **A — Bottom left:** toasts move to the opposite corner. Pros: nothing clickable is covered on the product
  or cart page at any desktop size measured. Cons: further from the button just clicked; covers part of the
  product photo; at 768px it covers **Back**.
- **B — Top right, under the navbar:** toasts appear next to the cart icon. Pros: close to the cart. **Add to
  Cart** is never covered. Cons: hides the product's name and price; three toasts cover the cart page's coupon
  field; covers the category filters if the shopper goes back to the list.
- **C — Bottom right, beside the chat button:** toasts drop lower and move left. Pros: closest to today. Cons:
  does not fix it. **Add to Cart** is still covered from the first toast at 1366×650 and from the second at
  1280×720.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Fixes the bug | High: 4 of 4 clicks count | High: 4 of 4 clicks count | Low: still covered |
| Other controls stay free (product and cart, desktop) | High: none covered | Medium: coupon field, from three toasts | Low: Back, coupon, checkout |
| Page content stays readable | High: part of the photo | Low: name and price | High: empty space |
| Noticeable | Medium: far from the button | High: beside the cart icon | High: beside the button |

Same for all: development effort (low), operational impact (none), compliance (none)

**Trade-off:** A wins on free controls and readable content; B wins on being noticed; C fails the bug. Free
controls decide it, because that is what went wrong.

### PO recommendation & rationale
**Recommend A.** It is the only position that leaves every control on the product and cart pages free on the
desktop sizes measured. Trade-off accepted: the message appears further from the button just clicked.

### Risks & dependencies
- A later page could put its main action at the bottom left — mitigation: the regression test measures the
  overlap, and the memory note says to check it.

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (repo owner, acting PO) · **Question:** A (bottom left) or B (top right)? · **Needed by:** before the fix starts
- **Until then:** nothing; the regression test needs the approved spec

### Information gaps
None

## OQ-2 — From which window width should toasts use the bottom-left corner?

**Owner:** Dang Phan (repo owner, acting PO) · **Outcome:** recommended · **Depends on:** OQ-1 · **Status:** decided — Dang Phan (repo owner, acting PO), 2026-12-30, Claude Code session: "Only above 900px" (A)
**Traced to:** AC-7, AC-8

### Problem statement
OQ-1 chose the bottom-left corner for every window wider than 480px. The code review found that this brings the
bug back on tablet-size windows.

### Background & business context
- Fact: up to 900px wide, the product and cart pages have one column (`ProductDetailsPage.css`, `CartPage.css`,
  `@media (max-width: 900px)`), so the main button is the last thing on the page.
- Fact: measured on 2026-12-30 with one toast, in 740px-high windows, at every scroll position that shows the
  whole button. Bottom left covers the middle of **Proceed to Checkout** at 60 of 66 positions (507, 640, 700
  and 768px wide), and of **Add to Cart** at 61 of 66 (507px). The old place covers neither, from 507 to 900px.

### Business impact
- Users / UX: tablet and half-screen shoppers would lose clicks they don't lose today.
- Business process & revenue: the cart's checkout button is the one affected most.
- Technical & data: one media query.
- Operations & support: None
- Compliance & risk: None
- Downstream: the documents OQ-1 names.
- Cost of delay: the fix can't ship without trading one lost click for another.

### Assumptions & constraints
- Constraint: phones, 480px wide or less, stay as they are (spec, Out).

### Available options
- **A — Only above 900px:** 481 to 900px keeps the old place. Pros: no window gets worse. Cons: a third
  placement to know about.
- **B — Everywhere above 480px:** as OQ-1 was first approved. Pros: one rule. Cons: the clicks above are lost.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| Main button stays clickable, 481-900px | High: 0 of 66 positions covered | Low: up to 61 of 66 covered |
| Simple to explain | Medium: follows the pages' own breakpoint | High: one rule |

Same for all: laptop windows (fixed), development effort (low), compliance (none)

**Trade-off:** A wins on the button, B on simplicity. The button decides it, because that is the bug.

### PO recommendation & rationale
**Recommend A.** It fixes the laptops and leaves every other window as it is today.

### Risks & dependencies
- Someone changes the pages' 900px breakpoint and not the toasts' — mitigation: the tests at 900px and 901px.

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (repo owner, acting PO) · **Question:** A or B? · **Needed by:** before the commit
- **Until then:** nothing

### Information gaps
None
