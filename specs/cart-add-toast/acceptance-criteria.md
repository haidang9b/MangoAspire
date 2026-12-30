# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a signed-in shopper on the details page of a product in stock, when they set the
  quantity to 2, click **Add to Cart** and the cart accepts it, then a toast with `role="status"`
  reading "Added 2 × {product name} to your cart" appears.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `confirms an add that reached the cart` (named "confirms the add with a toast above the chat button" until BUG-TOAST-001).
- [x] AC-2: Given that success toast, when the shopper clicks its **View cart** link, then the SPA
  opens `/cart` and the toast is gone.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `opens the cart from the toast`.
- [x] AC-3: Given the cart refuses the add (`isError: true`) or the request fails, when the shopper
  clicks **Add to Cart**, then a toast with `role="alert"` reading "Couldn't add to cart, please try
  again." appears, and no success toast does.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `reports a refused add` (`isError: true`) and `reports a failed request` (503).
- [x] AC-4: Given a toast is showing, when the shopper clicks its close button (accessible name
  "Close"), then the toast is removed at once.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `closes on the close button`.
- [x] AC-5: Given a toast is showing and nothing touches it, then a success toast is removed after
  3 s and an error toast after 5 s.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `closes on its own after 3 s or 5 s` (paused `page.clock`: visible at 2999 ms / 4999 ms, gone 1 ms later).
- [x] AC-6: Given a toast is showing, when the pointer is over it or focus is inside it, then it is
  not removed for as long as that lasts, and once both leave it is removed after its full time again.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `pauses while hovered or focused` (10 s hovered, 10 s focused, then the full 3 s); `closes on time when it appears under a resting pointer` (only real mouse movement pauses it).
- [x] AC-7: Given the shopper adds to the cart four times in a row, then at most 3 toasts are shown,
  the newest nearest the bottom of the screen and the oldest dropped.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `stacks at most three toasts, newest at the bottom`; also `keeps each toast on its own timer`.
- [x] AC-8: Given a desktop-width window, when a toast shows, then it is in the bottom-right corner
  above the chat button: its bottom edge is higher than the button's top edge, and its right edge is
  within 40px of the window's right edge.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed (bottom edge above the chat button, right edge 30px from the layout edge).
  - Superseded on 2026-12-30: at the bottom right the toasts covered **Add to Cart** on laptop windows. AC-7 of `specs/toast-placement/` (BUG-TOAST-001) moves them to the bottom left on windows wider than 900px.
- [x] AC-9: Given a window 480px wide or less, when a toast shows, then it spans the window's width
  less 16px on each side and is still above the chat button.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `fits a narrow window` (375px: x 16, width layout - 32, above the chat button).
- [x] AC-10: Given the chat window is open, when a toast shows, then the toast is drawn above the
  chat window (`z-index` 2100 > 2000), so the toast can be read and clicked.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `draws over the open chat window` (`z-index` 2100, Close clickable over the chat window).
- [x] AC-11: Given the language is Vietnamese, when a success or error toast shows, then its message,
  its **View cart** link and its close button label are in Vietnamese, and every new key exists in
  both `en` and `vi` translation files.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `speaks Vietnamese`. Key parity: `node -e` comparing `Object.keys(cart)` in `locales/en` and `locales/vi` -> `parity ok`.
- [x] AC-12: Given a signed-out visitor on a product page, when they click **Add to Cart**, then
  sign-in starts as before and no toast appears.
  - Evidence: `pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts` against this branch's AppHost (Duende), 2026-12-07 -> 16 passed; full `pnpm --dir tests/e2e test` -> 97 passed. Playwright `starts sign-in and shows no toast` (no `POST /api/carts`, page leaves for the identity provider). It passed before the change too, as the unchanged behaviour.

## Non-functional
- [x] Performance: no new npm dependency. `package.json` dependencies and devDependencies are
  unchanged.
  - Evidence: `git diff origin/master -- src/UI/mango-ui/package.json tests/e2e/package.json src/UI/mango-ui/pnpm-lock.yaml tests/e2e/pnpm-lock.yaml | wc -l` -> `0`.
- [x] Security: no new endpoint or API call. The product name in the toast renders as React text,
  never through `dangerouslySetInnerHTML`.
  - Evidence: `grep -rn dangerouslySetInnerHTML src/UI/mango-ui/src/components/Toast src/UI/mango-ui/src/context/Toast* src/UI/mango-ui/src/pages/ProductDetailsPage` -> no output. Playwright `renders an odd product name as plain text inside the toast` (`<b>` shows as text, no `b` element). No API client change: `git diff origin/master --stat -- src/UI/mango-ui/src/api` -> empty.
- [x] Accessibility: success toasts have `role="status"`, error toasts `role="alert"`, the close
  button has an accessible name, and the slide-in animation is off under
  `prefers-reduced-motion: reduce`.
  - Evidence: Roles: Playwright `confirms an add that reached the cart` (`getByRole('status')`) and `reports a refused add` (`getByRole('alert')`); close button name: `closes on the close button` (`getByRole('button', { name: 'Close' })`). `grep -n prefers-reduced-motion src/UI/mango-ui/src/components/Toast/Toast.css` -> `86:@media (prefers-reduced-motion: reduce) {`.
- [x] Theme: the toast's colours come from the theme's CSS variables and are readable in both light
  and dark themes.
  - Evidence: Manual, 2026-12-07: screenshots of a success and an error toast in dark, after switching to light with both showing, with the close button hovered, and back to dark; text readable, green and red edges visible, colours follow the switch. `grep -o "var(--[a-z-]*)" src/UI/mango-ui/src/components/Toast/Toast.css | sort -u` -> `--accent-blue --accent-green --accent-red --border-color --card-bg --text-main --text-sub`; no hex colours.

## Out of scope (reminder)
- Toasts for remove-item, coupons or admin pages.
- The server's failure reason in the error toast.
- Add to Cart on the product list.
