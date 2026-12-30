# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"Laptop windows" are 1280×720, 1366×650, 1536×730 and 1440×780.

- [ ] AC-1: Given a signed-in shopper on the page of a product whose name makes the toast two lines long, in each laptop window, when one, two and three toasts show, then none of them overlaps the **Add to Cart** button
- [ ] AC-2: Given that page in a 1280×720 window, when the shopper clicks the middle of **Add to Cart** four times without moving the mouse, then four add requests are sent
- [ ] AC-3: Given the cart page with items, in each laptop window, when one, two and three toasts show, then none of them overlaps **Proceed to Checkout**
- [ ] AC-4: Given a window 480px wide or less, when a toast shows, then it is placed as before: the full width less 16px on each side, above the chat button
- [ ] AC-5: Given the toast tests, when the first product in stock changes, then their result does not, because they open a product with a fixed name, description and stock
- [ ] AC-6: Given the stack running on Duende, when the full e2e suite runs, then it has no failure
- [ ] AC-7: Given a window wider than 900px, when a toast shows, then it is in the bottom-left corner, 30px from the left and bottom edges (OQ-1, OQ-2)
- [ ] AC-8: Given a window from 481px to 900px wide, when one toast shows, then it is placed as before, 30px from the right edge and above the chat button, and a click on the middle of **Add to Cart** or **Proceed to Checkout** at the end of the page reaches the button (OQ-2)

## Non-functional
- [ ] Accessibility: roles, the close button's name and the reduced-motion rule are unchanged
- [ ] Performance: no new dependency; SPA lint and build exit 0

## Out of scope (reminder)
- The phone layout, toast texts, timing, stacking and pausing, and the chat button.
