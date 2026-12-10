# Test plan

## Coverage strategy
Everything here is SPA code. The SPA has no unit-test runner, so there is no Unit (xUnit) or
Integration coverage.

- **Lint/Build** is `pnpm --dir src/UI/mango-ui lint` and `build`, plus `pnpm --dir tests/e2e
  typecheck` for the new spec. Where an AC is about the source (locale parity, no new dependency, no
  `dangerouslySetInnerHTML`, reduced-motion rule, theme variables), the evidence is also a search
  command with its output line, or `file:line`.
- **e2e** is `tests/e2e/tests/cart-toast.spec.ts`, new in this ticket, run against the AppHost from
  this branch. It signs in as the customer from the saved storage state, empties the cart before and
  after, and opens a product in stock from `findProductInStock`. It uses `page.route` on
  `POST /api/carts` for the refused (`isError: true`), failed (`503`) and repeated-success cases, and
  `page.clock` to control the 3 s / 5 s timers instead of waiting in real time. It measures the
  toast's and the chat button's bounding boxes for placement, and uses `page.setViewportSize` for the
  narrow window.
- **Manual** is what the e2e can't judge: whether the colours read well in both themes.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |              |             |     x      |        |  x  |
| AC-2  |              |             |     x      |        |  x  |
| AC-3  |              |             |     x      |        |  x  |
| AC-4  |              |             |     x      |        |  x  |
| AC-5  |              |             |     x      |        |  x  |
| AC-6  |              |             |     x      |        |  x  |
| AC-7  |              |             |     x      |        |  x  |
| AC-8  |              |             |     x      |        |  x  |
| AC-9  |              |             |     x      |        |  x  |
| AC-10 |              |             |     x      |        |  x  |
| AC-11 |              |             |     x      |        |  x  |
| AC-12 |              |             |     x      |        |  x  |

Non-functional: Performance, Security and Accessibility are Lint/Build plus a search command; Theme is
Manual (both themes, one success and one error toast each).

## Scenarios
- Priority 1 (main flow): quantity 2, add, success toast with name and quantity (AC-1); View cart
  opens `/cart` and closes the toast (AC-2); the toast sits above the chat button in the corner (AC-8).
- Priority 2 (functional): the close button removes it (AC-4); timers of 3 s and 5 s (AC-5); hover and
  focus pause the timer (AC-6); four adds leave three toasts, newest at the bottom (AC-7); Vietnamese
  strings (AC-11).
- Priority 3 (unhappy / edge / permission): refused add and failed request both show the error toast
  and no success toast (AC-3); signed out, the click starts sign-in and shows no toast (AC-12).
- Priority 4 (UI / rare): narrow window (AC-9); toast above an open chat window (AC-10); both themes
  (Manual).

## Risks
- `page.clock` fakes `Date` as well as timers. oidc-client-ts checks token expiry with `Date`, so the
  clock is installed at the real current time and only moved a few seconds, well inside the token's
  lifetime.
- The success cases call the real cart service. Each test empties the cart in `beforeEach` and
  `afterEach`, so the customer's cart is left as other specs expect.
- AC-10 checks the computed `z-index` and that the toast's close button can be clicked while the chat
  window is open. It doesn't compare pixels.
