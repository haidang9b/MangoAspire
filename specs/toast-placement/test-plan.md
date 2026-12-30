# Test plan

## Coverage strategy
Only CSS changes, and the SPA has no unit-test runner, so the proof is Playwright against the running
AppHost (`tests/e2e/tests/cart-toast.spec.ts`). It measures the boxes of the toasts and the buttons, and
uses real mouse clicks at fixed coordinates: Playwright's own `click()` waits for a covered button, which
would hide a lost click. The new tests must fail on the unfixed CSS first.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |              |             |            |        |  x  |
| AC-2  |              |             |            |        |  x  |
| AC-3  |              |             |            |        |  x  |
| AC-4  |              |             |            |        |  x  |
| AC-5  |              |             |     x      |        |  x  |
| AC-6  |              |             |            |        |  x  |
| AC-7  |              |             |            |        |  x  |
| AC-8  |              |             |            |        |  x  |

## Scenarios
- Priority 1 (main flow): four quick adds on a long-named product at 1280×720 (AC-1, AC-2).
- Priority 2 (functional): the other laptop windows; the cart page (AC-1, AC-3).
- Priority 3 (unhappy / edge): the error toast on a refused add keeps its place and role (existing tests).
- Priority 4 (UI / rare): 375px and 480px (AC-4); 481px, 768px and 900px (AC-8); over the open chat window (existing test).

## Risks
- The page reflows as its fonts load and moves the button by up to 27px. Measure only after
  `document.fonts.ready` and once the toast's animation has finished.
- The tests fake the product and `POST /api/carts`, so they don't depend on stock or change it.
