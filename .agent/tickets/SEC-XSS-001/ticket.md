---
id: SEC-XSS-001
kind: security
status: completed
priority: high
createdUtc: 2026-12-04T17:20:00Z
updatedUtc: 2026-12-05T00:23:46Z
completedUtc: 2026-12-05T00:07:00Z
tags: [xss, csp, nginx, mango-ui, mango-web, products]
---

# SEC-XSS-001 — Stop rendering product descriptions as raw HTML; add security headers

## Plan
*Approved by the user before Step 2 starts.*

### Threat / goal
Stored XSS (P0, Critical; High once SEC-AUTH-001 is merged). Product descriptions reach the page as
HTML in four places, so a description such as `<img src=x onerror=alert(1)>` runs script for every
visitor, and the SPA keeps its tokens in `localStorage` where that script can read them:

- `src/UI/mango-ui/src/components/ProductCard/ProductCard.tsx:30` — `dangerouslySetInnerHTML`
- `src/UI/mango-ui/src/pages/ProductDetailsPage/ProductDetailsPage.tsx:94` — the same
- `src/UI/mango-ui/src/pages/AdminProductsPage/ProductFormHelpers.ts:25` — `div.innerHTML = html`
  on a detached `div`; the `<img>` still loads, so `onerror` fires
- `src/UI/Mango.Web/Views/Cart/Index.cshtml:48` — `@Html.Raw(cartObj.Product.Description…)`

`src/UI/mango-ui/nginx.conf` sends no security headers and the SPA has no CSP, so nothing limits the
damage of any future injection sink. Source: backlog `docs/audits/2026-12-05-security-tech-debt-backlog.md`,
section "1. SEC-XSS-001".

### Scope
In:
- Render descriptions as plain text in the SPA list and details page.
- Make the admin form's `stripHtml` inert (`DOMParser` instead of `innerHTML`).
- Encode the description in the Mango.Web cart (and any other `Html.Raw` on product data).
- Products.API `CreateProduct` / `UpdateProduct` validators reject HTML markup in the description,
  with unit tests.
