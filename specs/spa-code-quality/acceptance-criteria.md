# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

"The SPA" is `src/UI/mango-ui`; "e2e" is the Playwright suite in `tests/e2e`, run by the lead
against the AppHost. ACs marked **lead e2e** or **manual** stay unticked until that run.

## API client and token renewal
- [ ] AC-1: Given a signed-in tab whose access token the gateway rejects, when several API calls get `401` at the same time, then the SPA sends exactly one refresh-token request (`POST …/connect/token`, `grant_type=refresh_token`) to the identity provider, retries each rejected call once with the new token, and the page renders its data. (lead e2e)
- [ ] AC-2: Given a silent renewal is running, when the automatic renewal timer fires or another call gets a `401`, then it joins the running renewal instead of starting a second one, and a call made meanwhile waits for it and is sent with the new token.
- [ ] AC-3: Given a `401` whose renewal the identity provider refuses (for example `invalid_grant`), when the refusal arrives, then the stored user is removed and the API client starts no sign-in redirect: on a public page the user stays on it and the navbar shows Login; on a protected page the route guard starts a sign-in that returns to that page. (OQ-1)
- [ ] AC-4: Given a renewal that times out or hits a network error, or a `401` for a request sent without a token, or a stored user without a refresh token (as during sign-out, after revocation), when the `401` handler runs, then the session is kept (or nothing is renewed) and the call fails with its original error; no iframe renewal starts from the `401` handler. (OQ-1)
- [ ] AC-5: Given a renewal is running, when the user signs out, then sign-out waits for it before revoking; sign-out still revokes the refresh token, then the access token, ends the session at the identity provider and lands back on the SPA signed out (SEC-SPA-001).
- [ ] AC-6: Given a signed-in tab, when it loads, then the OIDC user is still only in `sessionStorage` and no `oidc.*` key is in `localStorage` (SEC-SPA-001 unchanged).
- [ ] AC-7: Given the SPA source, when searched, then it creates exactly one axios instance, and the chat request and the userinfo request take their access token from the shared token getter; no request is sent with `Authorization: Bearer undefined`.
- [ ] AC-8: Given a chat message whose request gets a `401`, when the shared renewal succeeds, then the message is sent once more with the new token.

## URLs
- [ ] AC-9: Given a path parameter supplied by a user or by data (coupon code, cart and cart-line ids, product id, order id, coupon id), when the SPA builds an API URL or a client link with it, then the value is passed through `encodeURIComponent`, so a coupon code such as `A/B?C` reaches `GET /api/coupons/A%2FB%3FC`.

## Error boundary
- [ ] AC-10: Given a render error outside the routes (in the navbar, the chat or a context provider), when it is thrown, then the page shows a translated message with a Reload button instead of going blank; a page that fails inside a route still shows the route's Retry with the navbar in place. (lead e2e)

## i18n
- [ ] AC-11: Given a signed-in user who opens the chat, when the language is English and then Vietnamese, then the message input's placeholder reads "Type your message..." and then "Nhập tin nhắn...", never "Add" or "Thêm". (lead e2e; OQ-2)
- [ ] AC-12: Given the SPA source, when searched for English JSX text, string literals in `title`, `aria-label`, `placeholder` and `alt`, validation messages, and English fallbacks passed to `Error`, `setError` or `||`, then no user-facing string remains outside the translation files; sentences are one key each and the product form's name field is labelled "Name". (OQ-2, OQ-3)
- [ ] AC-13: Given `src/locales/en/translation.json` and `src/locales/vi/translation.json`, when compared, then both define the same keys (plural forms aside), and every key the code passes to `t()` exists, so no raw key such as `admin.editProduct` or `common.select` reaches the screen. (OQ-2)
- [ ] AC-14: Given the language set to Vietnamese, when the cart, checkout (including its validation messages), confirmation, orders, product details, product admin (list, form and delete dialog), pagination and chat are opened, then their text is Vietnamese. (lead e2e for the product list and pagination, product details, cart, checkout validation, orders, product admin and chat; manual for the confirmation page and the delete dialog; OQ-3)

## Environment
- [ ] AC-15: Given the repository, when listed, then `src/UI/mango-ui/.env` is neither tracked nor present in the working tree, and `src/UI/mango-ui/.env.example` is tracked and documents `VITE_GATEWAY_URL`, `VITE_IDENTITY_URL` and `VITE_CHAT_URL` with the code's defaults.
- [ ] AC-16: Given a worktree with no `src/UI/mango-ui/.env`, when the AppHost starts, then the SPA signs in against the active identity provider and calls the gateway at `https://localhost:7000`, and the e2e suite passes. (lead e2e)
- [ ] AC-17: Given the SPA source, when searched, then each URL fallback is defined once and matches the stack: gateway `https://localhost:7000`, identity `https://localhost:8080`, chat `<gateway>/api`; the Vite dev proxy falls back to the gateway, not `http://localhost:5000`. (OQ-4)

## Non-functional
- [ ] Build: `pnpm --dir src/UI/mango-ui lint` and `pnpm --dir src/UI/mango-ui build` pass, with no new dependency, no `any`, and no new chunk-size warning.
- [ ] Security: no new unauthenticated surface; no token leaves `sessionStorage` or reaches a URL; the API client never starts an iframe renewal.
- [ ] Accessibility: existing `title` and `aria-label` texts are translated; the app-wide fallback uses `role="alert"`.

## Out of scope (reminder)
- Refresh-token rotation under Duende and the OpenIddict refresh lifetime (backlog follow-up 12).
- The expired-user guard redirect from SEC-SPA-001, the chat's generic error message, server-provided
  English text, number/currency/date formats, new ARIA labels for icon-only buttons, `index.html`'s
  static title, and the tracked `.vite/deps/` output.
