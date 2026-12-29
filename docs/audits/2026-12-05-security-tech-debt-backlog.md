# Security and Technical-Debt Backlog — 2026-12-05

**Status:** in progress. Twelve of the 25 items are fixed and four are partly done; their tickets are under `.agent/tickets/<ID>/ticket.md`. The other items are not yet filed. See [Status (updated 2026-12-11)](#status-updated-2026-12-11).

## About this backlog

### Status (updated 2026-12-11)
Checked against master at `86f0f9d`, after PRs #63–#70. Updated on 2026-12-11 for BUGHUNT-001 (PR pending; spec `specs/bughunt-review-fixes/`), which did part of SEC-CRED-001 and SEC-HARDEN-001 and resolved follow-ups 6, 10 and 14.
- **Fixed (12), struck through:** SEC-AUTH-001 (#69), SEC-XSS-001 (#57), SEC-PCI-001 (#55), SEC-SPA-001 (#56), REL-OUTBOX-001 (#52), REL-SAGA-001 (#53, #59, #66), DATA-CONC-001 (#54, #62), BUG-COUPON-001 (#68), SEC-AUTH-002 (#69), SEC-DEPS-003 (#44, #61, #65), SEC-CHAT-001 (#67) and REL-SAGA-002 (#70). Each section opens with a **Fixed** note: PR, spec and what remains.
- **Partly done (4):** TEST-INT-001 (#52), REFACTOR-CONFIG-001 (#52), SEC-CRED-001 (BUGHUNT-001, PR pending) and SEC-HARDEN-001 (BUGHUNT-001, PR pending). Each section opens with a **Partly done** line.
- **Open (9):** the rest.
- **Operator steps still to do** (not code): SEC-AUTH-001's steps 6 and 7. Restart both identity providers so Duende generates a fresh signing key, and review the Admin accounts in both identity databases.
- Follow-ups recorded by the merged tickets are collected in [Follow-ups found while fixing](#follow-ups-found-while-fixing-2026-12-05).
- Ticket bodies are unchanged, as the record of the audit.

### Scope
The whole repository on master as of `3a19370`. That covers `src/Services/*`, `src/Shared/*`, `src/EventBus*`, the Gateway, the AppHost, `src/UI/mango-ui`, `src/UI/Mango.Web`, `tests/`, the CI workflows and the dependencies.

### Method
The audit was read-only and changed no files.
- Three review passes: backend security, backend tech debt, and frontend/CI/dependencies.
- Commands run:
  - a full `dotnet build`: 0 errors, 108 warnings
  - `dotnet list package --vulnerable` and `--deprecated`
  - `pnpm audit`
  - `pnpm lint`
- The P0/P1 evidence was re-checked by hand against the code.

### Before you start a ticket
Line numbers move. Re-confirm the evidence before you begin.

Two findings are marked **(suspected)**. They come from reading the code and were not reproduced at runtime.

### Legend
| Field | Values |
|---|---|
| Priority | **P0** = exploitable today, do first · **P1** = data loss, broken checkouts or missing guard rails · **P2** = hardening and larger decisions · **P3** = cleanup |
| Severity | Critical / High / Medium / Low |
| Effort | **S** ≤ 1 day · **M** 2–4 days · **L** 1–2 weeks. These are estimates. |

---

## ~~Do this right now (before any ticket)~~

> **Done (2026-12-06).** SEC-AUTH-001 reached master inside #69 (squash `86f0f9d`). Master tracks no `tempkey.jwk` or `keys/is-signing-key-*.json`, and `.gitignore` covers both. The key rotation (restarting both identity providers) and the Admin-account review are still open; see SEC-AUTH-001 below.

1. ~~**Do not run `git add .`** A newly generated signing key, `src/Services/Identity.API/keys/is-signing-key-E328….json`, is untracked and not ignored. One broad `git add` would commit it. SEC-AUTH-001 below fixes `.gitignore`.~~
2. ~~**Merge the finished branch `fix/SEC-AUTH-001-service-auth`** (ticket SEC-AUTH-001 below). It closes three of the most serious problems on master.~~

---

## Summary

| # | ID | Kind | Priority | Severity | Effort | Title |
|---|---|---|---|---|---|---|
| 0 | ~~SEC-AUTH-001~~ *(exists)* | security | P0 | Critical | S | ~~Rebase and merge the service-auth branch~~ ✅ #69 |
| 1 | ~~SEC-XSS-001~~ | security | P0 | Critical | S | ~~Stop rendering product descriptions as raw HTML; add security headers~~ ✅ #57 |
| 2 | ~~SEC-PCI-001~~ | security | P0 | High | L | ~~Stop storing card number and CVV~~ ✅ #55 |
| 3 | SEC-CRED-001 | security | P0 | High | M | Remove default admin password, add lockout and rate limits, move secrets out of git · partly done (BUGHUNT-001, PR pending) |
| 4 | ~~SEC-SPA-001~~ | security | P0 | High | M | ~~Harden SPA token storage and logout~~ ✅ #56 |
| 5 | ~~REL-OUTBOX-001~~ | bug | P1 | High | L | ~~Publish events only after commit (transactional outbox)~~ ✅ #52 |
| 6 | ~~REL-SAGA-001~~ | bug | P1 | High | M | ~~Make the checkout saga and payments idempotent~~ ✅ #53, #59, #66 |
| 7 | ~~DATA-CONC-001~~ | bug | P1 | High | S | ~~Add concurrency control on stock and indexes on user columns~~ ✅ #54 |
| 8 | ~~BUG-COUPON-001~~ | bug | P1 | Medium | M | ~~Zero-total checkouts strand stock; add coupon limits~~ ✅ #68 |
| 9 | ~~SEC-AUTH-002~~ | security | P1 | Medium | M | ~~Validate token audience, scope Orders, give services their own identity~~ ✅ #69 |
| 10 | CI-SEC-001 | chore | P1 | High | M | Secret scanning, Dependabot, CodeQL, SHA-pinned actions |
| 11 | CI-GATE-001 | chore | P1 | Medium | S | Add lint, format, audit and e2e gates to CI |
| 12 | ~~SEC-DEPS-003~~ | security | P1 | Medium | M | ~~Dependency updates since SEC-DEPS-002~~ ✅ #44, #61, #65 |
| 13 | ~~SEC-CHAT-001~~ | security | P2 | Medium | M | ~~Chat rate limiting, cost limits and guard fail-open~~ ✅ #67 |
| 14 | ~~REL-SAGA-002~~ | bug | P2 | Medium | M | ~~Saga compensation, timeouts and consumer health~~ ✅ #70 |
| 15 | SEC-HARDEN-001 | security | P2 | Low | S | Smaller hardening items · partly done (BUGHUNT-001, PR pending) |
| 16 | TEST-INT-001 | chore | P2 | Medium | L | Integration-test harness and missing test projects · partly done (#52) |
| 17 | REFACTOR-IDP-001 | refactor | P2 | Medium | L | Keep one identity provider *(needs a decision)* |
| 18 | REFACTOR-WEB-001 | refactor | P2 | Medium | M | Retire the legacy Mango.Web MVC frontend *(needs a decision)* |
| 19 | CHORE-CLEANUP-001 | chore | P3 | Low | S | Remove dead code and vendored libraries |
| 20 | REFACTOR-VSA-001 | refactor | P3 | Low | M | Bring services back in line with the project rules |
| 21 | REFACTOR-CONFIG-001 | refactor | P3 | Low | M | Validate config at startup; pass CancellationToken through · partly done (#52) |
| 22 | SPA-DEBT-001 | refactor | P3 | Low | M | SPA code-quality fixes |
| 23 | CHORE-BUILD-001 | chore | P3 | Low | S | Reproducible builds |
| 24 | CHORE-TICKETS-001 | chore | P3 | Low | S | Ticket and docs housekeeping |

---

## P0 — exploitable today

### 0. ~~SEC-AUTH-001 *(existing ticket)* — Rebase and merge the service-auth branch~~

> **Fixed** in #69 (squash `86f0f9d`), 2026-12-06. SEC-AUTH-002's branch was cut from `fix/SEC-AUTH-001-service-auth` with master merged in, so its PR carried SEC-AUTH-001's seven commits; the old branch itself was never merged. Master tracks no signing key, and `.gitignore` covers `**/tempkey.jwk` and `src/Services/Identity.API/keys/`. Both register pages always assign Customer. Product writes, CDC snapshots and settings need Admin, product GETs stay anonymous, and coupon lookup needs the `mango` scope. Remaining (operator steps 6 and 7, not code): restart both identity providers so Duende generates a fresh signing key, and review the Admin accounts in `identitydb` and `openidentitydb`. Both are open in `.agent/tickets/SEC-AUTH-002/ticket.md`.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P0 | Critical | S | — |

**Description**

#### What the branch does
`fix/SEC-AUTH-001-service-auth` has 7 commits and is pushed to origin. Its ticket says `completed` (2026-11-13), but it was **never merged**. Master is 4 commits ahead of it.

#### What is still broken on master

1. **The private signing key is in git.**
   - `src/Services/Identity.API/tempkey.jwk` contains a full RSA private key (the `D`, `P` and `Q` fields).
   - `AddDeveloperSigningCredential()` loads that file on every start (`Identity.API/Extensions/IdentityServerExtensions.cs:49`).
   - So anyone with the repository can sign their own tokens for any user, and ShoppingCart, Orders and ChatAgent accept them.

2. **Anyone can register as Admin.**
   - Duende (`Identity.API/MainModule/Account/AccountController.cs:267-278`) creates and assigns whatever `RoleName` is posted.
   - OpenIddict (`OpenIdentity.App/Controllers/AccountController.cs` ~84-90) assigns any role that exists, Admin included.
   - The Admin role opens:
     - the checkout-health dashboard;
     - the Mango.Web product admin pages;
     - the OpenIddict management API, `/api/clients|resources|roles` (`OpenIdentity.App/Extensions/WebApplicationExtensions.cs:39-43`). Through it an attacker can register their own OIDC clients, which means taking over the identity provider.

3. **Products.API has no authentication.**
   - `POST`, `PUT` and `DELETE /api/products` (`Products.API/Routes/ProductEndpoints.cs:31,37,43`) and `POST /api/products/cdc-snapshots` (`CdcEndpoints.cs:26`) are open.
   - The gateway forwards `/api/products/{**catch-all}`.
   - An anonymous PUT can set a price to 0.01. CDC copies that price into the cart (`ShoppingCart.API/IntegrationHandlers/ProductCdcEventHandler.cs:74`), and checkout charges it.

**What we do**
1. Rebase the branch onto master and resolve conflicts.
2. Run `dotnet build`, `dotnet test`, `pnpm --dir src/UI/mango-ui lint && build`, and the e2e smoke test.
3. Confirm `.gitignore` covers `src/Services/Identity.API/keys/` and `*.jwk`. Run `git check-ignore` on the untracked local key.
4. On **both** identity providers, confirm the register page no longer accepts a role and always assigns Customer.
5. Confirm product writes and CDC snapshots return 401/403 without Admin, product GETs stay anonymous, and coupon lookup requires the `mango` scope.
6. Open the PR and merge it. Restart the identity provider so a fresh key is generated. That is the rotation: the old key leaves the JWKS, so tokens signed with it are rejected, and rewriting git history is not needed.
7. **Look for accounts that already escalated.** List every user in the Admin role in both identity databases and remove any you don't recognise.

**Done when**
- The branch is merged to master.
- `git ls-files | grep -E 'jwk|is-signing-key'` returns nothing.
- Every test passes.
- The Admin role holds only known accounts.

---

### 1. ~~SEC-XSS-001 — Stop rendering product descriptions as raw HTML; add security headers~~

> **Fixed** in #57 (squash `4fc3024`), 2026-12-05. Spec: `specs/product-description-xss/` (added in #58). All four sinks are gone: descriptions render as text, and the admin form strips tags with an inert `DOMParser`. The Products validators reject markup, ESLint bans `dangerouslySetInnerHTML`, and `nginx.conf` sends CSP, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy` and `X-Frame-Options`. Deviations: the CSP enforces only `script-src`, `object-src`, `base-uri` and `frame-ancestors` (`connect-src` needs per-deployment URLs), and `frame-ancestors` is `'self'`, not `'none'`, because silent renew uses a same-origin iframe. Remaining: step 7 (scan live `products.description` rows) was not run, as there was no database; spec AC-3, AC-4 and AC-7 await a manual check; a stricter CSP and the Mango.Web `&amp;` bug are in the follow-ups.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P0 | Critical (High once SEC-AUTH-001 is merged) | S | — |

**Description**

Product descriptions are inserted into pages as HTML in four places, so a description containing `<img src=x onerror=…>` runs JavaScript for every visitor. The SPA keeps its tokens in localStorage, so that script can steal them.

Today anyone can edit a product, because of the Products auth gap above. Even after SEC-AUTH-001, one compromised admin account, or a bad CDC row, becomes stored XSS against every customer.

**Evidence**
- `src/UI/mango-ui/src/components/ProductCard/ProductCard.tsx:30`: `dangerouslySetInnerHTML={{ __html: product.description }}`
- `src/UI/mango-ui/src/pages/ProductDetailsPage/ProductDetailsPage.tsx:94`: the same.
- `src/UI/mango-ui/src/pages/AdminProductsPage/ProductFormHelpers.ts:25`: `div.innerHTML = html` on a detached element. `onerror` handlers still fire there.
- `src/UI/Mango.Web/Views/Cart/Index.cshtml:48`: `@Html.Raw(cartObj.Product.Description…)`
- `src/UI/mango-ui/nginx.conf` sets no `add_header` at all, and `index.html` has no CSP.
- `src/UI/mango-ui/src/auth/authConfig.ts:13`: tokens go into `window.localStorage`.

**What we do**
1. Decide the format: plain text, or a small allow-list of rich text such as bold, italic and lists.
2. If rich text: add `dompurify` with pnpm and one `SafeHtml` component with a strict allow-list. Use it in `ProductCard` and `ProductDetailsPage`. If plain text: render `{product.description}`.
3. In `ProductFormHelpers.ts`, replace `innerHTML` with `new DOMParser().parseFromString(...)`, which does not run handlers, or sanitize first.
4. In Mango.Web, replace `Html.Raw` with encoded output, or sanitize on the server.
5. Defence in depth: sanitize or reject dangerous HTML on write in Products.API (`CreateProduct` / `UpdateProduct` validators).
6. In `nginx.conf`, add these headers:
   - `Content-Security-Policy`, with `script-src 'self'` and `connect-src` set to the API and identity URLs;
   - `X-Content-Type-Options: nosniff`;
   - `Referrer-Policy: strict-origin-when-cross-origin`;
   - `frame-ancestors 'none'`;
   - `Permissions-Policy`.
7. Clean up existing data: search `products.description` for `<script`, `on*=` and `javascript:`.

**Done when**
- A description of `<img src=x onerror=alert(1)>` is harmless in the SPA list, details page and admin form, and in the Mango.Web cart.
- The new headers appear on SPA responses.
- Lint and build pass.

---

### 2. ~~SEC-PCI-001 — Stop storing card number and CVV~~

> **Fixed** in #55 (squash `86567e7`), 2026-12-05. Spec: `specs/checkout-card-data/`. The card stops at ShoppingCart's checkout handler; events, the saga context, Orders and the outbox carry only `PaymentToken` and `CardLast4`, and the pipeline behaviours log the command type name, not the body. Four data migrations scrub stored card data: the Orders columns, the saga `context_data` and both outbox tables. Remaining: purging dead-letter messages from before the change was deliberately left as a manual operator step (`docs/CHECKOUT_SAGA.md`, "Operator clean-up"); the token is simulated in ShoppingCart.API, not issued by a real provider; spec AC-11 and AC-12 (Mango.Web checkout) await a manual check.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P0 | High | L | Best done together with REL-SAGA-001 |

**Description**

The checkout event `CartCheckedOutEvent` carries the full card number and CVV, and they are stored unencrypted in several places with no expiry.

PCI DSS forbids keeping the CVV after authorisation and requires the card number to be unreadable at rest. Even in a demo, people type real card numbers.

SEC-LOG-001 stopped card data reaching logs and traces. It explicitly left the stored copies out of scope, and no ticket picked them up.

**Evidence**
- **Orders:** `Orders.API/Features/Orders/CreateOrder.cs:48,50`: `CardNumber = @event.CardNumber`, `CVV = @event.CVV`, stored in the order header.
- **Saga:** `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs:33`: `ContextData = SerializeContext(@event)` stores the whole event, card included, for every checkout.
- **Dead-letter queue:** `EventBus.RabbitMQ/RabbitMQEventBus.cs:309-311`. The code's own comment says a failed message "card data included, is still stored in full in the durable dead-letter queue".
- **Debug logs:** `Mango.Infrastructure/Behaviors/TxBehavior.cs:35` and `Orders.API/Behaviours/TransactionBehavior.cs:38` serialise the whole command, `JsonSerializer.Serialize(request)`, at Debug level.

**What we do**
1. **Design (agree before coding):**
   - The browser sends the card **only** to a tokenisation step and gets back a token. That step can be a fake tokeniser in Payments.API, or a real provider in test mode.
   - Everything after that carries only the token, the last four digits and the card brand.
2. Change `CartCheckedOutEvent`: remove the card number, CVV and expiry fields, and add `PaymentToken` and `CardLast4`. Update every consumer: Orders, the Orchestrator and Payments.
3. **Orders:** a migration drops the CVV column, replaces the card number with `CardLast4`, and purges existing values.
4. **Saga:** store only the fields the saga needs in `ContextData`, and purge card fields from existing rows.
5. **Logs:** stop serialising the request body in both transaction behaviours; log the type and ID only.
6. Purge the existing dead-letter queue messages.
7. **Tests:**
   - a contract test that the checkout event has no card number or CVV property;
   - a test that the logs contain no request body.

**Done when**
- No database schema, event contract or log line contains a card number or CVV.
- Checkout works end to end.
- Existing data has been purged.

---

### 3. SEC-CRED-001 — Remove default admin password, add lockout and rate limits, move secrets out of git

> **Partly done** in BUGHUNT-001 (PR pending), 2026-12-11. Spec: `specs/bughunt-review-fixes/`. Steps 1–3 are done, apart from the token endpoint. The seed passwords are only in each provider's `appsettings.Development.json`, and a seeder skips an account that has none and logs a warning naming the key. Both providers lock an account for 15 minutes after 5 failed passwords and say so on the login page. The Login and Register POSTs are rate-limited per client IP (10 a minute, then `429`). OpenIdentity.App's tests cover the lockout settings and the `429`. **Remaining:** the token endpoint is not rate-limited (step 3); step 4, moving the client secrets out of git and changing them, which needs an operator; step 5, the gitleaks rules (with CI-SEC-001). The development seed passwords are still tracked, in the Development files only.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P0 | High | M | — |

**Description**

#### Default passwords
Both identity providers seed an Admin account with a known password from the **base** `appsettings.json`, not the Development file. The seed runs in every environment.

#### No protection against guessing
Login never locks an account and has no rate limit, so the default password, or any weak one, can be brute-forced.

#### Committed client secrets
Client secrets are committed too, including a client-credentials client that can mint `mango`-scope service tokens.

**Evidence**
- **Seeded passwords:**
  - `Identity.API/appsettings.json:14` (Admin seed password) and `:24` (Customer seed password).
  - `OpenIdentity.App/appsettings.json:17,27`: the same two passwords.
- **No lockout:**
  - `Identity.API/MainModule/Account/AccountController.cs:125`: `PasswordSignInAsync(..., lockoutOnFailure: false)`.
  - `OpenIdentity.App/Controllers/AccountController.cs:29`: the same.
- **No limiter:** no rate limiter on login, register or the token endpoint.
- **Committed client secrets:**
  - `Identity.API/sd.json:55,71`: client secret values.
  - `OpenIdentity.App/appsettings.json:38`: a client secret value.
  - `OpenIdentity.App/appsettings.json:48`: the secret of a client-credentials client with the `mango` scope.
  - `UI/Mango.Web/appsettings.json:19`: `ClientSecret`.

**What we do**
1. Move the seed passwords to `appsettings.Development.json` or user-secrets. Outside Development, seed only when the password comes from an environment variable or secret; otherwise skip seeding with a clear warning.
2. Set `lockoutOnFailure: true` in both login actions and configure `IdentityOptions.Lockout`, for example 5 failures for 15 minutes.
3. Add an ASP.NET Core rate limiter, partitioned per IP, to login, register and the token endpoint.
4. Move every client secret into AppHost secret parameters (`AddParameter(..., secret: true)`) or user-secrets, and pass them as environment variables. **Change the values**, because the old ones are public.
5. Add gitleaks rules for these keys (see CI-SEC-001).

**Done when**
- Tracked config holds no real password or secret, only clearly fake development placeholders.
- A test shows the account locks after the 5th wrong password.
- The login rate limit returns 429.

---

### 4. ~~SEC-SPA-001 — Harden SPA token storage and logout~~

> **Fixed** in #56 (squash `17d9973`), 2026-12-05. Spec: `specs/spa-token-storage/` (added in #58). Tokens and sign-in state live in `sessionStorage`, and old `oidc.*` keys are removed from `localStorage`. Sign-out revokes the refresh token, then the access token, and signs out the other tabs. A failed silent renew removes the stored user, and both route guards treat an expired user as signed out. OpenIddict now exposes `/connect/revoke` and grants `mango-spa` the permission; Duende's revocation endpoint is on by default. `offline_access` was kept. Remaining: the manual checks (spec AC-3 to AC-13, and "a refresh token copied before sign-out is refused") have not been run; Duende refresh-token rotation and the OpenIddict refresh lifetime are in the follow-ups.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P0 | High | M | Pairs with SEC-XSS-001 |

**Description**

#### Where tokens live
The SPA asks for a long-lived refresh token (`offline_access`) and keeps all its tokens in localStorage. Any script on the page can read them, including through the XSS above, and they outlive the browser tab.

#### Logout
Logout does not revoke the refresh token, so a stolen token keeps working after the user logs out.

#### Renewal and expiry
A failed silent renew clears React state but leaves the stored user, so stale tokens come back after a page reload. The route guard also never checks whether the token has expired.

**Evidence**
- `src/UI/mango-ui/src/auth/authConfig.ts:12`: `scope: 'openid profile email mango offline_access'`.
- `src/UI/mango-ui/src/auth/authConfig.ts:13`: `new WebStorageStateStore({ store: window.localStorage })`.
- `src/UI/mango-ui/src/auth/AuthContext.tsx:68-71`: `logout` does not revoke anything.
- `src/UI/mango-ui/src/auth/AuthContext.tsx:56-59`: the `addSilentRenewError` handler is anonymous and never removed, and it does not call `removeUser()`.
- `OpenIdentity.App/Data/DbInitializer.cs` (the `mango-spa` client, ~216-225) has no Revocation endpoint permission.
- `ProtectedRoute` does not check `user.expired`.

**What we do**
1. Store tokens in `sessionStorage`, or in memory with `InMemoryWebStorage`. A full backend-for-frontend is the longer-term option.
2. Decide whether `offline_access` is needed. If it is, turn on refresh-token rotation with a short lifetime in OpenIddict.
3. In the oidc-client-ts config, set `revokeTokensOnSignout: true`, and give the `mango-spa` client the `Permissions.Endpoints.Revocation` permission.
4. On a silent-renew error, call `userManager.removeUser()`. Register a named handler and remove it in the effect cleanup.
5. In `ProtectedRoute`, treat `user.expired` as signed out.

**Done when**
- After logout, the old refresh token is rejected by the token endpoint.
- Closing the tab leaves no tokens in storage.
- Lint and build pass.

---

## P1 — data loss, broken checkouts, missing guard rails

### 5. ~~REL-OUTBOX-001 — Publish events only after commit (transactional outbox)~~

> **Fixed** in #52 (squash `3f28b2b`), 2026-12-05. No spec; see `.agent/tickets/REL-OUTBOX-001/ticket.md`. A shared outbox in `Mango.Infrastructure`, written in the handler's own save, and a relay `BackgroundService` with retry, capped backoff and pruning, used by ShoppingCart, Products, Orders (its event log migrated in place) and the orchestrator. RabbitMQ publishes wait for publisher confirms, and the Polly retry now actually retries. Deliberate changes: the `TransactionId` index was dropped because nothing queries it, and step 6 (fold Orders' `TransactionBehavior` into `TxBehavior`) moved to REFACTOR-VSA-001. The integration tests in "Done when" were replaced by unit tests plus a manual run on a scratch Postgres; the Postgres-backed tests moved to TEST-INT-001. Remaining: Payments.API still publishes directly (it has no database, so not inside a transaction) and does not de-duplicate (follow-up 1). Both resolved by #66 (REL-PAY-001), 2026-12-05: Payments now has a database and an outbox. This ticket asked to merge with or after REL-SAGA-001; it merged first (see Suggested order).

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| bug | P1 | High | L | TEST-INT-001 for real tests |

**Description**

Several handlers publish to RabbitMQ before their database transaction commits, or with no retry.

- **If the save fails after the publish,** other services act on something that never happened. For example, the saga starts for a cart that was never cleared.
- **If the publish fails after the save,** the event is lost and the saga waits forever.
- **Orders** has the start of an outbox (an integration-event log), but no relay, retry or state.

**Evidence**
- `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:105`: `await eventBus.PublishAsync(checkedOutEvent)` runs **before** `Remove(cartHeader)` and `SaveChangesAsync` at `:108-110`. The TODO at `:76` is out of date.
- `Mango.Infrastructure/Behaviors/TxBehavior.cs:49-52` runs the handler and then `CommitAsync`. But the handlers publish themselves inside it: `Products.API/Features/Products/ReserveProductStock.cs:57,74,91` and `Payments.API/Features/ProcessPayment.cs:48,54`. A rollback can leave a published event behind.
- `Orders.API/Services/IntegrationEventService.cs` (~38-60) publishes inline after commit (`Behaviours/TransactionBehavior.cs:68`). It has no Pending/Published/Failed state, no background relay, no pruning, and no index on `TransactionId`.
- `RabbitMQEventBus` does not use publisher confirms.

**What we do**
1. Make one shared outbox in `Mango.Infrastructure`, based on Orders' `IntegrationEventLog`: a table with a state column, written in the same transaction as the business change.
2. Add a relay `BackgroundService` that publishes pending rows with retry and backoff, marks them Published or Failed, and prunes old rows. Alternative: stream the outbox table through the Debezium CDC that is already running.
3. Change the handlers to add to the outbox instead of calling `IEventBus.PublishAsync` directly.
4. Turn on RabbitMQ publisher confirms.
5. Add an index on `(State, CreatedAt)` and on `TransactionId`.
6. Merge Orders' own `TransactionBehavior` into the shared one (see REFACTOR-VSA-001).

**Done when**
- No handler publishes directly inside a transaction.
- Integration tests prove both cases:
  - a failed save → no event;
  - a failed publish → retried and delivered.

---

### 6. ~~REL-SAGA-001 — Make the checkout saga and payments idempotent~~

> **Fixed:** the saga in #53 (squash `bb6706f`) and #59 (`eba5489`), and Payments in #66 (`0f88db7`, ticket REL-PAY-001), all 2026-12-05. Specs: `specs/saga-idempotency/`, `specs/payment-idempotency/`. A saga start is de-duplicated by `SourceEventId` and a partial unique index on `cart_id`; every step checks the expected state, with an `xmin` concurrency token; command ids are deterministic per saga and step; the `throw-fake-exception` hook is gone; the duplicate-delivery tests for the orchestrator pass. Payments.API now has its own database, `paymentdb`, with one `payments` row per `CorrelationId` and per `OrderId` (unique indexes). The row is claimed before the simulated charge, so a redelivered or re-published `CreatePaymentCommand` gets the recorded result back without a second charge, and the result goes out through the outbox. Remaining: the Postgres-backed race tests for the saga and the payment claim belong to TEST-INT-001; saga-idempotency AC-14 (orchestrator log on a running AppHost) awaits a manual check.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| bug | P1 | High | M | — |

**Description**

#### Duplicate orders and charges
RabbitMQ can deliver a message twice, and a user can double-submit checkout. Each `CartCheckedOutEvent` creates a **new** saga, so a duplicate delivery means a duplicate order and a duplicate charge.

#### Unsafe state changes
The saga never checks its current state before acting. Republished commands get new IDs, which defeats the de-duplication downstream, so a redelivered `PaymentFailedEvent` can release stock twice.

#### A test hook in production
A test hook in production code dead-letters any message containing the text `throw-fake-exception`. A user can type that text into a checkout field.

**Evidence**
- `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs:29`: `Id = Guid.NewGuid()` for every incoming checkout event, with no state guards on later transitions.
- `EventBus/Events/IntegrationEvent.cs`: a new `Id` on every publish. Products de-duplicates on that ID (`ReleaseProductStockCommandHandler`), so republished commands slip through.
- Payments has no duplicate check per order or correlation ID.
- `EventBus.RabbitMQ/RabbitMQEventBus.cs:315`: `if (message.Contains("throw-fake-exception", ...)) throw ...`.

**What we do**
1. Key the saga on the checkout's own ID (the event ID or the cart ID) with a unique constraint, and ignore a duplicate start.
2. Guard every transition: act only if the saga is in the expected state; otherwise log it and acknowledge the message.
3. Build command message IDs deterministically from `CorrelationId` + step name, so downstream de-duplication works.
4. **Payments:** add a unique constraint on `CorrelationId`/`OrderId`. A repeat returns the earlier result and never charges again.
5. Delete the `throw-fake-exception` hook. If fault injection is still wanted, make it a test-only decorator.
6. Tests: deliver each saga event twice → one order, one charge, one stock release.

**Done when**
- The duplicate-delivery tests pass.
- The hook is gone.

---

### 7. ~~DATA-CONC-001 — Add concurrency control on stock and indexes on user columns~~

> **Fixed** in #54 (squash `cf97aba`), 2026-12-05, plus #62 (`2de1441`), which made an Orders model test independent of test order on CI. Spec: `specs/stock-concurrency/`. `Product` has an `xmin` concurrency token; a reservation retries a conflict on fresh stock, then publishes a reservation failure; a release is an atomic increment. Duplicate carts are merged before the unique index `ix_cart_headers_user_id`, and `ix_order_headers_user_id` is added. The saga-state token came with REL-SAGA-001. The race test passed against a throwaway Postgres (results cited in the spec) but is not committed; committing it moved to TEST-INT-001. Remaining: spec AC-17 (the SPA's stale-form message) and the index-use check await a manual run; follow-ups 2–5 come from this ticket.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| bug | P1 | High | S | TEST-INT-001 for the race test |

**Description**

#### Stock
No business entity has optimistic concurrency. Stock reservation reads, changes and saves the stock count, so two checkouts at the same moment can both take the last item: overselling.

#### User columns
The cart's and order's `user_id` columns have no index, and the cart has no unique constraint per user. That makes queries slower and allows duplicate carts under concurrent requests.

**Evidence**
- The only concurrency tokens in the repo are ASP.NET Identity's own tables (in the identity migrations).
- `Products.API/Features/Products/ReserveProductStock.cs` (~84-90) does a read-modify-write of stock with no concurrency token.
- The ShoppingCart and Orders `Init` migrations have no index on `cart_headers.user_id` or `order_headers.user_id`. Seven handlers query by user.

**What we do**
1. Add an `xmin`-based concurrency token (Npgsql) to `Product` and to the saga state. Handle `DbUpdateConcurrencyException` by retrying, or by publishing a reservation failure. Alternative: an atomic `ExecuteUpdateAsync` with `WHERE stock >= qty`.
2. Remove existing duplicate carts, then add a **unique** index on `cart_headers(user_id)` and an index on `order_headers(user_id)`.
3. Test: parallel reservations of the last item → exactly one succeeds. This needs real Postgres; EF InMemory does not enforce it.

**Done when**
- The migrations are applied.
- The race test passes against Postgres.

---

### 8. ~~BUG-COUPON-001 — Zero-total checkouts strand stock; add coupon limits~~

> **Fixed** in #68 (squash `59c2c52`), 2026-12-06. Spec: `specs/coupon-limits/`. Checkout refuses a subtotal or total of zero or less, and a coupon whose discount covers the subtotal, before anything is published. Saga steps decline instead of dead-lettering: Payments.API answers no token, a total of zero or less or an empty order id with `PaymentFailedEvent`; Products.API answers no items or a quantity of zero or less with `StockReservationFailedEvent`, and sums a repeated product id. Coupons have an optional minimum order, expiry, total use limit and per-customer limit. Checkout counts a use through Coupons.API's `POST /api/coupon-redemptions`, and a cancelled order gives it back. Remaining: any shopper token that reaches Coupons.API's own port can use up a coupon's `MaxUses` (accepted risk, follow-up 19); uses counted for a checkout that never produced an order are not reclaimed (follow-up 20); the seeded codes `10OFF`–`40OFF` should be deactivated in any real deployment.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| bug | P1 | Medium | M | REL-SAGA-002 for a timeout safety net |

**Description**

1. A coupon can bring the order total to **0**.
2. Payments then fails validation (the total must be > 0).
3. The message goes to the dead-letter queue and no `PaymentFailedEvent` is sent.
4. The saga stays at "stock reserved" forever, so the stock is never released.

Repeating this drains a product's stock. Coupons also have no expiry, no use limit and no minimum order.

**Evidence**
- `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:63`: `var orderTotal = Math.Max(0m, subtotal - discountTotal);`
- `Payments.API/Features/ProcessPayment.cs:25`: `RuleFor(x => x.OrderTotal).GreaterThan(0);`. A validation failure throws, and only the success and decline paths publish (`:48`, `:54`).
- The seeded coupon codes follow a guessable pattern.

**What we do**
1. At checkout, reject an order whose discount ≥ subtotal, or enforce a minimum order amount per coupon.
2. Change Payments so that a business-invalid command publishes `PaymentFailedEvent` instead of throwing into the dead-letter queue. This applies generally to every saga-step handler.
3. In Coupons.API, add an expiry date, a maximum number of uses and per-user use tracking, with a migration and validators.
4. Tests:
   - a 100% coupon is rejected at checkout;
   - an invalid payment command leads to compensation (stock released).

**Done when**
- No checkout path can leave reserved stock behind.
- The coupon limits are enforced.

---

### 9. ~~SEC-AUTH-002 — Validate token audience, scope Orders, give services their own identity~~

> **Fixed** in #69 (squash `86f0f9d`), 2026-12-06, which also carried SEC-AUTH-001. Spec: `specs/token-audience/`. Every API validates its own audience through the shared `AddMangoJwtAuthentication()`, and both identity providers put the API audiences in tokens that carry the `mango` scope. The Orders routes require `ApiScope`. Service-to-service calls keep forwarding the user's token (spec OQ-2); client credentials or token exchange waits for REFACTOR-IDP-001 (follow-up 19). Remaining: spec AC-11 (ChatAgent → ShoppingCart/Coupons with a reachable model) awaits a manual check; follow-ups 21 and 22 come from this ticket.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P1 | Medium | M | SEC-AUTH-001 (its shared `AddMangoJwtAuthentication()`) |

**Description**

#### No audience check
Every API skips the audience check, so a token issued for any one API, or for any client, is accepted by all of them.

#### Orders
Orders accepts any logged-in token without checking the `mango` scope.

#### Unfiled follow-ups
These follow-ups were listed as "out of scope" in the SEC-AUTH-001 ticket and never filed:
- audience validation;
- a service identity for service-to-service calls;
- the Orders policy.

**Evidence**
- `ValidateAudience = false` in `Extensions/IServiceCollectionExtensions.cs` of ChatAgent.App, Mango.Orchestrators, Orders.API and ShoppingCart.API.
- `Orders.API/Routes/OrderEndpoints.cs:32,49`: a bare `.RequireAuthorization()`.
- `OpenIdentity.App/appsettings.json:48`: a committed client-credentials secret with the `mango` scope. Its removal is in SEC-CRED-001.

**What we do**
1. Define an API resource (audience) per service in the identity provider you keep (see REFACTOR-IDP-001), and include `aud` in tokens.
2. In the shared JWT extension, set `ValidateAudience = true` with the service's own audience, and move all services onto it.
3. Put the `ApiScope` policy on the Orders routes.
4. **Service-to-service calls** (ShoppingCart → Coupons, ChatAgent → Products/Cart/Coupons): decide between keeping user-token forwarding and using client credentials or token exchange with narrow scopes.
5. Tests: a token for another audience gets 401, and a token without the scope gets 403 on Orders.

**Done when**
- Every API rejects tokens with the wrong audience.
- The tests pass.

---

### 10. CI-SEC-001 — Secret scanning, Dependabot, CodeQL, SHA-pinned actions

> **Open.** Nothing from this ticket has landed; the Trivy PR #37 (step 5) was closed without merging. The evidence below missed two things already in place: GitGuardian checks pull requests (seen on #38, #46 and #57), and Dependabot security updates are enabled in the repository settings (they opened #38, #44 and #61). Neither covers the steps below: there is still no `.github/dependabot.yml` for version updates, no CodeQL workflow and no SHA pinning, and `gitleaks.toml` is unchanged.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| chore | P1 | High | M | — |

**Description**

The secret scanner did not stop the signing key from being committed, and **(suspected)** it would not catch it now. There is also no automated dependency updating, no code scanning, and GitHub Actions are pinned by mutable tags.

**Evidence**
- `gitleaks.toml` is an unmodified copy of the default config (~3,200 lines, "auto-generated, do not edit"), so it drifts from upstream.
  - Its `private-key` rule needs a PEM `-----BEGIN` header, and the JWK `"D":` field matches no rule. **(suspected; gitleaks was not run locally)**
- There is no `.github/dependabot.yml` and no CodeQL workflow.
- Actions are pinned by tag, not SHA:
  - `.github/workflows/build.yml:22,25,32,56,61,66,86`;
  - `gitleaks.yml:32,49,72`.
  - This includes the third-party `gitleaks/gitleaks-action@v2` and `pnpm/action-setup@v4`.
- Workflow permissions themselves are fine: `contents: read` at the top level, and no `pull_request_target`.

**What we do**
1. **gitleaks:** replace the copied file with `[extend] useDefault = true` plus custom rules:
   - a JWK private key (a `"D"` field next to `"Kty"`);
   - the paths `**/keys/is-signing-key-*.json` and `**/*.jwk`;
   - non-placeholder `ClientSecret` / `Password` values in `appsettings*.json`.

   Prove the rules work by running gitleaks over history: it must flag `tempkey.jwk`.
2. Add `.github/dependabot.yml` for `nuget` (root), `npm` (`src/UI/mango-ui`), `github-actions` and `docker`, with weekly runs and minor/patch updates grouped.
3. Add a CodeQL workflow for `csharp` and `javascript-typescript`.
4. Pin every action to a commit SHA with a version comment; Dependabot keeps them current.
5. Optional: Trivy scanning of the Dockerfiles and images.

**Done when**
- gitleaks flags the old key in history.
- Dependabot and CodeQL run on PRs.
- All actions are SHA-pinned.

---

### 11. CI-GATE-001 — Add lint, format, audit and e2e gates to CI

> **Partly done** (2026-12-29). Since #91, CI runs the SPA lint, `dotnet format` and the `tests/e2e` type-check on every PR, and `tests/Mango.Architecture.Tests` enforces the backend guardrails. CI-GATE-002 adds the dependency-audit gate (step 3): a high or critical advisory in a NuGet package, or in a production package of the SPA, fails CI. Still open: the nightly e2e run (step 4).

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| chore | P1 | Medium | S | — |

**Description**

CI builds and runs `dotnet test`, but does not run the checks AGENTS.md treats as "done":
- SPA lint;
- `dotnet format`;
- the dependency audits;
- the Playwright e2e tests.

The audit gate was planned in SEC-DEPS-001 and SEC-DEPS-002 (their Step 4) but never filed.

**Evidence**
- `.github/workflows/build.yml`: the frontend job only runs `pnpm install` (`:75`) and `pnpm build` (`:79`).
- There is no `dotnet format --verify-no-changes` step.
- There is no `pnpm audit` or NuGet audit step.
- No workflow refers to `tests/e2e`.

**What we do**
1. Add `pnpm --dir src/UI/mango-ui lint`. It passes today.
2. Fix any current format drift, then add `dotnet format --verify-no-changes MangoAspire.sln`.
3. Add `pnpm audit --prod --audit-level high`, and either `dotnet list package --vulnerable` or NuGet audit warnings (NU1903/NU1904) treated as errors. Allow-list the documented accepted residual.
4. Add a nightly or manual e2e workflow that starts the AppHost and runs Playwright. At minimum, type-check `tests/e2e` on every PR.

**Done when**
- A PR with a lint error, a format drift or a high-severity advisory fails CI.
- e2e runs at least nightly.

---

### 12. ~~SEC-DEPS-003 — Dependency updates since SEC-DEPS-002~~

> **Fixed** in #65 (squash `182a7f5`), 2026-12-05, after Dependabot's #44 (`i18next` 26, `3ea5428`) and #61 (`cross-spawn` 7.1.2, `baf6b14`). Spec: `specs/dependency-updates-2026-12/`. Duende is on 7.4.15, and the licence position with no key configured is documented (`docs/architecture/overview.md`, Licensing). `minimatch` now resolves to 11.0.10 without an override, so `pnpm audit` goes from 2 moderate findings to 0. The unused `Microsoft.SemanticKernel.Abstractions` pin is gone, and `tests/e2e/tests/language.spec.ts` covers language switching after the i18next upgrade. Remaining: the xunit.v3 migration is its own ticket, CHORE-XUNIT3-001 (not started); OpenIddict's vendor advisories, found while fixing, are a documented residual with ticket SEC-DEPS-004 (not started).

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P1 | Medium | M | REFACTOR-IDP-001 decides the Duende part |

**Description**

New advisories and deprecations have appeared since SEC-DEPS-002. `dotnet list package --vulnerable` reports **no** vulnerable NuGet packages. The `pnpm audit` items below come from a run on 2026-12-04.

**Evidence**
- `Directory.Packages.props:17-18`: `Duende.IdentityServer` 7.4.7 is **deprecated on NuGet** ("CriticalBugs"). No Duende `LicenseKey` is configured, which matters for commercial use.
- `src/UI/mango-ui/package.json:14`: `i18next ^25.10.10` has GHSA-6jcc-5g8w-32mx (moderate, production). The fix is in 26.x, a major upgrade that was deferred.
- Development only, through eslint:
  - `cross-spawn` 7.0.6 has GHSA-ghv9-86vm-4v8m (critical) and GHSA-m6qr-m48x-3xhh (high). Both are Windows-specific, and the dev machine is Windows.
  - `minimatch` has GHSA-c859-jr93-m5j4 (fixed in 11.0.8). It joins the already-accepted residual GHSA-g3hv-75wg-m249 (`.agent/memory/domains/frontend-spa.md`).
- `Directory.Packages.props:35`: `Microsoft.SemanticKernel.Abstractions` 1.70.0 is pinned but no project uses it, and it differs from the 1.78.0 used elsewhere.
- `xunit` 2.9.3 is marked legacy; xunit.v3 is the successor.

**What we do**
1. Move Duende to the latest 7.4.x patch, or skip this step if REFACTOR-IDP-001 removes Duende. Settle the licence question either way.
2. Upgrade to i18next 26 with a compatible react-i18next, and test language switching.
3. Add pnpm `overrides` for patched `cross-spawn` and `minimatch ≥ 11.0.8` where compatible. Re-review the accepted residual and update `frontend-spa.md`.
4. Remove the unused `Microsoft.SemanticKernel.Abstractions` pin.
5. Plan the xunit.v3 migration. Split it into its own ticket if it is large.

**Done when**
- `pnpm audit` is clean apart from documented residuals.
- Duende is current or gone.
- Build and tests pass.

---

## P2 — hardening and bigger decisions

### 13. ~~SEC-CHAT-001 — Chat rate limiting, cost limits and guard fail-open~~

> **Fixed** in #67 (squash `ca517d8`), 2026-12-06. Spec: `specs/chat-limits/`. The suspected limiter bug was real. The limiter now partitions on `ClaimTypes.NameIdentifier`, then `sub`, then the client IP, tested with a principal built by JwtBearer's own token handlers. The model gets at most the last `History:PromptTurns` turns within `History:PromptCharBudget` characters, the draft call caps output with `max_completion_tokens`, and history lives in a size-limited `MemoryCache` with a sliding expiry. `Guard:FailOpen` now covers only a guard call that produced no reply; a reply without a usable verdict blocks. Remaining: the optional daily token quota was deferred (follow-up 23); spec AC-16 (the draft call against the configured Azure OpenAI deployment) awaits a manual check.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P2 | Medium | M | — |

**Description**

1. **Rate limiter (suspected).** The chat rate limiter partitions on the `sub` claim. JwtBearer renames `sub` to `ClaimTypes.NameIdentifier` by default, and nothing in the repo turns that mapping off, so the lookup misses and falls back to the user name or the client IP. Behind the gateway every user can share one IP, so one user could block chat for everyone. **(suspected; confirm with a test)**
2. **Unbounded history and cost.** Chat history is kept in a process-wide dictionary that is never evicted, and the whole history goes to the model every turn. Memory and token cost grow without limit.
3. **Guard fail-open.** When the relevance guard returns an unknown category, the message is **allowed** while `FailOpen` is true, which is the default.

**Evidence**
- `ChatAgent.App/Extensions/RateLimitingExtensions.cs:116-119`: `User.FindFirst("sub") ?? Identity.Name ?? RemoteIpAddress`. There is no `MapInboundClaims` setting anywhere in `src/`.
- `ChatAgent.App/Services/AgentService.cs:141,206` appends turns, and `:159` sends a full copy each turn.
- `ChatAgent.App/Services/ChatHistoryMemoryStorage.cs:14`: a `ConcurrentDictionary<string, ChatHistory>` with no eviction.
- `ChatAgent.App/Guards/RelevanceGuard.cs:316-319`: an unrecognised label gives `GuardVerdict.Allow(...)` when fail-open.
- `ChatAgent.App/Configurations/GuardOptions.cs:26`: `FailOpen = true`.

**What we do**
1. Partition the limiter on `ClaimTypes.NameIdentifier`, matching `CurrentUserContextMiddleware`. Add a unit test with a real `ClaimsPrincipal`.
2. Send only the last N turns, or a token budget, and set a maximum output-token count in the execution settings.
3. Replace the dictionary with `IMemoryCache`/`HybridCache` using sliding expiration and a size limit.
4. Decide whether an unknown guard category should **block** regardless of `FailOpen`. We recommend yes: keep `FailOpen` for "model unavailable" only.
5. Optional: a daily token quota per user.

**Done when**
- Two different users don't share a rate-limit bucket (tested).
- History is bounded in memory and in prompt size.

---

### 14. ~~REL-SAGA-002 — Saga compensation, timeouts and consumer health~~

> **Fixed** in #70 (squash `6888f2e`), 2026-12-06. Spec: `specs/saga-compensation/`. Every failure transition, a timeout included, enqueues `CheckoutFailedEvent`, and ShoppingCart restores the cart from it once (checkouts under an hour old). `PaymentSucceededEvent` moves the saga to `CompletingOrder`, and only Orders' `OrderCompletedEvent` completes it. `SagaTimeoutSweeper` times out sagas left in `Started`, `OrderCreated`, `StockReserved` or `CompletingOrder` for longer than `SagaTimeout:Timeout` (15 minutes by default), releasing stock and cancelling the order as the state requires. A paid saga in `CompletingOrder` is reported for an operator instead. A `rabbitmq-consumer` health check on `/health` reports Unhealthy when the consumer setup failed or its channel closed. Remaining: a payment that succeeds after its saga timed out is charged for a cancelled order and needs a manual refund; follow-ups 24 and 25 come from this ticket.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| bug | P2 | Medium | M | REL-SAGA-001 |

**Description**

1. **The cart is lost.** Checkout deletes the cart straight away and never restores it if the saga fails, so the customer loses the cart.
2. **"Completed" too early.** The saga is marked Completed before the order's completion is confirmed.
3. **No timeout.** A saga stuck in a middle state, such as the zero-total coupon case, stays there forever.
4. **Silent consumer failure.** A RabbitMQ consumer is started fire-and-forget, so if its setup fails it only logs and the service still looks healthy.

**Evidence**
- `ShoppingCart.API/Features/Carts/Checkout/CheckoutHandler.cs:108`: the cart is removed at checkout.
- `Mango.Orchestrators/Sagas/CheckoutSagaOrchestrator.cs` (~100-105): the saga is marked Completed early.
- The only `BackgroundService` in the solution is in ChatAgent; there is no saga sweeper.
- `EventBus.RabbitMQ/RabbitMQEventBus.cs` (~245): the consumer starts via `Task.Factory.StartNew(async …)`, and its catch only logs.

**What we do**
1. Add a saga timeout sweeper: a `BackgroundService` that compensates sagas left in a non-final state for more than N minutes (release stock, cancel the order).
2. On saga failure, publish `CheckoutFailedEvent` so ShoppingCart restores the cart. Alternative: soft-delete the cart until the saga completes.
3. Mark the saga Completed only after the order-completed event arrives.
4. Await the consumer setup at startup; if it fails, crash or report unhealthy.
5. Tests for each failure path.

**Done when**
- Every failure path restores the cart and releases the stock.
- Stuck sagas time out.
- A broken consumer fails the health check.

---

### 15. SEC-HARDEN-001 — Smaller hardening items

> **Partly done** in BUGHUNT-001 (PR pending), 2026-12-11. Spec: `specs/bughunt-review-fixes/`. Items 1, 2, 3, 5 and 6 are fixed and struck through below. (1) Outside Development a `500` carries a generic detail and a `traceId`. (2) `Paginate` uses page sizes 1–100 (default 10), cuts a larger one to 100, and computes the offset in `long`. (3) Anonymous Grafana visitors are Viewers, not Admins. `GF_USERS_VIEWERS_CAN_EDIT` keeps Explore and unsaved panel edits; Editor was tried and dropped, because an Editor can save over dashboards and add alert contact points that call any URL. Dashboards change through their JSON files (`docs/OBSERVABILITY.md`). (5) Mango.Web validates antiforgery tokens globally (`AutoValidateAntiforgeryTokenAttribute`), and Remove and Logout are POSTs; Logout checks its token itself while the user is signed in, and otherwise requires a same-origin request, so a lapsed session can still end the IdP session but another site cannot force a logout. (6) `UseAuthorization()` runs once. **Remaining:** item 4, the local infrastructure credentials and per-service RabbitMQ users.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| security | P2 | Low | S | — |

**Description and what we do (item by item)**

1. ~~**Exception text in 500 responses.**~~
   - Where: `Mango.Infrastructure/ExceptionHandlers/GlobalExceptionHandler.cs:85` sets `Detail = exception.Message` in every environment.
   - Fix: return a generic message outside Development.
2. ~~**No maximum page size.**~~
   - Where: `Mango.Core/Pagination/PaginationExtensions.cs:13`: `Math.Max(10, pageSize)`. An anonymous `GET /api/products?pageSize=1000000` is accepted.
   - Fix: clamp it, for example to 100.
3. ~~**Grafana gives anonymous visitors Admin.**~~
   - Where: `Mango.AppHost/ObservabilityExtensions.cs:74-75` (`GF_AUTH_ANONYMOUS_ENABLED=true`, `GF_AUTH_ANONYMOUS_ORG_ROLE=Admin`).
   - Fix: make it Viewer, or turn anonymous access off.
4. **Default local infrastructure credentials.** The Postgres password and RabbitMQ `guest` user are in the AppHost `appsettings.json`, and the Debezium Connect REST API on 8083 has no authentication.
   - Fix: use AppHost secret parameters.
   - Fix: give each service its own RabbitMQ user and permissions. Message handlers trust the payload, so anyone who can reach RabbitMQ can forge a checkout with any total. This was listed out of scope in SEC-AUTH-001.
5. ~~**Mango.Web CSRF.**~~
   - Where: the `CartController` POSTs (ApplyCoupon, RemoveCoupon, Checkout) and `HomeController` DetailsPost have no `[ValidateAntiForgeryToken]`. Remove and Logout change state on GET.
   - Fix: register the global `AutoValidateAntiforgeryTokenAttribute`.
   - Skip this if REFACTOR-WEB-001 retires Mango.Web.
6. ~~**Mango.Web pipeline.**~~
   - Where: `Program.cs:44-45` calls `UseAuthorization()` twice.
   - Fix: remove one. Also skip if Mango.Web is retired.

**Done when** each item is fixed or explicitly accepted, with a reason written in the ticket.

---

### 16. TEST-INT-001 — Integration-test harness and missing test projects

> **Partly done:** #52 added `tests/Mango.Infrastructure.Tests` (outbox, `TxBehavior`, `IdentifiedBehavior` and processed messages, on EF InMemory) and pipeline-registration tests in Orders and Products that pin `IdentifiedBehavior` inside the transaction. **Remaining:** everything that needs real Postgres or RabbitMQ: no Testcontainers, no integration suite, no CI job. The merged P1 tickets list the Postgres-backed tests they skipped (follow-ups 8 and 9). Still without tests: Identity.API, OpenIdentity.App, Gateway, Mediator, the EventBus core, RestApis and Mango.Web; `GlobalExceptionHandler` and route authorization are untested; the Vitest decision is open.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| chore | P2 *(start early: it enables P1 tests)* | Medium | L | — |

**Description**

#### What the current tests miss
Every database test uses EF InMemory, which ignores transactions, constraints and concurrency tokens. So the outbox, idempotency and overselling bugs above **cannot** be tested today.

#### Projects with no tests
Several projects have no tests at all:
- Identity.API
- OpenIdentity.App
- Gateway
- Mediator
- Mango.Infrastructure (behaviours, `GlobalExceptionHandler`, processed messages)
- the EventBus core
- RestApis
- Mango.Web

#### Thin coverage elsewhere
- The saga has 2 tests, both failure paths.
- Coupons and Payments have 2 each.
- e2e has 3 specs.
- There are 215 unit tests in total, and every name follows the naming rule.

**What we do**
1. Add Testcontainers (Postgres + RabbitMQ) to `Directory.Packages.props` and build a shared fixture for the services.
2. First integration suites:
   - checkout happy path through the saga;
   - duplicate delivery;
   - stock race;
   - outbox failure cases.
3. Add unit tests for:
   - the mediator pipeline order (Logging → Validation → Tx);
   - `GlobalExceptionHandler`;
   - `TxBehavior`;
   - route authorization for every service.
4. Decision: add Vitest for the SPA's `auth/` and `hooks/`. This changes the AGENTS.md rule "there is no frontend test runner", so it needs your approval.
5. Run the integration tests in CI (see CI-GATE-001).

**Done when**
- The integration suite runs locally and in CI.
- Each P1 bug ticket has a test that fails before its fix and passes after it.

---

### 17. REFACTOR-IDP-001 — Keep one identity provider *(needs a decision)*

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| refactor | P2 | Medium | L | — |

**Description**

Two identity providers are maintained side by side and only one runs at a time:
- **Identity.API (Duende):** about 2,300 lines of C# and 1,000 of Razor.
- **OpenIdentity.App (OpenIddict):** about 1,300 lines of C# and 560 of Razor.

**What is duplicated:**
- seed users;
- client registrations (`sd.json` vs `OpenIddict:Clients`);
- `UserProfileCache` (the two copies already differ);
- an identical 681-line `site.css`;
- two databases;
- branching in the AppHost.

**Costs of keeping Duende:**
- Every security fix must be made twice; the Admin self-registration bug existed in both.
- Duende carries **82 of the 108** build warnings, has no tests, is on a deprecated version, and needs a commercial licence.
- OpenIddict is Apache-2.0 and already seeds the SPA client.

**What we do**
1. Decide which to keep. We recommend **OpenIddict**.
2. Check feature parity: external login, consent, and the Mango.Web client (if Mango.Web stays).
3. Make OpenIddict the default and keep the switch for one release. Then remove the `Identity.API` project, the AppHost branching, the `IdentityServer__Clients__*` config and the Duende packages.
4. Users: `SeedUsersOptions` keeps the seed accounts' `sub` stable. Any real users registered in the Duende database need migrating.
5. Update `.agent/memory/domains/identity.md` and `architecture.md`.

**Done when**
- One identity provider remains.
- Every service, the SPA and the e2e tests work against it.
- The warning count drops sharply.

---

### 18. REFACTOR-WEB-001 — Retire the legacy Mango.Web MVC frontend *(needs a decision)*

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| refactor | P2 | Medium | M | Feature parity in the SPA |

**Description**

The AppHost still starts the old MVC app alongside the React SPA. It calls services directly and skips the gateway. It is about 950 lines of C# and 1,500 of Razor.

**Its problems:**
- 16 nullable warnings and a CS0168;
- a swallowed exception in `CartController`;
- double `UseAuthorization`;
- the CSRF gaps (SEC-HARDEN-001);
- the `Html.Raw` XSS (SEC-XSS-001).

It also keeps positional Duende client config alive in the AppHost. Its only test is one e2e smoke test.

**What we do**
1. Write a parity checklist of SPA vs Mango.Web: product admin, cart, coupons, checkout, orders.
2. Close any gaps in the SPA.
3. Remove Mango.Web from the AppHost, the solution, the identity-provider client registrations and the e2e specs. Delete the project and its vendored libraries.
4. Update the docs.

*If you keep it instead:* fix its CSRF, XSS and warnings under SEC-HARDEN-001 and SEC-XSS-001.

**Done when** Mango.Web is gone, or kept with its security items fixed.

---

## P3 — cleanup

### 19. CHORE-CLEANUP-001 — Remove dead code and vendored libraries

> **Open.** None of the five items is done. (REL-SAGA-001 removed the `throw-fake-exception` hook, which this list did not include.) SEC-PCI-001 left two unused DTOs for this ticket: `src/Services/ShoppingCart.API/Dtos/CheckoutHeaderDto.cs` and `src/Shared/Mango.RestApis/Requests/CheckOutCartRequestDto.cs`.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| chore | P3 | Low | S | — |

**Description and evidence**
- **`src/EventBus.ServiceBus`:** 423 lines that nothing uses. The `ProjectReference`s are commented out in the Orders, Payments and ShoppingCart csproj files, there is commented-out code in `AppHost.cs` (~69-85) and in several `Program.cs` files, and its packages are still in `Directory.Packages.props`.
- **`src/Mango.ServiceDefaults`:** a stale folder (only `obj/`, untracked). The real project is `src/Shared/Mango.ServiceDefaults`, and `.agent/memory/architecture.md` points at the wrong one.
- **Vendored Bootstrap 5.1.0 / jQuery 3.6.0 (2021)** is copied three times: Mango.Web, Identity.API and OpenIdentity.App. There is no `libman.json`.
- **`TestUsers.cs`** is left over from the Duende quickstart.
- **`.claude/worktrees/`** is untracked and not ignored.

**What we do**
1. Delete `EventBus.ServiceBus` from the solution and disk, along with its packages and all commented-out references.
2. Delete the stale `src/Mango.ServiceDefaults` folder and fix the path in `architecture.md`.
3. Manage the front-end libraries with libman, or a CDN with SRI, or simply delete them along with Mango.Web and Duende.
4. Delete `TestUsers.cs` if nothing references it.
5. Add `.claude/worktrees/` to `.gitignore`.

**Done when** the solution builds, the tests pass, and none of the above remain.

---

### 20. REFACTOR-VSA-001 — Bring services back in line with the project rules

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| refactor | P3 | Low | M | — |

**Description and evidence**
- **Program.cs files are not thin.** Line counts: ChatAgent 30, ShoppingCart 26, Orchestrators 26, Orders 24, Payments 22, Products 20. The extra lines are inline event-bus subscriptions and commented-out ServiceBus code.
- **Commands without a validator:**
  - `Products.API/Features/Products/DeleteProduct.cs`;
  - `ShoppingCart.API/Features/Carts/RemoveCoupon.cs` (an empty command).
- **Ad-hoc failure results instead of `DataVerificationException`:** `CancelOrder.cs`, `CompleteOrder.cs`, `ProcessPayment.cs`, `ReserveProductStock.cs`.
  - Review each one. Saga-step handlers that publish a failure event may be correct as they are.
- **A repository layer outside the allowed exception:** `ChatAgent.App/Services/ChatHistoryRepository.cs`.
- **Orders duplicates the shared behaviour.** It has its own `Behaviours/TransactionBehavior.cs` alongside the shared `TxBehavior`, and a misspelt `Intergrations/` folder.
- **Identity.API code quality** (skip if Duende is retired):
  - bare `throw new Exception(...)` in `AccountController` and `ExternalController`;
  - sync-over-async `.GetAwaiter().GetResult()` at `AccountController.cs:267`.

**What we do**
1. Move the event subscriptions into an `Extensions/` method, for example `app.SubscribeIntegrationEvents()`.
2. Add the two missing validators.
3. Review the failure results and switch to `DataVerificationException` where the request came from HTTP.
4. ChatAgent repository: either record it as a deliberate exception in `architecture.md`, or inline it.
5. Fold Orders' behaviour into the shared one (together with REL-OUTBOX-001) and rename the folder to `Integrations/`.

**Done when** every service follows the rules in AGENTS.md, or has a documented exception.

---

### 21. REFACTOR-CONFIG-001 — Validate config at startup; pass CancellationToken through

> **Partly done:** REL-OUTBOX-001 (#52) added an optional `CancellationToken` to `IEventBus.PublishAsync`, passed through the RabbitMQ publish path, and validates the new `OutboxOptions` on start. **Remaining:** `IIntegrationEventHandler.HandleAsync` still takes no token; `EventBusOptions`, `ServiceUrlsOptions` and `AIAgentConfiguration` are still not validated on start; the shared constants, typed options in `DbInitializer`, the EF-call tokens and a shared `MigrateDatabaseAsync` are not started.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| refactor | P3 | Low | M | — |

**Description and evidence**
- **Settings are not checked at startup.** There is no `ValidateOnStart` anywhere. `Configure<T>` is used for `EventBusOptions`, `ServiceUrlsOptions` and `AIAgentConfiguration`, so a missing setting fails later at runtime, for example inside `new Uri(serviceUrls.ProductsApi)`.
- **Magic strings.** `"eventbus"` appears 6 times, and database names are repeated between the AppHost and `GetConnectionString`.
- **Raw config keys.** `OpenIdentity.App/Data/DbInitializer.cs` (~148-208) reads raw `configuration["OpenIddict:Clients:…"]` keys.
- **No CancellationToken in the event bus.** `IEventBus.PublishAsync` and `IIntegrationEventHandler.HandleAsync` take none.
- **EF calls without a token:** about 17 in ChatAgent, plus `DeleteProduct.cs` and `GetProductById.cs`.
- **Migration code.** `MigrateDatabaseAsync` is copied in every service. Seed data lives inside migrations, and one migration name is misspelt (`AddIdempotanceConsumer`).

**What we do**
1. Use `AddOptions<T>().BindConfiguration(...).ValidateDataAnnotations().ValidateOnStart()` for all options.
2. Add one shared set of constants for resource names, used by the AppHost and the services.
3. Use typed options in `DbInitializer`.
4. Add a `CancellationToken` to the event-bus interfaces and pass it through, including the EF calls. This is a breaking change across the handlers.
5. Make one shared `MigrateDatabaseAsync` in `Mango.Infrastructure`.

**Done when**
- A missing setting stops the service at startup with a clear message.
- The token is passed through every async path.

---

### 22. SPA-DEBT-001 — SPA code-quality fixes

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| refactor | P3 | Low | M | SEC-SPA-001 |

**Description and evidence**
- **One axios client per hook call.** `src/UI/mango-ui/src/hooks/useApiClient.ts` (~8-57) builds a new axios client and 401 interceptor for every `useApi()` call (13 of them). Several 401s at once start several silent renews, and any 401 forces a full login redirect.
- **Calls that skip the shared client.** `api/chat.ts` (~70-78) uses raw `fetch` and bypasses the interceptors, and `userApi.ts` has its own axios client.
- **Unencoded URLs.** The user-typed coupon code is put into the URL unencoded (`couponsApi.ts:6`).
- **Error boundary gap.** `Navbar` and `ChatPopup` sit outside `RouteErrorBoundary` (`App.tsx` ~39-41).
- **i18n gaps:**
  - about 14 hardcoded strings: `ChatPopup.tsx`, `CartPage.tsx`, `AdminProductsPage.tsx`, and "Loading…" in the auth guards;
  - the chat placeholder uses the wrong key, `t('common.add')`, so it shows "Add".
- **Environment config:**
  - `src/UI/mango-ui/.env` is committed even though `.gitignore` excludes `.env`; it holds localhost URLs only;
  - the code's fallback `localhost:8080` (`authConfig.ts:3`, `userApi.ts:4`) doesn't match `.env` (7101).

**What we do**
1. Make one module-level axios client with one interceptor and a shared in-flight renew promise. Move chat and user calls onto the same token getter.
2. `encodeURIComponent` every path parameter.
3. Put a top-level error boundary around the whole app.
4. Move the hardcoded strings into the i18n files and fix the placeholder key.
5. `git rm --cached src/UI/mango-ui/.env`, add `.env.example`, and align the fallback URL.

**Done when**
- Lint and build pass.
- Parallel 401s trigger one renew.
- No hardcoded user-facing strings remain.

---

### 23. CHORE-BUILD-001 — Reproducible builds

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| chore | P3 | Low | S | — |

**Description and evidence**
- **pnpm version drifts.** `src/UI/mango-ui/Dockerfile:5` uses `corepack prepare pnpm@latest`, CI uses pnpm 9, and `package.json` has no `packageManager` field.
- **.NET SDK floats.** There is no `global.json`, so the .NET 11 SDK version changes from machine to machine.
- **Base images move.** Docker base images are not pinned by digest.

**What we do**
1. Add `"packageManager": "pnpm@<exact version>"` to `package.json` and have the Dockerfile and CI use it.
2. Add `global.json` with the SDK version and `rollForward: latestFeature`.
3. Pin base images by digest; Dependabot's docker updates keep them current (see CI-SEC-001).

**Done when** the same commit builds with the same tool versions everywhere.

---

### 24. CHORE-TICKETS-001 — Ticket and docs housekeeping

> **Open,** and the list has grown. Merged but not `completed` on master: REL-OUTBOX-001, HARNESS-SPEC-FIRST-001 and LOW-STOCK-001 (`awaiting_approval`), and COUPON-ADMIN-001 (`in_progress`). Since 2026-12-06 also SEC-DEPS-003, REL-PAY-001, SEC-CHAT-001, BUG-COUPON-001, SEC-AUTH-002 and REL-SAGA-002: each is `awaiting_approval` with its spec `approved`, not `shipped`, and most wait on a user confirmation named in the ticket's Step 4. SEC-PCI-001, REL-SAGA-001 and DATA-CONC-001 are closed (`completed`, specs `shipped`). SEC-AUTH-001's ticket file is now on master (`completed`), and SEC-REGISTER-001 is `abandoned`. `architecture.md` still has the wrong ServiceDefaults path and still omits `Mango.Orchestrators.Tests`.

| Kind | Priority | Severity | Effort | Depends on |
|---|---|---|---|---|
| chore | P3 | Low | S | — |

**Description and evidence**
- **Tickets merged but still `in_progress`:**
  - SEC-LOG-001 (#46)
  - SEC-DEPS-002 (#41)
  - HARNESS-NATIVE-001 (#43)
  - HARNESS-EVIDENCE-001 (#45)
- **Tickets in `in_progress` whose status needs a review:** SEC-DEPS-001, HARNESS-OPT-001, IDENTITY-TOGGLE-001.
- **DOTNET11-001** is `awaiting_approval`, but the .NET 11 upgrade was merged (`2884da8`).
- **CHECKOUT-HEALTH-001** was merged (#48) but its Step 4 (docs/memory) is still open.
- **SEC-AUTH-001**'s ticket file exists only on its unmerged branch.
- **`.agent/memory/architecture.md`:**
  - has the wrong ServiceDefaults path;
  - its test list is missing `Mango.Orchestrators.Tests`.

**What we do**
1. Review each ticket: finish any remaining steps, or close it with a note.
2. File the open follow-ups as tickets. This backlog covers most of them.
3. Fix `architecture.md`.
4. Run `./scripts/sync-agent-harness.ps1 -Check`.

**Done when** every ticket's status matches reality and the memory docs are accurate.

---

## Suggested order

1. **This week:** ~~SEC-AUTH-001~~ (merged in #69), ~~SEC-XSS-001~~, SEC-CRED-001 (partly done), ~~SEC-SPA-001~~, CI-SEC-001.
2. **Next:**
   - TEST-INT-001 (the harness first; partly done);
   - then ~~SEC-PCI-001~~, ~~REL-SAGA-001~~, ~~DATA-CONC-001~~ and ~~BUG-COUPON-001~~.
3. **Then:** ~~REL-OUTBOX-001~~, ~~SEC-AUTH-002~~, CI-GATE-001, ~~SEC-DEPS-003~~, ~~SEC-CHAT-001~~, ~~REL-SAGA-002~~.
4. **Decisions to make early, because they shrink the rest:**
   - REFACTOR-IDP-001 (keep one identity provider);
   - REFACTOR-WEB-001 (retire Mango.Web);
   - Vitest for the SPA (in TEST-INT-001).

   Retiring Duende and Mango.Web together removes about 91% of today's build warnings, and the Mango.Web and Identity.API parts of several tickets.
5. **Any time:** the P3 cleanup tickets.

> **How it went (2026-12-05).** The order changed in three ways:
> - SEC-XSS-001 and SEC-SPA-001 merged first, but SEC-AUTH-001, planned before them, is still unmerged.
> - The P1 fixes landed before the TEST-INT-001 harness, so their Postgres checks were run by hand; the tests they skipped are listed for TEST-INT-001 (follow-up 8).
> - REL-OUTBOX-001 (#52) merged about 40 minutes before REL-SAGA-001 (#53), although its ticket asked to merge with or after it. In that window master ran the outbox without saga state guards or deterministic command ids, so a relay re-publish could reserve stock or charge a second time. #53 closed the window (`docs/EVENT_BUS.md`, "Known limits").
>
> **And on 2026-12-06:** SEC-AUTH-001 never merged on its own. SEC-AUTH-002 was built on its branch, so both landed together in #69, after the other P1 and P2 fixes. TEST-INT-001 still has no harness, so the Postgres checks of #66–#70 were again run by hand or deferred (follow-up 8).

---

## Follow-ups found while fixing (2026-12-05)

Collected from the Open Questions, Gotchas and follow-ups of the merged tickets and from their specs. None has a ticket of its own yet; items that belong to an existing ticket point to it. Rows 19–25 were added on 2026-12-06 from the tickets merged in #65–#70. Struck-through rows are resolved.

| # | Follow-up | Source | Recorded in |
|---|---|---|---|
| 1 | ~~**Payments idempotency.** Payments.API has no database, so no processed-message store and no outbox: a redelivered or re-published `CreatePaymentCommand` charges again in the simulation. This is REL-SAGA-001's remaining step 4.~~ Resolved by #66 (REL-PAY-001). | REL-SAGA-001, REL-OUTBOX-001 | REL-SAGA-001 ticket (Follow-ups); REL-OUTBOX-001 ticket (Open Questions); `docs/CHECKOUT_SAGA.md` (Payments) |
| 2 | **Cart line race.** `UpsertCart.AddOrIncrementLineAsync` has no unique `(cart_header_id, product_id)` and increments by read-modify-write, so concurrent adds of one product can create duplicate lines or lose an increment. | DATA-CONC-001 | DATA-CONC-001 ticket (Follow-ups) |
| 3 | ~~**Reservation input.** `ReserveProductStock` builds a dictionary over the items, so a repeated product id throws, and its validator accepts quantities ≤ 0. The saga then never gets a stock event.~~ Resolved by #68 (BUG-COUPON-001): quantities ≤ 0 are declined with `StockReservationFailedEvent`, and repeated ids are summed. | DATA-CONC-001 | DATA-CONC-001 ticket (Follow-ups) |
| 4 | **Under-selling under contention.** In 40-way mixed traffic on one product, 2–6 of 20 reservations ran out of attempts with stock still available; those orders are cancelled and nothing is oversold. Fix: an atomic conditional decrement (`… WHERE available_stock >= n`), once TEST-INT-001 can test it. | DATA-CONC-001 | DATA-CONC-001 ticket (Risks, Follow-ups) |
| 5 | **Orders timestamp switch.** `OrdersDbContext.OnModelCreating` sets `Npgsql.EnableLegacyTimestampBehavior` after EF's type mapping has already read it. Drop the switch, or set it at startup and migrate the column types. #62 only made the test independent of it. | DATA-CONC-001 | DATA-CONC-001 ticket (Open Questions) |
| 6 | ~~**Control characters at checkout.** `CheckoutRequestValidator` accepts control characters in names and phone; a NUL fails the Orders insert, so the saga stays in `Started`. Since #70, REL-SAGA-002's sweeper times such a saga out and restores the cart; the validator is unchanged.~~ Resolved by BUGHUNT-001 (PR pending): the validator rejects control characters in the names, email and phone, and limits names to 100, email to 256 and phone to 32 characters. | SEC-PCI-001 | SEC-PCI-001 ticket (Open Questions) |
| 7 | **Stale Designer model.** The orchestrator's `20261204181504_AddOutbox.Designer.cs` lacks REL-SAGA-001's idempotency fields. Harmless when applying migrations; the snapshot and the newest Designer are complete. | SEC-PCI-001 | SEC-PCI-001 ticket (Open Questions) |
| 8 | **Postgres-backed tests** skipped for lack of a harness: outbox relay race, commit and rollback through the interceptor, the Orders in-place migration, the processed-message race and the transient-commit retry; the saga's unique-index races and `xmin` conflict; the payment claim race and a database rejecting a duplicate payment (REL-PAY-001); provider-level tests for SEC-AUTH-002 (OpenIddict resources per scope, seeding, Admin-free registration); stock reserve and release races, the cart migration merge, concurrent first add-to-cart and the savepoint branches; `ReleaseProductStock`, which EF InMemory cannot run. See TEST-INT-001. | REL-OUTBOX-001, REL-SAGA-001, DATA-CONC-001, REL-PAY-001, SEC-AUTH-002 | Each ticket (Open Questions or Follow-ups) |
| 9 | **OpenIdentity `DbInitializer` tests** for `AddMissingPermissionAsync`: skipped because OpenIdentity.App has no test project. See TEST-INT-001. | SEC-SPA-001 | SEC-SPA-001 ticket (Review fixes) |
| 10 | ~~**Mango.Web `&amp;`.** `Views/Home/Index.cshtml` and `Views/Home/Details.cshtml` encode the description twice, so `&` shows as `&amp;` (display bug only). Moot if REFACTOR-WEB-001 retires Mango.Web.~~ Resolved by BUGHUNT-001 (PR pending): both views encode once. | SEC-XSS-001 | SEC-XSS-001 ticket (Open Questions) |
| 11 | **Stricter CSP.** `default-src`, `connect-src`, `frame-src`, `img-src` and `font-src` need the deployment's URLs at container start, for example nginx templates with `envsubst`. | SEC-XSS-001 | SEC-XSS-001 ticket (Decisions, Open Questions) |
| 12 | **Refresh-token policy.** Duende does not rotate `mango-spa` refresh tokens (`RefreshTokenUsage` defaults to `ReUse`); turn rotation on with or after SPA-DEBT-001's single renew (moot if REFACTOR-IDP-001 removes Duende). OpenIddict keeps its 14-day sliding refresh lifetime; a shorter one is a product decision. | SEC-SPA-001 | SEC-SPA-001 ticket (Open Questions) |
| 13 | **Random outbox ids.** `StockReservedEvent` and `StockReservationFailedEvent` get a new random id on every handler run, so the outbox's stored-id check never fires for them. The saga's state guards absorb the replay today. | DATA-CONC-001 (REL-OUTBOX-001 design) | DATA-CONC-001 ticket (Follow-ups) |
| 14 | ~~**Mango.Web product form omits `Version`**, so its edits stay last-write-wins. Moot if REFACTOR-WEB-001 retires Mango.Web.~~ Resolved by BUGHUNT-001 (PR pending): the form posts `Version`, so Products.API refuses an edit from a stale form. | DATA-CONC-001 | DATA-CONC-001 ticket (Open Questions) |
| 15 | **Operator clean-up.** Purge dead-letter messages from before SEC-PCI-001, which may hold card data; optionally `VACUUM FULL`. | SEC-PCI-001 | `docs/CHECKOUT_SAGA.md` (Operator clean-up) |
| 16 | **Live description scan.** Run the markup query from the ticket against `products` on any database with real data. | SEC-XSS-001 | SEC-XSS-001 ticket (Open Questions) |
| 17 | **Unused checkout DTOs.** See CHORE-CLEANUP-001. | SEC-PCI-001 | SEC-PCI-001 ticket (Scope) |
| 18 | **Manual acceptance checks still open:** SEC-XSS-001 AC-3, AC-4, AC-7; SEC-SPA-001 AC-3 to AC-13 and the revoked-refresh-token check; SEC-PCI-001 AC-11, AC-12; REL-SAGA-001 AC-14 (orchestrator log); DATA-CONC-001 AC-17 and the index-use check; SEC-AUTH-002 AC-11 (ChatAgent path); SEC-CHAT-001 AC-16 (Azure OpenAI draft call). | All merged tickets | `specs/<slug>/acceptance-criteria.md` |
| 19 | **Service identity.** Services forward the user's token (SEC-AUTH-002 OQ-2). So any shopper token that reaches Coupons.API's own port (docker-compose publishes 7002) can `POST /api/coupon-redemptions` with random cart ids and use up a coupon's `MaxUses`; audience validation does not stop it, because the forwarded token names `coupons-api`. Fix: a service-only policy on the redemption endpoint, with ShoppingCart calling under its own identity (client credentials or token exchange), once REFACTOR-IDP-001 leaves one provider. | BUG-COUPON-001, SEC-AUTH-002 | BUG-COUPON-001 ticket (Risks); SEC-AUTH-002 ticket (Follow-ups); `specs/coupon-limits/spec.md` |
| 20 | **Orphaned coupon uses.** A use counted for a checkout that then fails before an order exists (a coupon or cart change, or a saga that dies before `CreateOrder`) is never given back. Fix: a sweeper that releases redemptions older than N minutes whose `cart_id` has no order. | BUG-COUPON-001 | BUG-COUPON-001 ticket (Risks) |
| 21 | **Two admin policies.** `AuthPolicies.AdminOnly` (ordinal match on `ClaimTypes.Role`) and `AuthorizationOptionsExtensions.AdminPolicy` (case-insensitive, `role` or `ClaimTypes.Role`) both exist; merge them. | SEC-AUTH-002 | SEC-AUTH-002 ticket (Follow-ups); `specs/token-audience/spec.md` (Out) |
| 22 | **`run-app.ps1 -IdentityType OpenIddict` runs Duende.** The AppHost launch profile sets `IdentityType=Duende`, which overrides the variable the script sets. Workaround: `dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj -- --IdentityType OpenIddict`. Needs its own bug ticket. | SEC-AUTH-002 | SEC-AUTH-002 ticket (Follow-ups) |
| 23 | **Daily per-user chat token quota.** Deferred from SEC-CHAT-001 (its optional step 5). | SEC-CHAT-001 | `specs/chat-limits/spec.md` (Out, OQ-2) |
| 24 | **Stranded reservation after an `OrderCreated` timeout.** When Products reserved but its `StockReservedEvent` outbox row ended `Failed`, the timeout cancels without a release, so the stock stays reserved until the row is retried. Fix: a reservation record in Products keyed by correlation id. | REL-SAGA-002 | REL-SAGA-002 ticket (Risks) |
| 25 | **Payments after a timeout.** A downstream service that is down for longer than the saga timeout processes its queued command after the compensation, so a payment can succeed for a cancelled order, which needs a manual refund. Fix: Payments refuses a `CreatePaymentCommand` older than the saga timeout minus a margin and replies with `PaymentFailedEvent`. | REL-SAGA-002 | REL-SAGA-002 ticket (Risks); `docs/CHECKOUT_SAGA.md` |

Checked and already resolved: DATA-CONC-001 flagged the behaviour order in `.claude/rules/backend.md`. Before #52 the rule put `IdentifiedBehavior` first; since #52 it reads Logging → Validation → Tx → Identified, which matches the code.

---

## Appendix A — Build warnings (108 on 2026-12-04)

### By warning code
| Code | Count |
|---|---|
| CS8602 | 28 |
| CS8604 | 23 |
| CS8601 | 20 |
| CS8618 | 15 |
| CS8600 | 7 |
| ASP0019 | 5 |
| CS8625 | 3 |
| CS8603 | 3 |
| CS8981 | 2 |
| CS8619 | 1 |
| CS0168 | 1 |

### By project
- **Identity.API: 82.** `AccountController.cs` has 25 and `ConsentController.cs` 9. `SecurityHeadersAttribute.cs` has 5 ASP0019.
- **Mango.Web: 16.** 11 are in `CartController.cs`.
- **Products.API.Tests: 5.**
- **Products.API: 2.** Both are CS8981, from the lowercase `init` migration class.
- **One each:** ShoppingCart.API, ShoppingCart.API.Tests and Orders.API.Tests.

## Appendix B — Checked and found fine

- **No IDOR.** Cart, Orders and chat history take the owner from the token.
- **Server-side prices.** Checkout prices and coupon discounts are computed on the server.
- **No injection risks found:** no raw SQL, no `TypeNameHandling`, and no user-controlled file paths.
- **Return URLs.** Return-URL handling is validated in both identity providers.
- **CORS** uses explicit origin lists.
- **Chat tools** call other services with the user's own forwarded token. LLM output is rendered as plain text in the SPA.
- **SPA type safety.** There is no `any`, `as unknown as` or `@ts-ignore`, and lint passes.
- **NuGet.** `dotnet list package --vulnerable` finds no vulnerable NuGet package, and no prerelease packages are pinned.
- **Project rules that hold:** no `Version=` in any csproj, no cross-slice calls, all handlers return `ResultModel<T>`, and no `async void`.
- **Test names.** All 215 tests follow `Method_When_Condition_Then_Result`.
- **Deliberate holds still in place** (`frontend-spa.md`): `eslint-plugin-react-hooks ~7.0.1` and React `~19.2.x`.