- Security headers (CSP, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`,
  framing protection) in `src/UI/mango-ui/nginx.conf`.

Out:
- Token storage in `localStorage` and anything under `src/UI/mango-ui/src/auth/` (SEC-SPA-001,
  in progress on another branch).
- Cleaning existing rows in a live `products.description` (backlog step 7): there is no database in
  this environment. The current seed (`Data/SeedData/products.json` and the migrations up to
  `AddSeedData`) holds no markup; the `<br/>` in `20260117060533_SeedData` is overwritten by
  `20260207075936_AddSeedData`.
- Vite dev-server headers (the AppHost runs `pnpm dev`, not nginx).
- Headers for Mango.Web and the APIs.

### Steps
1. SPA: `ProductCard.tsx` and `ProductDetailsPage.tsx` render `{product.description}` as text;
   `ProductDetailsPage.css` gets `white-space: pre-line` so line breaks typed in the admin
   `<textarea>` survive.
2. SPA: `ProductFormHelpers.ts` `stripHtml` uses
   `new DOMParser().parseFromString(html, 'text/html').body.textContent ?? ''`.
3. Mango.Web: `Views/Cart/Index.cshtml` uses Razor's encoded `@(...)` instead of `@Html.Raw(...)`;
   grep the other views for `Html.Raw` on product data.
4. Products.API: `CreateProduct.Command.Validator` and `UpdateProduct.Command.Validator` reject a
   description matching `<[a-zA-Z/!?]` (first shipped as `<\s*[a-zA-Z/!]`; changed in review); tests in
   `tests/Services/Products.API.Tests/Features/Products/{Create,Update}ProductTests.cs`.
5. `src/UI/mango-ui/nginx.conf`: server-level `add_header … always` for the headers above.

### Verification
- `dotnet build MangoAspire.sln` — 0 errors; per-project warnings not above the baseline.
- `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj`, then `dotnet test MangoAspire.sln`.
- `dotnet format --verify-no-changes MangoAspire.sln --include <changed .cs files>`.
- `pnpm install --dir src/UI/mango-ui --frozen-lockfile`, `pnpm --dir src/UI/mango-ui lint`, `pnpm --dir src/UI/mango-ui build`.
- `grep` for `dangerouslySetInnerHTML`, `innerHTML` and `Html.Raw` in the SPA and Mango.Web.
- `nginx -t` on the new config (nginx is not installed locally; try the `nginx:alpine` image the
  Dockerfile uses).

### Risks and open questions
- A legacy row that still holds markup now shows the tags as literal text in the SPA and Mango.Web
  cart instead of rendering them. The admin form strips tags on edit, so saving it once cleans the
  row, and the new validator stops new markup.
- The validator rejects `<` followed by a letter, `/`, `!` or `?` even in prose (e.g. `x<y`).
  `a < b`, `Price < RM10`, `<3` and `3 > 2` pass (review fix; see Decisions).
- CSP: see Decisions for what is enforced and why `connect-src` / `frame-src` are not set.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user — the user asked for direct implementation without an approval
        pause (see Session Log, 2026-12-05)
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — SPA list/details render text, `stripHtml` uses `DOMParser`,
        Mango.Web cart uses `@(...)`, Products.API validators reject markup (+22 test cases),
        `nginx.conf` security headers. No other `Html.Raw` on product data in Mango.Web (the
        remaining `innerHTML` hits are constant theme-icon strings in the `_Layout` views).
  - [x] Review fixes (4 findings, all accepted by the lead) — validator regex `<[a-zA-Z/!?]`;
        tests pin the rule (`<?xml` fails; `a < b`, `Price < RM10`, `<3` pass); the admin form
        shows the API's `errorMessage` on a 400; ESLint bans `dangerouslySetInnerHTML`
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing —
        `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj`: red on master's
        validators (`Failed: 12, Passed: 10, Total: 22` for the new cases), then
        `Passed! - Failed: 0, Passed: 35, Skipped: 0, Total: 35`;
        `dotnet test MangoAspire.sln`: 8 projects, 334 passed, 0 failed;
        `pnpm install --dir src/UI/mango-ui --frozen-lockfile`: `Done in 2.4s`;
        `pnpm --dir src/UI/mango-ui lint`: exit 0, no findings;
        `pnpm --dir src/UI/mango-ui build`: `✓ built in 215ms`;
        `dotnet format --verify-no-changes MangoAspire.sln --include <the 4 changed .cs files>`: exit 0;
        `nginx -t` (in `nginx:alpine`, config mounted as `conf.d/default.conf`):
        `nginx: configuration file /etc/nginx/nginx.conf test is successful`
  - [x] Security check clean (scan/audit shows no new findings) — no `dangerouslySetInnerHTML`
        or `Html.Raw` left under `src/`. Browser check (throwaway Playwright script, cached
        Chromium, `dist/` served by `nginx:alpine` with this config, API mocked with the description
        `<img src=x onerror="window.__xss=1;alert(1)">Plain <b>bold</b>`): list and details show
        the payload as literal text, 0 `<img>` elements, no script ran, 0 dialogs; the app rendered
        with 0 CSP violations; an injected `<img onerror>` was blocked by the CSP (violation
        logged, handler did not run). `stripHtml` on a page without CSP: old detached-div
        `innerHTML` fired `onerror` once, `DOMParser` fired 0 times, both returned `Hello world`.
        `curl -D -` against the same container: all five headers on `/`, `/silent-callback`,
        `/product/123`, a JS asset and a `405` error response.
  - [x] Zero compiler warnings (fix-warnings), if code changed — `dotnet build MangoAspire.sln
        --no-incremental`: `108 Warning(s)`, `0 Error(s)`; the sorted warning list is identical
        to the pre-change baseline (Identity.API 82, Mango.Web 16, Products.API.Tests 5,
        Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1, Orders.API.Tests 1)
  - [x] Review fixes re-verified —
        `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj`: against the
        previous regex the new cases are red (`Failed: 6, Passed: 22, Total: 28` for
        `Validate_When_*`: `<?xml`, `a < b`, `Price < RM10` in both slices), then
        `Passed! - Failed: 0, Passed: 41, Skipped: 0, Total: 41`;
        `dotnet build MangoAspire.sln --no-incremental`: `108 Warning(s)`, `0 Error(s)`, sorted
        warning list identical to the baseline;
        `dotnet format --verify-no-changes MangoAspire.sln --include <the 4 changed .cs files>`: exit 0;
        `pnpm --dir src/UI/mango-ui lint`: exit 0; `pnpm --dir src/UI/mango-ui build`:
        `✓ built in 215ms`; a stdin probe
        `<div dangerouslySetInnerHTML={{ __html: html }} />` through `pnpm exec eslint --stdin`:
        `error  dangerouslySetInnerHTML renders raw HTML and opened a stored-XSS hole (SEC-XSS-001).
        Render text instead  no-restricted-syntax`
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — nothing in `docs/` or the module READMEs describes these
        sinks or the nginx headers; the audit backlog is left as the historical record
  - [x] Conventional commit created — `106c5e9`, `e80040d`, `19003a1`, plus the ticket/memory commit
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious —
        `frontend-spa.md` (nginx headers, CSP scope, `DOMParser`), `ui-web.md` (replaced the
        double-encoding `HtmlEncoder` recipe); `sync-agent-harness.ps1 -Check`: `harness check: OK`

## Links
- Branch: `fix/SEC-XSS-001-product-description-xss` (from `origin/master` at `194aba7`)
- Commits: `106c5e9` fix(ui): render product descriptions as text,
  `e80040d` fix(products): reject HTML markup in product descriptions,
  `19003a1` fix(mango-ui): send security headers from nginx,
  `b747131` chore(harness): record SEC-XSS-001 ticket, memory and facts allowlist, plus
  fix(products): address SEC-XSS-001 review findings
- PRs: #57 (squash-merged as `4fc3024`); spec added after merge in a docs-only follow-up PR
- Files: `src/UI/mango-ui/src/components/ProductCard/ProductCard.tsx`,
  `src/UI/mango-ui/src/pages/ProductDetailsPage/ProductDetailsPage.{tsx,css}`,
  `src/UI/mango-ui/src/pages/AdminProductsPage/{ProductFormHelpers.ts,ProductFormModal.tsx}`,
  `src/UI/mango-ui/eslint.config.js`,
  `src/UI/mango-ui/nginx.conf`, `src/UI/Mango.Web/Views/Cart/Index.cshtml`,
  `src/Services/Products.API/Features/Products/{CreateProduct,UpdateProduct}.cs`,
  `tests/Services/Products.API.Tests/Features/Products/{CreateProduct,UpdateProduct}Tests.cs`,
  `scripts/harness/facts-allowlist.txt`
- Docs: `docs/audits/2026-12-05-security-tech-debt-backlog.md` (source of the ticket),
  `specs/product-description-xss/` (spec, acceptance criteria, test plan)
- Memory: `.agent/memory/domains/frontend-spa.md`, `.agent/memory/domains/ui-web.md`

## Decisions
- **Descriptions are plain text** (decided by the user before the work started). The admin form
  already edits them as plain text in a `<textarea>` (`ProductFormHelpers.ts` `stripHtml` →
  `ProductFormModal.tsx:142`), and the current seed holds no markup. So every view renders text; no
  DOMPurify or other new dependency.
- **The SPA renders the raw string, not a tag-stripped one.** Rejected: running `stripHtml` on every
  card render. The current seed holds no markup, the validator now blocks new markup, and a stray
  tag showing as text is harmless and visible, so an admin can fix the row (the edit form strips it).
  So `stripHtml` stays private to `ProductFormHelpers.ts`; no shared util was needed.
- **`white-space: pre-line` on the details page only.** Newlines typed in the admin `<textarea>`
  used to collapse under HTML rendering; the details page now keeps them. The card keeps its
  two-line clamp unchanged.
- **Mango.Web cart: encode, don't strip.** `@Html.Raw(...)` became `@(...)`, the smallest change.
  Rejected: copying the `Regex.Replace` + `HtmlEncoder.Default.Encode` used by `Home/Index` and
  `Home/Details`, because inside `@` that encodes twice (see Open Questions).
- **Validator regex `<[a-zA-Z/!?]`, duplicated in both slices** (review fix 1; this replaces the
  first version, `<\s*[a-zA-Z/!]`, copied from the brief's example). HTML opens markup only when `<`
  is followed directly by a letter (tag), `/` (end tag), `!` (comment/doctype) or `?` (bogus
  comment); `<` followed by whitespace or a digit is always text. So the old `\s*` only produced
  false positives (`Price < RM10`, `mild < medium`) and missed `<?`. Vertical Slice keeps each
  command's validator in its slice; a shared rule extension would be a new pattern for one line.
  Static `Regex.IsMatch` (cached, linear pattern) rather than `[GeneratedRegex]`, which would make
  the nested command classes `partial`. Null-guarded because FluentValidation continues past a
  failed `NotEmpty()`.
- **Tests pin the `<` rule** (review fix 2). The `"< script>alert(1)</script>"` case only failed
  because of `</script>`, so it is replaced by `<?xml` in the "contains HTML" theory, and a new
  theory `Validate_When_LessThanIsFollowedBySpaceOrDigit_Then_IsValid` holds `a < b`,
  `Price < RM10` and `<3`, in both test classes.
- **Admin form shows the API's reason on a 400** (review fix 3). `ProductFormModal.tsx`'s `catch`
  uses `isAxiosError<ResultModel<string>>` and shows `response.data.errorMessage` when it is a
  non-empty string (`GlobalExceptionHandler` returns the first validation message in a
  `ResultModel<string>`); otherwise the generic `t('common.error')`. The message renders as React
  text. Rejected: importing `getErrorMessage` from `AdminCouponsPage/couponErrors.ts` (couples two
  lazy admin pages and a coupons-named file), or moving it to a shared module (touches the coupons
  page, outside this ticket).
- **ESLint bans `dangerouslySetInnerHTML`** (review fix 4) with core `no-restricted-syntax`
  (selector `JSXAttribute[name.name='dangerouslySetInnerHTML']`) in the existing `**/*.{ts,tsx}`
  block of `eslint.config.js`; no new dependency. A future legitimate use needs an
  `eslint-disable` with a reason, which makes it visible in review.
- **CSP is enforced, limited to deployment-independent directives.** The brief allowed falling
  back to `Content-Security-Policy-Report-Only` if `connect-src`/`frame-src` could not be expressed
  for every deployment. They cannot: the gateway, identity and chat URLs are baked in at build time
  from `VITE_*` (`.env` is `.dockerignore`d, so the image uses the code fallbacks
  `https://localhost:7000` / `:8080`, while `.env` says `:7101`), and `index.css` imports Google
  Fonts. Instead of making the whole CSP report-only, the policy simply leaves `default-src`,
  `connect-src`, `frame-src`, `img-src`, `style-src` and `font-src` unset (unrestricted) and
  **enforces** `script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'self'`,
  none of which depends on the deployment. Checked before enforcing: the built `index.html` has no
  inline script, the bundles contain no `eval`/`new Function`, and the app rendered with zero CSP
  violations behind nginx. Rejected: report-only for everything (drops the XSS protection that
  `script-src 'self'` gives, e.g. inline `onerror` handlers); hard-coding the `.env` URLs into
  `connect-src` (wrong for the Docker image and any other deployment); nginx `templates/` +
  `envsubst` (Dockerfile change and new runtime variables, beyond this ticket).
- **`X-Frame-Options: SAMEORIGIN` alongside `frame-ancestors 'self'`** for browsers without CSP
  level 2; `'self'` (not `'none'`) because oidc-client-ts loads `/silent-callback` in a
  same-origin iframe.
- **`Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=()`**: the SPA uses none
  of them (grep for `getUserMedia`, `geolocation`, `PaymentRequest` found nothing).
- **Headers at server level, not per location**, with a comment about nginx dropping inherited
  `add_header` in a location that declares its own. Rejected: an `include` snippet per location
  (needs a Dockerfile `COPY` change).
- **Facts allowlist**: removing the last `dangerouslySetInnerHTML` and `Html.Raw` made the
  harness Facts lint flag `.claude/skills/code-review/references/rules.md` and `ui-web.md`, which
  name them as things to avoid. Both are listed in `scripts/harness/facts-allowlist.txt` under
  "Anti-patterns" rather than rewording the review rule.
- **`UpdateProductTests.cs` gained a UTF-8 BOM**: `dotnet format --verify-no-changes --include`
  reported `CHARSET` on it (pre-existing on master); fixed because the file was touched anyway.

## Gotchas
- A detached element is not inert: `document.createElement('div').innerHTML = '<img src=x onerror=…>'`
  starts loading the image and fires `onerror`. `DOMParser` documents run no script and load nothing.
- Razor `@expr` already HTML-encodes strings, so `@HtmlEncoder.Default.Encode(x)` double-encodes.
- nginx drops all inherited server-level `add_header` directives in any location that declares
  its own `add_header`.
- The installed Playwright (1.65.2) wants Chromium build 1255; only 1254 was cached, so the
  throwaway check passed `executablePath` instead of downloading browsers.

## Open Questions
- **Live data cleanup (backlog step 7) is not done**: no database here. Before or after deploying,
  run against `products`: `SELECT id, name FROM products WHERE description ~* '<[a-z/!?]';`.
  Rows found will show their tags as text until re-saved through the admin form, which strips them.
- **Mango.Web double encoding** (display bug, not security): `Views/Home/Index.cshtml` and
  `Views/Home/Details.cshtml` wrap the description in `HtmlEncoder.Default.Encode` inside `@`, so
  `&` shows as `&amp;`. Left alone to keep this ticket minimal; worth a small follow-up.
- **Tightening the CSP** (`default-src 'self'` plus `connect-src`/`frame-src`/`img-src`/`font-src`)
  needs the deployment's real URLs at container start, e.g. nginx `templates/` + `envsubst`.
- **E2E**: per the lead, the Aspire AppHost and `tests/e2e` were not run (parallel agents would
  collide on ports). `pnpm --dir tests/e2e test` covers the admin products page
  (`regressions.spec.ts`) but runs against the Vite dev server, so it cannot see the nginx headers;
  no spec covers description rendering yet.

## Blockers

## Session Log
### 2026-12-05
- Branched from `origin/master` (`194aba7`). The user asked for this ticket to be implemented
  directly, so the plan was written and work proceeded without pausing for approval.
  `.agent/state/current.json` is deliberately not updated: other tickets are running in parallel
  on other branches and would conflict on it.
- Found that the original `SeedData` migration seeded `<br/>` in four descriptions; the later
  `AddSeedData` migration overwrites them, so a database migrated to head holds no markup.
- TDD for the validators: 12 HTML cases red on master's validators, green after the fix.
- Lead instructions mid-task: decide choices without asking (recorded under Decisions); do not
  start the AppHost or run `tests/e2e`. Neither was run. The browser check used a throwaway script
  in the session scratchpad against a uniquely named `nginx:alpine` container on port 18089,
  removed afterwards.
- Status `awaiting_approval`: awaiting PR review. Not pushed; no PR opened.
- Code review came back approved with four findings; the lead decided to fix all four on this
  branch (review fixes, see Decisions): (1, Low) regex `<\s*[a-zA-Z/!]` → `<[a-zA-Z/!?]`;
  (2, Low) tests pin the `<` rule; (3, Low) the admin form shows the API's `errorMessage`;
  (4, Nit) ESLint `no-restricted-syntax` bans `dangerouslySetInnerHTML`. The new tests were red
  against the old regex (6 failures) and green after. Re-verified: Products tests 41/41, build
  108 warnings identical to the baseline, format, lint and build clean. AppHost and e2e still not
  run. Committed as `fix(products): address SEC-XSS-001 review findings (SEC-XSS-001)`; not pushed.
- Added `specs/product-description-xss/` after implementation: the Step 1 spec was missed although
  the ticket changes user-facing behaviour. The ACs record the behaviour as built, ticked only with
  evidence from Step 3 or re-run now (Products tests 41/41, SPA lint and build, the ESLint stdin
  probe, the sink grep); AC-3, AC-4 and AC-7 stay open pending an AppHost check. The lead's
  Playwright run on this branch (`pnpm --dir tests/e2e test`: 22 passed) exercises none of the ACs,
  so the spec cites it as regression only.
- 2026-12-05: PR #57 merged into master as `4fc3024`. Spec status set to `shipped`, ticket `completed`.
