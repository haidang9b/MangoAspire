# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"Laptop windows" are 1280×720, 1366×650, 1536×730 and 1440×780.

- [x] AC-1: Given a signed-in shopper on the page of a product whose name makes the toast two lines long, in each laptop window, when one, two and three toasts show, then none of them overlaps the **Add to Cart** button
  - Evidence: `pnpm --dir tests/e2e exec playwright test cart-toast.spec.ts` on Duende, 2026-12-30: 36 passed. On the unfixed CSS, all 11 tests of windows wider than 900px failed. Playwright `leaves Add to Cart free at 1280x720`, and the same test at 1366x650, 1536x730 and 1440x780.
- [x] AC-2: Given that page in a 1280×720 window, when the shopper clicks the middle of **Add to Cart** four times without moving the mouse, then four add requests are sent
  - Evidence: same runs. Playwright `counts every one of four quick clicks`: the second click was lost before the fix; all 4 are sent after it.
- [x] AC-3: Given the cart page with items, in each laptop window, when one, two and three toasts show, then none of them overlaps **Proceed to Checkout**
  - Evidence: same runs. Playwright `leaves Proceed to Checkout free at 1280x720`, and the same test at 1366x650, 1536x730 and 1440x780.
- [x] AC-4: Given a window 480px wide or less, when a toast shows, then it is placed as before: the full width less 16px on each side, above the chat button
  - Evidence: same runs. Playwright `fits a narrow window of 375px`, and the same test at 480px (16px margins, 14px above the chat button).
- [x] AC-5: Given the toast tests, when the first product in stock changes, then their result does not, because they open a product with a fixed name, description and stock
  - Evidence: same runs. Every test in the file opens a faked "Chicken Seekh Kebab" with a fixed name, description and stock. The one that adds to the real cart, `confirms an add that reached the cart`, borrows only the id of an existing product. `pnpm --dir tests/e2e typecheck` -> exit 0.
- [x] AC-6: Given the stack running on Duende, when the full e2e suite runs, then it has no failure
  - Evidence: every spec file through `pnpm --dir tests/e2e exec playwright test <files>` on Duende, 2026-12-30, on the final code -> 139 passed, 0 failed. Three runs: setup 2; the six read-only files 19, beside the other ten files 118, one worker each.
- [x] AC-7: Given a window wider than 900px, when a toast shows, then it is in the bottom-left corner, 30px from the left and bottom edges (OQ-1, OQ-2)
  - Evidence: same runs as AC-1. Playwright `shows the toast in the bottom-left corner at 1280x720`, and the same test at 901x740.
- [x] AC-8: Given a window from 481px to 900px wide, when one toast shows, then it is placed as before, 30px from the right edge and above the chat button, and a click on the middle of **Add to Cart** or **Proceed to Checkout** at the end of the page reaches the button (OQ-2)
  - Evidence: same runs. Playwright `shows the toast above the chat button, off Add to Cart, at 481px` and `leaves Proceed to Checkout clickable at 481px`, and the same tests at 768px and 900px. With the bottom-left corner in that range, 5 of the 6 failed.

## Non-functional
- [x] Accessibility: roles, the close button's name and the reduced-motion rule are unchanged
  - Evidence: `git diff HEAD -- src/UI/mango-ui` changes no role, label or animation line. Playwright `reports a refused add` (`alert`), `confirms an add that reached the cart` (`status`), `closes on the close button`.
- [x] Performance: no new dependency; SPA lint and build exit 0
  - Evidence: `pnpm --dir src/UI/mango-ui lint` -> exit 0; `pnpm --dir src/UI/mango-ui build` -> exit 0, "built in 2.51s". No `package.json` or lock file changed.

## Out of scope (reminder)
- The phone layout, toast texts, timing, stacking and pausing, and the chat button.
