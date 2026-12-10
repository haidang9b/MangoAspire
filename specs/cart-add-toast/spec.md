# Add-to-cart toast

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-07

## Problem
On the product details page, **Add to Cart** gives no feedback. The button reads "Loading…" while the
request runs, then goes back to "Add to Cart". Only the navbar's cart count changes, and it is easy to
miss. A failure gives no feedback either: `CartContext.addToCart` returns `false`, and
`ProductDetailsPage` ignores the result. A shopper can't tell whether the click did anything, so they
click again or leave the page to check the cart.

## User & outcome
A signed-in shopper adding a product to the cart. After each click, a short message in the
bottom-right corner tells them what happened: what was added and how many, with a link to the
cart, or that it failed and they should try again. They don't have to leave the page to find out.

## Scope
### In
- A small, reusable toast system for the SPA: `ToastProvider` in `context/`, a `useToast()` hook, and
  a toast viewport fixed in the bottom-right corner.
- Wiring it to Add to Cart on `ProductDetailsPage`: a success toast with a **View cart** link, and an
  error toast when the add fails.
- EN and VI strings for the new messages.
- An e2e spec for the toast in `tests/e2e`.

### Out
- Toasts for other actions (removing an item, applying or removing a coupon, admin saves). The system
  is built so they can use it later, but none of them are changed here.
- Showing the server's reason for a failed add (for example "out of stock"). `addToCart` returns only
  a boolean, and changing the cart context's contract is outside this change.
- Adding to the cart from the product list. `ProductCard` has only a Details link.
- A toast library (`sonner`, `react-hot-toast`, …). No new dependency.
- Any backend change.

## Constraints & assumptions
- **The corner is already taken.** `ChatPopup` is fixed at `bottom: 30px; right: 30px` with
  `z-index: 2000`. Its 60px toggle button fills 30–90px from the bottom, and the chat window opens
  upward from it. Toasts sit above the button (`bottom: 104px`, 14px gap) at `right: 30px`, on a higher
  layer (`z-index: 2100`), so an open chat window never hides a toast. On screens 480px wide or less,
  the stack spans the width with 16px margins.
- **Approach (approved 2026-12-07):** an in-house provider plus hook, the same Context + `*ContextObject.ts`
  + `hooks/use*.ts` split as `ThemeContext` and `CartContext`. Alternatives considered: a toast library
  is less code but adds a dependency for one message, and the frontend rule says to reuse contexts
  before adding globals. An inline message next to the button isn't what was asked for.
- **Placement in the tree:** `ToastProvider` goes inside `BrowserRouter` in `App.tsx`, so the
  **View cart** action can render a router `<Link>`.
- **Toast shape:** `{ message, variant: 'success' | 'error', action?: { label, to } }`. Product names
  render as React text, never as HTML.
- **Timing (builder's call):** a success toast closes after 3 s and an error toast after 5 s. A toast's
  timer stops while the pointer is over it or focus is inside it, and starts again from the full
  time when both leave, so the **View cart** link and the close button can be reached.
- **Stacking (builder's call):** the newest toast is nearest the corner, and at most 3 are shown at
  once. A fourth pushes out the oldest.
- **Accessibility:** a success toast has `role="status"` (polite) and an error toast has
  `role="alert"`. The close button is labelled with the existing `common.close` string ("Close" /
  "Đóng"). The slide-in animation is off under `prefers-reduced-motion: reduce`.
- **Theme:** colours come from the existing CSS variables (`--card-bg`, `--text-main`,
  `--border-color`, `--accent-green`, `--accent-red`), so light and dark both work.
- **i18n:** the new strings live under `cart.*` in both locales. The quantity is interpolated as
  `{{quantity}}`, not `{{count}}`, because `count` would make i18next look for plural keys. The
  existing config sets `escapeValue: false`, so a product name containing `&` shows as typed.
- **Signed-out shoppers:** unchanged. Add to Cart still starts sign-in, and no toast appears.
- **Identity providers:** the toast never reads tokens or claims, so Duende and OpenIddict behave the
  same.

## Open questions
None.

## Related
- Ticket: `.agent/tickets/CART-TOAST-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
- SPA background: [.agent/memory/domains/frontend-spa.md](../../.agent/memory/domains/frontend-spa.md)
