# Razor UI — `Identity.API` and `Mango.Web`

The MVC/Razor side of the product. The React SPA is separate — see
`.agent/memory/domains/frontend-spa.md`.

## Emerald Calm design system

- Primary `#10B981`, accent `#F59E0B`, neutrals from `--ec-gray-*`.
- Font: Montserrat via the Google Fonts CDN (`display=swap`), loaded independently in each app.
- Bootstrap 5.3.3 (CDN) for grid and utilities only — all component styling is custom BEM.
- Icons: Font Awesome 6.5.0 (CDN).

## Front-end libraries — CDN with SRI, nothing vendored

- No app has a `wwwroot/lib` (REFACTOR-VSA-001 deleted the 2021 copies). Every third-party asset
  comes from a CDN with `integrity` + `crossorigin="anonymous"`; an upgrade means a new URL and a new
  `sha384` of the served file.
- Only Mango.Web uses jQuery: 3.7.1 in `_Layout.cshtml` (its 2012 datetimepicker in `site.js` needs
  3.x APIs such as `$.proxy`, so not jQuery 4), and jquery-validation 1.22.1 + unobtrusive 4.0.0 in
  `_ValidationScriptsPartial.cshtml`.
- The identity apps load no jQuery and have no validation partial; their forms validate on the server.
- **Identity.API's CSP blocks its own CDN assets.** `SecurityHeadersAttribute` (Duende quickstart)
  sends `default-src 'self'`, so the jsDelivr Bootstrap, Font Awesome, Google Fonts and the inline
  theme script in its layout do not load; its pages render with `site.css` only. OpenIdentity.App and
  Mango.Web send no CSP. Open follow-up in REFACTOR-VSA-001.
- **The identity layouts' Bootstrap bundle `integrity` is wrong** (`…NkmXc4s9bIOgUxi8T…`; the served
  5.3.3 file is `…NkmXc5s9fDVZLESaAA55NDzOxhy9GkcIdslK1eN7N6jIeHz`), so the bundle never runs there.
  Mango.Web's was corrected in REFACTOR-VSA-001. Verify an SRI value by hashing the served file
  (`curl … | openssl dgst -sha384 -binary | openssl base64 -A`); never copy one from memory.

## CSS architecture

- Each app (`Identity.API`, `Mango.Web`) has its own `wwwroot/css/site.css`.
- **No shared CSS between services** — the same token names, deliberately separate files.
- All custom properties are defined under `:root` and overridden in `[data-bs-theme="dark"]`.
- BEM prefix `.mango-*` on every block, to avoid collisions with Bootstrap classes. Key blocks:
  `.mango-nav`, `.mango-card`, `.mango-table`, `.form-card`, `.auth-card`, `.mango-btn`,
  `.mango-badge`, `.mango-alert`, `.mango-pagination`, `.mango-hero`, `.mango-footer`.

## Dark mode

Stored in `localStorage('mango-theme')` and applied via the `data-bs-theme` attribute on `<html>`
(Bootstrap 5.3 native dark mode). **The toggle script runs inline before body paint** (in
`_Layout.cshtml`) to prevent a flash of the wrong theme. Keep it inline and keep it first.

## Navbar

Sticky via `position: sticky; top: 0; z-index: 1030`, with a 3px emerald bottom border
(`border-bottom: 3px solid var(--ec-primary)`).

## `Identity.API` view conventions

- **Always** use the `Identity.API.MainModule.Account.*` and `Identity.API.MainModule.Home.*`
  ViewModel namespaces. **Never** reference `Duende.IdentityServer.Models.*` directly in a view —
  the project wraps them. Auth pages put `@using Identity.API.MainModule.Account` at the top.
- Login and Register use the `.auth-card` centered layout (max-width 480–520px).
- Register has no role picker (SEC-AUTH-001): new accounts always get `Customer`.

## `Mango.Web` view gotchas

### `datetime-local` input + ASP.NET model binding

`asp-for` on `type="datetime-local"` renders the value in locale format
(`"10/03/2026 19:00:00"`), which the browser ignores — **the time portion is silently lost**. Use a
plain `name=` attribute plus an explicit ISO value:

```html
<input type="datetime-local"
       name="CartHeader.PickupDateTime"
       value="@(model.PickupDateTime > DateTime.MinValue ? model.PickupDateTime.ToString("yyyy-MM-ddTHH:mm") : "")" />
<!-- filled on submit with Date.getTimezoneOffset() for the picked time -->
<input id="pickup-utc-offset" name="pickupUtcOffsetMinutes" type="hidden" />
```

The input posts browser wall time with no offset, so the server cannot tell the instant without
the hidden offset (BUGHUNT-001; see `.agent/memory/domains/cart-checkout.md`). Always pair this
with server-side future-date validation in UTC — never rely on the client `min` alone.

### Product descriptions are plain text

Products.API validators reject markup in a description (SEC-XSS-001), so views print it with
Razor's encoded `@(...)`; `Html.Raw` on product data was the stored-XSS sink. `@` already
HTML-encodes a string, so an explicit HtmlEncoder call inside it encodes twice: `Home/Index.cshtml`
and `Home/Details.cshtml` did that, and showed `&` as `&amp;` until BUGHUNT-001.

### Antiforgery, session expiry, product version (BUGHUNT-001)

- `Program.cs` adds `AutoValidateAntiforgeryTokenAttribute` globally: every POST/PUT/PATCH/DELETE
  needs the token. Forms rendered with `asp-action` carry it. A JS POST must send the
  `RequestVerificationToken` header (`site.js` reads the token `_ChatWidget.cshtml` renders). Logout
  and cart Remove are `[HttpPost]` and posted by forms; a GET link to them no longer works.
- Gotcha: an antiforgery token is bound to the signed-in user, so once the cookie lapses a form
  rendered while signed in fails the global check with a blank 400. Logout is therefore
  `[IgnoreAntiforgeryToken]` and validates the token by hand while still signed in; otherwise a
  lapsed session could never end the IdP session. Without a signed-in user it requires a
  same-origin request (`Sec-Fetch-Site`, else `Origin`), because a cross-site form post also
  arrives without the SameSite=Lax auth cookie and would look like a lapsed session.
- A sign-in challenged by a non-GET request (a lapsed session posting a form) returns to the form's
  page, taken from a same-scheme, same-host Referer (`OnRedirectToIdentityProvider`), else `/`; the
  default would replay the POST URL as a GET and land on a 405.
- The cookie session ends when the saved access token's `expires_at` passes (`OnValidatePrincipal`
  rejects and signs out). The token is never refreshed, and sliding expiration used to keep the
  cookie alive while every API call got 401.
- The product edit form posts a hidden `Version`, so Products.API refuses an edit from a stale form;
  `RefitExceptionFilter` shows a `ResultModel` refusal's `errorMessage`.

### CSS `line-clamp`

Always emit both the prefixed and the standard property:

```css
-webkit-line-clamp: 3;
line-clamp: 3;
```
