# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given a product whose description is
  `<img src=x onerror="window.__xss=1;alert(1)">Plain <b>bold</b>`, when a shopper views the SPA
  product list, then the card shows that string as literal text: no `<img>` element is created from
  it, no script runs and no dialog opens.
  - Evidence: browser check recorded in the ticket (Step 3; throwaway Playwright script, `dist/`
    served by `nginx:alpine` with this branch's `nginx.conf`, API mocked with that description) ->
    "list and details show the payload as literal text, 0 `<img>` elements, no script ran, 0 dialogs".
- [x] AC-2: Given the same product, when a shopper opens its SPA details page, then the description
  shows as literal text: no `<img>` element is created from it, no script runs and no dialog opens.
  - Evidence: browser check recorded in the ticket (Step 3; throwaway Playwright script, `dist/`
    served by `nginx:alpine`, API mocked with that description) -> "list and details show the
    payload as literal text, 0 `<img>` elements, no script ran, 0 dialogs".
- [ ] AC-3: Given a description typed in the admin form over two lines, when a shopper opens the
  SPA product details page, then the description shows on two lines.
  - Not yet verified: save a product whose description contains a line break, open
    `/product/<id>` and confirm the description shows on two lines (`white-space: pre-line`).
- [ ] AC-4: Given a cart that holds a product whose description contains markup (a legacy row),
  when the shopper opens the Mango.Web cart, then the description, cut to 80 characters, shows the
  markup as literal text and nothing from it runs.
  - Not yet verified: with the AppHost running, set a product's description to
    `<img src=x onerror=alert(1)>` directly in `products` (the API now rejects markup), add that
    product to the cart in Mango.Web, open the cart and confirm the tag shows as text and no dialog
    opens.
- [x] AC-5: Given a legacy description that holds markup with an event handler, when the admin
  product form converts it to plain text for editing (`stripHtml`), then it returns the text
  content and the handler never runs, even on a page without a CSP.
  - Evidence: browser check recorded in the ticket (Step 3) of the old and new `stripHtml` in
    Chromium on a page without CSP -> "old detached-div `innerHTML` fired `onerror` once,
    `DOMParser` fired 0 times, both returned `Hello world`".
- [x] AC-6: Given a create or update product request whose description contains HTML markup (a tag
  such as `<img src=x onerror=alert(1)>`, `<b>` or `<br/>`, an end tag `</p>`, a comment
  `<!-- -->`, or `<?xml`), when Products.API validates it, then validation fails on `Description`
  with "Description must be plain text; HTML markup is not allowed."
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` ->
    "Passed!  - Failed:     0, Passed:    41, Skipped:     0, Total:    41". xUnit
    `Validate_When_DescriptionContainsHtml_Then_IsInvalid` (six cases in each of
    `CreateProductTests` and `UpdateProductTests`); red on master's validators first, per the
    ticket (Step 3).
- [ ] AC-7: Given an admin in the SPA product form, when they save a description containing markup,
  then Products.API answers 400 and the form shows "Description must be plain text; HTML markup is
  not allowed."; when a save fails without an `errorMessage`, the form shows the generic
  `common.error` text.
  - Not yet verified: with the AppHost running, sign in as admin, open `/admin/products`, save a
    product with the description `Sweet <b>mango</b>`, and confirm the response is 400 and the form
    shows that message; then make a save fail without a body (e.g. Products.API stopped) and confirm
    the generic error shows.
- [x] AC-8: Given a create or update product request whose description is plain text that uses
  `<`, `>` or `&` (`a < b`, `Price < RM10`, `<3`, `We <3 mangoes`,
  `Spicy level > 3, sweetness >= 2`, `Fish & chips`) or spans several lines, when Products.API
  validates it, then it is valid.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` ->
    "Passed!  - Failed:     0, Passed:    41, Skipped:     0, Total:    41". xUnit
    `Validate_When_LessThanIsFollowedBySpaceOrDigit_Then_IsValid`,
    `Validate_When_DescriptionIsPlainText_Then_IsValid` (in both test classes).
- [x] AC-9: Given the SPA served by its nginx image, when any response is returned (the app shell
  `/`, a deep link such as `/product/123`, `/silent-callback`, a JS asset, or a 4xx error), then it
  carries `Content-Security-Policy: script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'self'`,
  `X-Frame-Options: SAMEORIGIN`, `X-Content-Type-Options: nosniff`,
  `Referrer-Policy: strict-origin-when-cross-origin` and
  `Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=()`.
  - Evidence: `nginx -t` in `nginx:alpine` with this config (ticket Step 3) -> "nginx:
    configuration file /etc/nginx/nginx.conf test is successful". `curl -D -` against the same
    container (ticket Step 3) -> "all five headers on `/`, `/silent-callback`, `/product/123`, a JS
    asset and a `405` error response".
- [x] AC-10: Given the SPA behind its nginx with this CSP, when the app loads, then it renders with
  no CSP violations; and when an inline event handler such as `<img onerror>` is injected into the
  page, then the CSP blocks it and the handler does not run.
  - Evidence: browser check recorded in the ticket (Step 3; throwaway Playwright script, `dist/`
    served by `nginx:alpine`) -> "the app rendered with 0 CSP violations; an injected
    `<img onerror>` was blocked by the CSP (violation logged, handler did not run)".
- [x] AC-11: Given SPA source that uses `dangerouslySetInnerHTML`, when ESLint checks it with the
  SPA's config, then it fails with a `no-restricted-syntax` error naming SEC-XSS-001; the current
  source passes.
  - Evidence: `pnpm exec eslint --stdin --stdin-filename src/Probe.tsx` (in `src/UI/mango-ui`) on
    `<div dangerouslySetInnerHTML={{ __html: html }} />` -> "error  dangerouslySetInnerHTML renders
    raw HTML and opened a stored-XSS hole (SEC-XSS-001). Render text instead  no-restricted-syntax".
    `pnpm --dir src/UI/mango-ui lint` -> exit 0, no findings.

## Non-functional
- [x] Security: no raw-HTML sink on product data remains under `src/` (`dangerouslySetInnerHTML`,
  `Html.Raw`, or an `innerHTML` assignment).
  - Evidence: `grep -rn "dangerouslySetInnerHTML\|Html.Raw\|\.innerHTML" src --include=*.tsx --include=*.ts --include=*.cshtml --exclude-dir=node_modules --exclude-dir=dist --exclude-dir=bin --exclude-dir=obj`
    -> only `btn.innerHTML = theme === 'dark'` in the `_Layout.cshtml` of Identity.API,
    OpenIdentity.App and Mango.Web: a constant theme-icon string, not product data.
- [x] Security: no new dependency, endpoint or project reference (no HTML sanitizer library;
  descriptions are text).
  - Evidence: `git diff --name-only origin/master...HEAD -- Directory.Packages.props src/UI/mango-ui/package.json src/UI/mango-ui/pnpm-lock.yaml 'src/Services/*/Routes/*' 'src/Services/*/*.csproj'`
    -> no output.
- Performance and accessibility: not affected (one linear regex per create or update; no new UI
  controls).

## Out of scope (reminder)
- Token storage in `localStorage` and `src/UI/mango-ui/src/auth/` (SEC-SPA-001).
- Cleaning existing rows that hold markup in a live database (see the spec's Open questions).
- Rich-text descriptions or an HTML sanitizer.
- Security headers on the Vite dev server, Mango.Web or the APIs; a restrictive `default-src`,
  `connect-src`, `frame-src`, `img-src`, `style-src` or `font-src`.
- The Mango.Web `&amp;` double encoding on the home and details views.
