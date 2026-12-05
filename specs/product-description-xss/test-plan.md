# Test plan

## Coverage strategy
- **Unit (xUnit + Shouldly):** the Products.API description rule, in
  `tests/Services/Products.API.Tests/Features/Products/{CreateProduct,UpdateProduct}Tests.cs`. The
  same three theories run against both validators: markup rejected with the exact message, plain
  text accepted, and `<` followed by a space or digit accepted.
- **Lint/Build:** the SPA has no test runner, so its changes are covered by
  `pnpm --dir src/UI/mango-ui lint` and `build`; the lint now also bans `dangerouslySetInnerHTML`.
  Mango.Web's Razor views compile in `dotnet build MangoAspire.sln`. `nginx -t` in `nginx:alpine`
  checks the config syntax.
- **Manual:** rendering, the CSP and the headers were checked once in a browser and with `curl`
  against `dist/` served by `nginx:alpine` with this config and the API mocked (recorded in the
  ticket's Step 3). The admin 400 flow, line breaks and the Mango.Web cart need the AppHost.
- **Integration:** none. The Playwright suite (`pnpm --dir tests/e2e test`, 22 passed on this
  branch) is a regression net only: it runs against the Vite dev server, so it cannot see the nginx
  headers, and no spec renders a description with markup or saves an invalid one.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |              |             |      x     |    x   |
| AC-2  |              |             |      x     |    x   |
| AC-3  |              |             |      x     |    x   |
| AC-4  |              |             |      x     |    x   |
| AC-5  |              |             |      x     |    x   |
| AC-6  |      x       |             |            |        |
| AC-7  |              |             |      x     |    x   |
| AC-8  |      x       |             |            |        |
| AC-9  |              |             |      x     |    x   |
| AC-10 |              |             |            |    x   |
| AC-11 |              |             |      x     |        |

## Scenarios
- Priority 1 (main flow): a description holding `<img src=x onerror=…>` shows as literal text on
  the SPA card and details page with no script run; the validators reject a tag, an end tag, a
  comment and `<?` in both create and update.
- Priority 2 (functional / validation): plain text with `<` plus a space or digit, `>`, `&` and
  newlines is accepted; an admin saving markup gets a 400 and the form shows the API's message; a
  save failing without an `errorMessage` shows the generic error.
- Priority 3 (unhappy / edge / security): a legacy row with markup is stripped inertly by the edit
  form (no `onerror` without a CSP) and shows its tags as text in the SPA and the Mango.Web cart;
  an injected inline handler is blocked by the CSP; the headers are present on deep links,
  `/silent-callback`, static assets and error responses; reintroducing `dangerouslySetInnerHTML`
  fails lint.
- Priority 4 (UI / rare): the details page keeps typed line breaks; the card keeps its two-line
  clamp; the Mango.Web cart still cuts the description to 80 characters.

## Risks
- Several ticked ACs (AC-1, AC-2, AC-5, AC-9, AC-10) rest on one-off checks recorded in the ticket
  (a throwaway Playwright script and an `nginx:alpine` container), not on committed tests, so CI
  will not catch a regression there. Candidates: an e2e spec that saves a description with markup
  and expects the 400 and the message (would also cover AC-7), and a header check run against the
  nginx image rather than the Vite dev server.
- AC-3, AC-4 and AC-7 are not verified yet; they need the AppHost, and AC-4 needs a legacy row
  written straight to the database because the API now rejects markup.
- The validator rejects prose with no space after `<`, such as `x<y`; an admin sees the API's
  message and can add a space.
- `GlobalExceptionHandler`'s 400 mapping for validation failures has no test of its own.
