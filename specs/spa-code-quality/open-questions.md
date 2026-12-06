# Open questions — SPA code quality (SPA-DEBT-001)

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — When a renewal after a 401 fails, should the SPA send the user to sign in at once, or end the session and leave the decision to the route guards?

**Owner:** Dang Phan (product owner) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, SPA-DEBT-001 brief (pre-authorised the agent's recommendation under the user's 2026-12-06 instruction to orchestrate these tickets end to end): option B, end the session and let the route guards decide; only a refusal by the identity provider ends it.
**Traced to:** AC-3, AC-4

### Problem statement
The new single 401 handler needs a rule for the case where the identity provider refuses to renew
the session. Today's rule (redirect to sign-in at once) decides what a shopper sees whenever a token
dies mid-session.

### Background & business context
- Fact: on a failed renewal the interceptor calls `userManager.signinRedirect()` without `url_state`
  (`src/UI/mango-ui/src/hooks/useApiClient.ts:50-52`), so the user is taken to the sign-in page from
  any page, public ones included, and lands on `/` afterwards.
- Fact: a failed automatic renewal already removes the stored user and leaves the redirect to the
  guards, which pass the current path as `url_state` (`src/auth/AuthContext.tsx:60-68`,
  `ProtectedRoute.tsx:20-27`; SEC-SPA-001).
- Fact: the catalogue and product pages are public (`App.tsx:52,61`); only cart, checkout, orders
  and admin pages need a session.
- Goal: shoppers keep browsing when a session ends, and come back to where they were after signing in.

### Business impact
- Users / UX: decides whether an expired session interrupts browsing and where the user lands after
  signing in again.
- Business process & revenue: a shopper thrown off a product page may not come back to it.
- Technical & data: none beyond the SPA.
- Operations & support: none.
- Compliance & risk: none; the session ends either way and no token is kept.
- Downstream: `specs/spa-token-storage/` behaviour stays; e2e specs that sign in are unaffected.
- Cost of delay: blocks the 401 handler's failure path.

### Assumptions & constraints
- Assumption: a refused renewal (`invalid_grant`, revoked or expired refresh token) is the normal
  way a session ends mid-tab — confirm with Dang Phan.
- Constraint: SEC-SPA-001's rule that a failed renewal removes the stored user must hold
  (`specs/spa-token-storage/`).

### Available options
- **A — Redirect at once (today):** any refused renewal sends the user to the sign-in page. Pros:
  no change. Cons: interrupts public pages; loses the return path; differs from the automatic
  renewal's handling.
- **B — End the session, guards decide:** remove the stored user; protected pages sign in again and
  return to the same page; public pages carry on signed out (the Login button shows). A timeout or
  network error keeps the session and only fails the call. Pros: one rule for both renewal paths;
  keeps the return path; no surprise redirects. Cons: on a public page the user may not notice
  they were signed out until they open the cart.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| User experience | Low: redirects from public pages, returns to `/` | High: stays on the page, returns to it after sign-in |
| Consistency with SEC-SPA-001 | Low: a second, different failure rule | High: same rule as the automatic renewal |
| Development effort (lower is better) | Low: no change | Low: remove the user and reject |

Same for all: Technical feasibility (High), Risk / compliance (Low: no token survives either way)

**Trade-off:** A wins only on effort, which is equal in practice; B wins on experience and
consistency, and consistency decides it because two failure rules for one session would surprise
users and future maintainers.

### PO recommendation & rationale
**Recommend B.** A refused renewal means the session is over, so end it the same way the automatic
renewal does and let the page decide whether a sign-in is needed. Trade-off accepted: a shopper on a
public page sees the Login button instead of a sign-in page.

### Risks & dependencies
- A transient identity-provider outage could look like a refusal — mitigation: only an
  `ErrorResponse` from the provider ends the session; timeouts and network errors keep it.

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (product owner) · **Question:** When the identity provider refuses to renew, end the session and let the page decide (B)? · **Needed by:** before Step 2 of SPA-DEBT-001
- **Until then:** the rest of the single-client work.

### Information gaps
None.

## OQ-2 — Which strings count as user-facing and move to the translation files?

**Owner:** Dang Phan (product owner) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, SPA-DEBT-001 brief (pre-authorised the agent's recommendation under the user's 2026-12-06 instruction to orchestrate these tickets end to end): option B, everything the code writes that a user reads or hears.
**Traced to:** AC-11, AC-12, AC-13

