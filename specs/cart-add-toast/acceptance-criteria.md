# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given a signed-in shopper on the details page of a product in stock, when they set the
  quantity to 2, click **Add to Cart** and the cart accepts it, then a toast with `role="status"`
  reading "Added 2 × {product name} to your cart" appears.
- [ ] AC-2: Given that success toast, when the shopper clicks its **View cart** link, then the SPA
  opens `/cart` and the toast is gone.
- [ ] AC-3: Given the cart refuses the add (`isError: true`) or the request fails, when the shopper
  clicks **Add to Cart**, then a toast with `role="alert"` reading "Couldn't add to cart, please try
  again." appears, and no success toast does.
- [ ] AC-4: Given a toast is showing, when the shopper clicks its close button (accessible name
  "Close"), then the toast is removed at once.
- [ ] AC-5: Given a toast is showing and nothing touches it, then a success toast is removed after
  3 s and an error toast after 5 s.
- [ ] AC-6: Given a toast is showing, when the pointer is over it or focus is inside it, then it is
  not removed for as long as that lasts, and once both leave it is removed after its full time again.
- [ ] AC-7: Given the shopper adds to the cart four times in a row, then at most 3 toasts are shown,
  the newest nearest the bottom of the screen and the oldest dropped.
- [ ] AC-8: Given a desktop-width window, when a toast shows, then it is in the bottom-right corner
  above the chat button: its bottom edge is higher than the button's top edge, and its right edge is
  within 40px of the window's right edge.
- [ ] AC-9: Given a window 480px wide or less, when a toast shows, then it spans the window's width
  less 16px on each side and is still above the chat button.
- [ ] AC-10: Given the chat window is open, when a toast shows, then the toast is drawn above the
  chat window (`z-index` 2100 > 2000), so the toast can be read and clicked.
- [ ] AC-11: Given the language is Vietnamese, when a success or error toast shows, then its message,
  its **View cart** link and its close button label are in Vietnamese, and every new key exists in
  both `en` and `vi` translation files.
- [ ] AC-12: Given a signed-out visitor on a product page, when they click **Add to Cart**, then
  sign-in starts as before and no toast appears.

## Non-functional
- [ ] Performance: no new npm dependency. `package.json` dependencies and devDependencies are
  unchanged.
- [ ] Security: no new endpoint or API call. The product name in the toast renders as React text,
  never through `dangerouslySetInnerHTML`.
- [ ] Accessibility: success toasts have `role="status"`, error toasts `role="alert"`, the close
  button has an accessible name, and the slide-in animation is off under
  `prefers-reduced-motion: reduce`.
- [ ] Theme: the toast's colours come from the theme's CSS variables and are readable in both light
  and dark themes.

## Out of scope (reminder)
- Toasts for remove-item, coupons or admin pages.
- The server's failure reason in the error toast.
- Add to Cart on the product list.
