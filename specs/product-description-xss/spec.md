# Product descriptions as plain text, and SPA security headers

**Status:** in-review
**Owner:** Dang Phan
**Last updated:** 2026-12-05

> Written after implementation from the ticket's Plan, Decisions and verification evidence; the acceptance criteria record the behaviour as built.

## Problem
Product descriptions reached the page as raw HTML in four places:

- the SPA product card (`ProductCard.tsx`, `dangerouslySetInnerHTML`);
- the SPA product details page (`ProductDetailsPage.tsx`, the same);
- the SPA admin product form, whose `stripHtml` set `innerHTML` on a detached `div` (the `<img>`
  still loads there, so an `onerror` handler fires);
- the Mango.Web cart (`Views/Cart/Index.cshtml`, `@Html.Raw(...)`).

A description such as `<img src=x onerror=alert(1)>` therefore ran script for every visitor
(stored XSS), and the SPA keeps its tokens in `localStorage`, where that script can read them. The
SPA's nginx sent no security headers and no CSP, so nothing limited the damage of a future
injection sink. The repo-wide audit rated this P0, Critical (section "1. SEC-XSS-001" of the
backlog linked below).

## User & outcome
- **Shoppers** (SPA and Mango.Web) see a description as the text the admin typed. Markup in a
  description shows as literal characters and never runs. On the SPA details page, line breaks
  typed in the admin form are kept.
- **Admins** who save a description containing HTML markup get a 400 from Products.API, and the
  product form shows the API's reason ("Description must be plain text; HTML markup is not
  allowed.") instead of a generic error. Plain text that uses `<`, such as `a < b`, `Price < RM10`
  or `<3`, still saves. Opening a legacy product whose description holds markup strips the tags in
  the form without running anything.
- **Everyone using the SPA's nginx image** gets a CSP and the standard hardening headers on every
  response.
- **Developers** get a lint error if they reintroduce `dangerouslySetInnerHTML`.

## Scope
### In
- SPA card and details page render `product.description` as React text; the details page gets
  `white-space: pre-line`. The card keeps its two-line clamp.
- Admin form `stripHtml` uses `DOMParser` instead of `innerHTML`.
- Admin form shows the API's `errorMessage` when a save fails with one; otherwise the generic
  `common.error` text.
- Mango.Web cart: `@Html.Raw(...)` becomes Razor's encoded `@(...)`.
- Products.API `CreateProduct` and `UpdateProduct` validators reject HTML markup in the
  description, with unit tests.
- `src/UI/mango-ui/nginx.conf` sends `Content-Security-Policy`, `X-Frame-Options`,
  `X-Content-Type-Options`, `Referrer-Policy` and `Permissions-Policy`.
- ESLint bans `dangerouslySetInnerHTML` in the SPA.

### Out
- Token storage in `localStorage` and anything under `src/UI/mango-ui/src/auth/` (SEC-SPA-001).
- Cleaning existing rows in a live `products.description` (there is no database in this
  environment; the seed holds no markup at migration head).
- Rich-text descriptions or an HTML sanitizer such as DOMPurify: descriptions are plain text.
- Security headers on the Vite dev server (the AppHost runs `pnpm dev`, not nginx), Mango.Web or
  the APIs.
- A restrictive `default-src`, `connect-src`, `frame-src`, `img-src`, `style-src` or `font-src`.
- The Mango.Web `&amp;` double-encoding display bug on the home and details views.

## Constraints & assumptions
- **Descriptions are plain text**, decided by the user before the work started. The admin form
  already edits them as plain text in a `<textarea>`, and the seed holds no markup, so no new
  dependency is needed.
- **Validator rule:** a description matching `<[a-zA-Z/!?]` is rejected with "Description must be
  plain text; HTML markup is not allowed." HTML opens markup only when `<` is followed directly by
  a letter (tag), `/` (end tag), `!` (comment or doctype) or `?` (bogus comment); `<` followed by
  whitespace or a digit is always text. Known trade-off: prose without a space, such as `x<y`, is
  rejected. The rule is duplicated in both slices (Vertical Slice keeps each validator in its
  slice).
- **Error path:** `ValidationBehavior` throws `ValidationException`; `GlobalExceptionHandler`
  answers 400 with a `ResultModel<string>` whose `errorMessage` is the first validation message.
  The form renders that message as React text.
- **Legacy rows** that still hold markup show their tags as literal text. The SPA renders the raw
  string rather than stripping on every render; re-saving the row through the admin form strips
  the tags, and the validator stops new markup.
- **CSP is enforced but limited to deployment-independent directives:**
  `script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'self'`. The gateway,
  identity and chat URLs are baked into the bundle at build time from `VITE_*` variables, and
  `index.css` imports Google Fonts, so `connect-src`, `frame-src` and `default-src` are left unset
  rather than guessed.
- **Framing:** `X-Frame-Options: SAMEORIGIN` alongside `frame-ancestors 'self'`; `'self'`, not
  `'none'`, because oidc-client-ts loads `/silent-callback` in a same-origin iframe.
- **Header values:** `X-Content-Type-Options: nosniff`,
  `Referrer-Policy: strict-origin-when-cross-origin`,
  `Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=()`.
- **nginx:** the headers are declared at server level with `always` (sent on 4xx/5xx too). nginx
  drops inherited `add_header` directives in a location that declares its own, so such a location
  must repeat the block.

## Open questions
- [ ] Live data cleanup is not done. Before or after deploying, run
  `SELECT id, name FROM products WHERE description ~* '<[a-z/!?]';`; rows found show their tags as
  text until re-saved through the admin form. — owner: Dang Phan
- [ ] Mango.Web double encoding (display bug, not security): `Views/Home/Index.cshtml` and
  `Views/Home/Details.cshtml` wrap the description in `HtmlEncoder.Default.Encode` inside `@`, so
  `&` shows as `&amp;`. Open a small follow-up? — owner: Dang Phan
- [ ] Tightening the CSP (`default-src 'self'` plus `connect-src`, `frame-src`, `img-src`,
  `font-src`) needs the deployment's real URLs at container start, e.g. nginx `templates/` plus
  `envsubst`. — owner: Dang Phan
- [ ] Regression coverage: no e2e spec renders a description with markup or saves an invalid one,
  and the suite runs against the Vite dev server, so it cannot see the nginx headers. Add specs for
  them? — owner: Dang Phan

## Related
- Ticket: `.agent/tickets/SEC-XSS-001/ticket.md`
- Source: [docs/audits/2026-12-05-security-tech-debt-backlog.md](../../docs/audits/2026-12-05-security-tech-debt-backlog.md), section "1. SEC-XSS-001"
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md);
  [frontend-spa.md](../../.agent/memory/domains/frontend-spa.md),
  [ui-web.md](../../.agent/memory/domains/ui-web.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