### Problem statement
"No hard-coded user-facing strings remain" needs a boundary, so the work is complete and reviewable
rather than open-ended.

### Background & business context
- Fact: the audit counted about 14 strings; a full read of `src/UI/mango-ui/src` finds about 70,
  including validation messages, meta descriptions, `title`/`aria-label`/`placeholder` attributes
  and error fallbacks (spec.md, Problem).
- Fact: some text shown comes from the server in English: `errorMessage` bodies, order status
  values, product and category names (`CouponFormModal.tsx:30-34` already documents the
  English-only API messages).
- Goal: every word the SPA itself writes follows the language selector (`docs/frontend/i18n.md`:
  "do not hardcode strings").

### Business impact
- Users / UX: Vietnamese users stop seeing English on screen and in screen readers.
- Business process & revenue: none.
- Technical & data: about 70 new keys in both locales.
- Operations & support: none.
- Compliance & risk: none.
- Downstream: `docs/frontend/i18n.md`; e2e specs that read visible text.
- Cost of delay: the ticket's done criterion cannot be checked.

### Assumptions & constraints
- Assumption: the brand "Mango Store" / "Mango Admin" stays the same in both languages — confirm with Dang Phan.
- Constraint: English and Vietnamese are the only locales (`src/i18n.ts:8-15`).

### Available options
- **A — Visible text only:** JSX text and placeholders. Pros: smaller. Cons: leaves English in
  `title`, `aria-label`, error fallbacks and meta descriptions.
- **B — Everything the code writes that a user reads or hears:** JSX text, `title`, `aria-label`,
  `placeholder`, error fallbacks shown on screen, document titles and meta descriptions; the brand
  as one key. Out: server-provided text, number/currency/date formats, symbols and emoji, the
  `EN`/`VI` language codes, the static `index.html` title. Pros: a clear, checkable boundary.
  Cons: more keys.
- **C — B plus server text:** also translate order statuses and API error messages. Pros: fully
  Vietnamese. Cons: needs API changes or a client-side mapping of server text; another ticket.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| User experience | Medium: English left in tooltips and screen readers | High: everything the SPA writes | High |
| Development effort (lower is better) | Low | Medium: about 70 keys | High: backend work |
| Fit with this ticket | Medium: misses the done criterion | High | Low: crosses into the APIs |

Same for all: Technical feasibility (High), Risk / compliance (Low)

**Trade-off:** A is cheapest, C is most complete; B wins on fit and experience, and fit decides it
because server text is owned by the APIs, outside this frontend ticket.

### PO recommendation & rationale
**Recommend B.** It meets the done criterion with a boundary a reviewer can check by search, and
leaves server-owned text to the services that produce it. Trade-off accepted: API messages and order
statuses stay English for now.

### Risks & dependencies
- A string missed by the search — mitigation: the AC's search command over JSX text and the four
  attributes, plus a key-parity check of both locales.

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (product owner) · **Question:** Translate everything the SPA writes, but not server-provided text (B)? · **Needed by:** before Step 2 of SPA-DEBT-001
- **Until then:** the API client and error boundary work.

### Information gaps
None.

## OQ-3 — Where today's English is glued from fragments or uses the wrong key, keep the visible wording or fix it?

**Owner:** Dang Phan (product owner) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, SPA-DEBT-001 brief (pre-authorised the agent's recommendation under the user's 2026-12-06 instruction to orchestrate these tickets end to end): option B, one key per sentence and the right label; keep wording where the key exists and reads correctly.
**Traced to:** AC-12, AC-14

### Problem statement
Moving strings into the translation files forces a choice for the handful whose English is wrong
today: copy it as is, or fix it while each sentence becomes one key.

### Background & business context
- Fact: buttons are glued from two keys: `{t('common.back')} {t('products.title')}` reads "Back
  Products" (`CheckoutPage.tsx:56`, `ConfirmationPage.tsx:17`, `ProductDetailsPage.tsx:51,65`), and
  "Back Orders" and "View Orders" likewise (`OrderDetailsPage.tsx:21,28`, `ConfirmationPage.tsx:18`).
- Fact: the delete dialog reads "Are you sure you want to delete this product? **Name**?"
  (`DeleteDialog.tsx:48`); the product form labels the name field with `products.title`,
  "Products" (`ProductFormModal.tsx:98`); `Pagination` glues "Page" + n + "of" + m.
- Fact: the chat placeholder uses `common.add` and shows "Add" (`ChatPopup.tsx:196`); the brief and
  the audit name this one a bug to fix.
- Goal: sentences a translator can translate whole, and labels that say what the field is.

### Business impact
- Users / UX: a few buttons and labels read correctly in both languages.
- Business process & revenue: none.
- Technical & data: none.
- Operations & support: none.
- Compliance & risk: none.
- Downstream: e2e specs that read these texts (none do today: `tests/e2e/tests/*.ts`).
- Cost of delay: the wrong copy is translated twice.

### Assumptions & constraints
- Assumption: no published screenshots or help pages quote today's wording — confirm with Dang Phan.
- Constraint: keys that exist and read correctly keep their wording, so e2e specs that match visible
  text keep passing.

### Available options
- **A — Copy as is:** move each fragment to the files unchanged. Pros: no visible change. Cons:
  carries "Back Products" and "Products" as a name label into Vietnamese.
- **B — One key per sentence, right labels:** "Back to Products", "Back to Orders", "View Orders",
  "Page {{page}} of {{total}}", the delete question followed by the product name in bold, "Name" on
  the name field, and the chat placeholder "Type your message...". Everything else keeps its wording.
  Pros: correct copy in both languages. Cons: a few visible changes.

### Evaluation matrix
| Criterion | A | B |
|---|---|---|
| User experience | Low: broken phrases in both languages | High: readable phrases |
| Translatability | Low: word order fixed by the code | High: whole sentences |
| Change to visible text (lower is better) | Low: none | Medium: about eight strings |

Same for all: Development effort (Low), Technical feasibility (High), Risk (Low)

**Trade-off:** A wins only on keeping today's text; B wins on experience and translatability, which
decide it because fixing the copy now costs the same as copying it.

### PO recommendation & rationale
**Recommend B.** Each sentence becomes one translatable key, and the obviously wrong labels are
corrected; text that already reads well is untouched. Trade-off accepted: about eight visible strings
change.

### Risks & dependencies
- An e2e spec matching old text — mitigation: none match these strings today (searched
  `tests/e2e/tests`).

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (product owner) · **Question:** Fix the glued and mislabelled strings while moving them (B)? · **Needed by:** before Step 2 of SPA-DEBT-001
- **Until then:** every string whose key exists and reads correctly.

### Information gaps
None.

## OQ-4 — Which identity provider URL should the code fall back to when `VITE_IDENTITY_URL` is not set?

**Owner:** Dang Phan (product owner) · **Outcome:** answered · **Depends on:** none · **Status:** decided — the lead, 2026-12-06, SPA-DEBT-001 brief (pre-authorised the agent's recommendation under the user's 2026-12-06 instruction to orchestrate these tickets end to end): `https://localhost:8080`, Duende's Identity.API, the AppHost's default provider.
**Traced to:** AC-17

### Problem statement
The audit flags that the code's fallback (8080) does not match the committed `.env` (7101); one must win.

### Background & business context
- Fact: the AppHost defaults `IdentityType` to Duende (`src/Mango.AppHost/AppHost.cs:58-60`;
  `Properties/launchSettings.json` sets `"IdentityType": "Duende"`), whose launch URL is
  `https://localhost:8080`; OpenIddict's is `https://localhost:7101`.
- Fact: under the AppHost the SPA always gets `VITE_IDENTITY_URL` from the AppHost
  (`AppHost.cs:271-272`), which Vite prefers over `.env` files.

### Business impact
Only a SPA run without the AppHost and without `VITE_IDENTITY_URL` uses the fallback.

### Assumptions & constraints
None.

### Available options
Not needed: the facts settle it.

### Evaluation matrix
Not needed: the facts settle it.

### PO recommendation & rationale
**Fall back to `https://localhost:8080`.** It is the provider the stack starts by default, and the
`.env` value only ever applied to OpenIddict runs started outside the AppHost; `.env.example`
documents 7101 for those.

### Risks & dependencies
None.

### Stakeholder decision / confirmation
- **Decides:** Dang Phan (product owner) (confirms) · **Question:** Keep 8080 as the fallback?

### Information gaps
None.
