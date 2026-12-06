---
id: SPA-DEBT-001
kind: refactor
status: awaiting_approval
priority: normal
createdUtc: 2026-12-06T09:34:31Z
updatedUtc: 2026-12-06T11:45:00Z
completedUtc: null
tags: [spa, axios, oidc, silent-renew, i18n, error-boundary, env]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SPA-DEBT-001 — SPA code quality: one API client, encoded URLs, app-wide error boundary, complete i18n, no committed .env

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/spa-code-quality/` (problem with re-checked evidence, scope, OQ-1 to OQ-4, AC-1 to
AC-17, test plan). Source: backlog item 22 in `docs/audits/2026-12-05-security-tech-debt-backlog.md`
and follow-up 12 (refresh-token rotation waits for this single renewal).

### Motivation
- `useApiClient` builds a new axios instance and 401 interceptor per `useApi()` call (13 callers),
  so parallel 401s start parallel `signinSilent()` calls, which oidc-client-ts does not
  de-duplicate. That blocks refresh-token rotation (follow-up 12) and, on failure, throws the user to
  the sign-in page from any page without a return path.
- The chat (`fetch`) and userinfo (global `axios`) bypass the client.
- User-typed and data-supplied path parameters go into URLs unencoded.
- A crash in `Navbar`, `ChatPopup` or a provider blanks the app.
- About 70 hard-coded English strings, five missing keys that show raw, and the chat placeholder
  reading "Add".
- A tracked `.env` that disagrees with the code's fallbacks, and a Vite proxy comment that is false.

### Before / after
| Area | Before | After |
|---|---|---|
| HTTP client | `hooks/useApiClient.ts`: `useMemo(axios.create)` per hook call; `useApi` memoises services per call | `api/apiClient.ts`: one module-level instance, one request and one 401 interceptor; `hooks/useApi.ts` returns module-level services; `useApiClient` deleted |
| Token | each caller reads `userManager.getUser()` | `auth/accessToken.ts`: `getAccessToken()` (waits for a running renewal) and `renewAccessToken(rejectedToken)` |
| Renewal | each 401 calls `signinSilent()`; failure → `signinRedirect()` | `authConfig.ts`: `userManager` is a `UserManager` subclass whose `signinSilent` returns the running renewal if there is one (the automatic timer goes through it too); the 401 path renews only with a refresh token, retries once, and on an `ErrorResponse` removes the stored user (guards decide, OQ-1) |
| Chat | raw `fetch` with its own `getUser()`, `Bearer undefined` when signed out | still `fetch` (streamed body), token from `getAccessToken()`, one retry after `renewAccessToken()` |
| userinfo | global `axios`, token passed by `AuthContext` | `apiClient` with an absolute identity URL; `AuthContext` no longer passes the token |
| Sign-out | revokes while a renewal may be running | awaits `userManager.pendingRenewal` first |
| Path params | raw template literals | `encodeURIComponent` in `api/*.ts`, `ProductCard`, `OrdersPage` |
| Error boundary | `RouteErrorBoundary` around the routes only | shared `components/ErrorBoundary` class; `components/AppErrorBoundary` around `<App />` in `main.tsx`; `RouteErrorBoundary` keeps its reset-on-navigation |
| i18n | ~70 literals, 5 missing keys, inline English defaults, glued sentences | every string in `locales/en` and `locales/vi`; one key per sentence; dead `||` fallbacks removed |
| Env | tracked `.env` (7101); fallbacks repeated in 3 files; proxy → `http://localhost:5000` | `.env` untracked and deleted; `.env.example`; `constants/urls.ts` (7000 / 8080 / gateway + `/api`); `vite-env.d.ts` types the `VITE_*` vars; proxy → gateway |

### Risk and rollback
- **Renewal regressions** (most risk): a wrong condition could loop or sign users out. Mitigations:
  one retry per request (`retried` flag), renewal only with a refresh token and only when the
  rejected token is still the stored one, user removed only on an `ErrorResponse`. The e2e spec
  covers one renewal and a refused renewal; the existing signed-in specs cover the happy path.
- **SEC-SPA-001**: storage, revocation, cross-tab sign-out and guards are untouched; the userinfo
  `401` during sign-out (user stored without a refresh token) starts no renewal; sign-out waits for a
  running renewal.
- **i18n**: a typo shows a raw key; the locale-parity check (AC-13) catches missing keys.
- **Error boundary**: `regressions.spec.ts` still covers the route boundary.
- **Env**: the AppHost already injects `VITE_IDENTITY_URL`, and the other two `.env` values equal the
  fallbacks; the lead's e2e from this worktree without `.env` proves it.
- **Rollback**: revert the branch's commits; each area is its own commit. A developer who relied on
  the committed `.env` for an OpenIddict run outside the AppHost copies `.env.example`.

### Steps
1. Spec, ticket and plan (this step); stop for the lead's approval.
2. Env: `constants/urls.ts`, `vite-env.d.ts`, `.env.example`, untrack and delete `.env`, Vite proxy
   fallback and comment.
3. Auth and client: `UserManager` subclass with the shared renewal, `auth/accessToken.ts`,
   `api/apiClient.ts`, `useApi` on module-level services, `userApi`, chat, sign-out waiting for a
   running renewal; delete `useApiClient`.
4. `encodeURIComponent` on every path parameter.
5. Shared `ErrorBoundary`, `AppErrorBoundary` in `main.tsx`, `RouteErrorBoundary` on the shared class.
6. i18n: every string to both locales with Vietnamese, chat placeholder, glued sentences, missing
   keys, dead fallbacks.
7. e2e: `tests/e2e/tests/spa-code-quality.spec.ts` and its README row; typecheck only.
8. Verify: lint, build, e2e typecheck, the AC search commands, locale parity, harness `-Check`.
9. Docs and memory: SPA `README.md` and `ARCHITECTURE.md`, `docs/frontend/i18n.md`,
   `tests/e2e/README.md`, `.agent/memory/domains/frontend-spa.md`.

### Verification
- `pnpm --dir src/UI/mango-ui lint` and `pnpm --dir src/UI/mango-ui build`.
- `pnpm --dir tests/e2e typecheck` for the new spec (not run: the lead runs e2e).
- Search commands over `src/UI/mango-ui/src` for AC-7, AC-9, AC-12, AC-17; a node one-liner for
  locale parity (AC-13); `git ls-files` for AC-15.
- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`.
- Lead e2e and manual checks: AC-1, AC-3, AC-5, AC-6, AC-10, AC-11, AC-14, AC-16 (see the spec's
  test plan).

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Write `specs/spa-code-quality/` (spec, acceptance criteria, test plan, open questions) per `.claude/skills/analyze-requirement/SKILL.md`
  - [x] Run OQ-1 to OQ-4 through `analyze-open-questions` (decided by the lead's pre-authorisation, recorded in each block)
  - [x] Define motivation and the before/after shape
  - [x] Identify risk and rollback strategy
  - [x] Write the plan above
  - [x] Plan approved by the user — approved by the lead under the user's 2026-12-06 instruction to orchestrate these tickets end to end
- [x] **Step 2 — Execute**
  - [x] Env: URL constants, `vite-env.d.ts`, `.env.example`, untrack and delete `.env`, Vite proxy fallback (`29a9516`)
  - [x] One API client, token getter and shared renewal; chat and userinfo on them; sign-out waits for a running renewal (`acc3b8a`)
  - [x] `encodeURIComponent` on every path parameter (`4606d7e`)
  - [x] App-wide error boundary (`10be4f1`)
  - [x] i18n: every user-facing string in both locales, chat placeholder fixed (`e304d52`)
  - [x] e2e spec for the new behaviour, including AC-14 in Vietnamese (typecheck only) (`28eaff8`); no existing spec depended on the changed text (searched `tests/e2e/tests` and `tests/e2e/support`)
- [x] **Step 3 — Verification**
  - [x] Lint and build green; e2e typecheck green (`pnpm --dir src/UI/mango-ui lint` exit 0, `build` exit 0, `pnpm --dir tests/e2e typecheck` exit 0)
  - [x] ACs ticked with evidence; lead-e2e and manual ACs listed (ticked: every AC but AC-5, the e2e ones from the lead run at `4270e62`, Duende and OpenIddict, 76/77 each; still manual, not covered by e2e: AC-5 (revocation order when signing out with a renewal running, unticked) and AC-9's runtime `A/B?C` request (AC-9 ticked on the source search))
  - [x] Zero compiler warnings (fix-warnings): no new lint or build warning; the build's only warning (`__dirname` in `vite.config.ts:11`) predates this branch
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if the refactor changes documented structure (`8186652`)
  - [x] Conventional commit created (one per area, listed under Links)
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` (`0390abf`)
  - [ ] Lead review and e2e from this worktree (no `.env`), then merge; the lead updates the backlog after merge
  - [x] ~~Set `activeTicketId` in `.agent/state/current.json`~~ — skipped: three tickets run in parallel worktrees and would conflict on it (lead's brief)

## Links
- Branch: `refactor/SPA-DEBT-001-spa-code-quality`
- Commits:
  - `a5d067f` spec and plan
  - `82bb3fa` plan approved, AC-14 moved to e2e
  - `29a9516` stop tracking `.env`, URL fallbacks once
  - `acc3b8a` one API client, one token getter, one renewal at a time
  - `4606d7e` encode every path parameter
  - `10be4f1` app-wide error boundary
  - `e304d52` translate every user-facing string, chat placeholder
  - `28eaff8` e2e spec
  - `8186652` docs
  - `0390abf` memory
  - `1eacd58`, `de02900` ticket state and AC evidence
  - Review fixes: `460fa50` renewal loop guard and refused-grant-only session end; `846fb90` token origins, stale header, chat body cancel; `200cd74` `oidc-client-ts ~3.5.0`; `153f7ff` render-time error text; `b95445f` `.env.example` and vi wording; `c503b0e` e2e loop case; `ed704ef` docs and memory; `14f7392` AC-18 to AC-21; `450be01` ticket
  - After the lead's e2e run: `76a7d29` no retry of a failed renewal for 30 s; `75216c1` e2e cases for AC-2, AC-3, AC-4, AC-8, AC-14, AC-19, AC-21; `7762eaa` renewing cases on their own sign-in; `c1471b7` docs and memory; `766564d` ACs and test plan; `71383fd` ticket
  - After the `71383fd` rerun: `3f8384e` chat keeps messages sent while the history loads; `6397817` protected-page and chat e2e fixes
- PRs:
- Files:
  - New: `src/UI/mango-ui/src/api/apiClient.ts`, `auth/accessToken.ts`, `constants/urls.ts`, `vite-env.d.ts`, `components/ErrorBoundary/`, `components/AppErrorBoundary/`, `src/UI/mango-ui/.env.example`, `tests/e2e/tests/spa-code-quality.spec.ts`
  - Removed: `src/UI/mango-ui/.env`, `hooks/useApiClient.ts`, `components/RouteErrorBoundary/RouteErrorBoundary.css` (moved to `ErrorBoundary.css`)
  - `src/UI/mango-ui/src/hooks/useApi.ts`, `hooks/index.ts`
  - `src/UI/mango-ui/src/api/` (all modules), `src/UI/mango-ui/src/auth/` (`authConfig.ts`, `AuthContext.tsx`, guards, callbacks)
  - `src/UI/mango-ui/src/main.tsx`, `components/RouteErrorBoundary/`, `components/ChatPopup/`, `components/Navbar/`, `components/Modal/`, `components/Pagination/`, `components/ProductCard/`
  - `src/UI/mango-ui/src/pages/` (cart, checkout, confirmation, orders, order details, products, product details, admin products, admin coupons, inventory, settings, checkout health)
  - `src/UI/mango-ui/src/context/CartContext.tsx`, `hooks/useFetch.ts`, `hooks/useProducts.ts`
  - `src/UI/mango-ui/src/locales/en/translation.json`, `locales/vi/translation.json`
  - `src/UI/mango-ui/.env`, `vite.config.ts`; read only: `src/Mango.AppHost/AppHost.cs:263-272`
  - `tests/e2e/tests/`, `tests/e2e/README.md`
- Docs:
  - Spec: `specs/spa-code-quality/`
  - `docs/frontend/state-management.md`, `docs/frontend/components.md`, `docs/frontend/i18n.md`
  - `src/UI/mango-ui/README.md`, `src/UI/mango-ui/ARCHITECTURE.md`, `tests/e2e/README.md`
- Memory: `.agent/memory/domains/frontend-spa.md`

## Decisions
- **OQ-1 to OQ-4** are decided in `specs/spa-code-quality/open-questions.md` (lead
  pre-authorisation): a refused renewal ends the session and the guards decide; everything the SPA
  writes is translated, server text is not; glued and mislabelled strings are fixed; the identity
  fallback stays `https://localhost:8080`.
- **Serialise renewals in a `UserManager` subclass** (override `signinSilent`), not in a wrapper
  function. Reason: the automatic renewal timer (`SilentRenewService`) calls `userManager.signinSilent()`
  itself, so only an override makes it share the in-flight renewal with the 401 path; a wrapper
  would leave two paths that can overlap after a laptop wakes, which rotation would break.
- **The 401 path renews only with a refresh token, and only if the rejected token is still the
  stored one.** Reason: the iframe fallback needs third-party cookies (SEC-SPA-001 kept
  `offline_access` for that reason), and after a sign-out's revocation the stored user has its access
  token but no refresh token, and `AuthContext` reloads userinfo, which answers `401`; that must not
  start a renewal. A changed stored token means another call already renewed: retry with it.
- **Only a refused grant ends the session** (refined in review): an `ErrorResponse` whose `error`
  is `invalid_grant`, or `login_required` / `interaction_required` / `consent_required` on the
  iframe path. A network error, a timeout, `server_error`, `temporarily_unavailable` or another 5xx
  keeps it. Reason: those say nothing about the refresh token; signing the user out over a blip
  would be worse than failing one call.
- **Lead decision (review, 2026-12-06): the same rule for the automatic timer, a deliberate change
  to SEC-SPA-001.** SEC-SPA-001's `onSilentRenewError` removed the user on any timer error, which
  broke AC-4 whenever the timer started or joined the renewal. The removal now happens inside the
  subclass's shared renewal for every caller, and `onSilentRenewError` only logs. Reason (lead):
  an expired access token is still refused by the APIs, and the next renewal retries.
- **The refused-grant removal runs inside the shared renewal, before it settles** (review). Reason:
  requests waiting in `getAccessToken()` resumed before the 401 caller's `removeUser()` and resent
  the refused token, starting a second refresh with a refused refresh token.
- **Renewal-loop guard: no renewal of a token renewed less than 30 s ago** (review, Important).
  Reason: every renewal raises `userLoaded` → `setUser`, which re-runs the cart effect and
  userinfo with fresh requests that have no `retried` flag; an API refusing every token (a wrong
  audience) chained 401 → refresh → 401 forever. The subclass records the last renewed token before
  the shared promise settles, so no request can 401 on it before the record exists.
- **Token only to the gateway, identity and SPA origins; a missing token deletes the header**
  (review). Reason: an absolute URL to another host must never get the bearer token, and a retry
  whose user was removed must not resend the refused one.
- **Errors are translated at render** (review): `useFetch` keeps the thrown value (`LocalizedError`
  / `fetchFailure` for SPA-owned text; axios errors become translated generic or connection text);
  the checkout, product form and delete dialog keep a `UiMessage`. Reason: text translated when
  caught stays in the old language after a switch, and axios' own message is English. Pre-existing
  state messages in `CouponFormModal`, `AdminCouponsPage` (`actionError`) and `SettingRow`, and the
  chat's error bubble (a transcript entry), were left as they are.
- **`oidc-client-ts ~3.5.0`** (review). Reason: the override relies on `SilentRenewService` calling
  the public `signinSilent()`; recorded as a version hold in memory.
- **A failed renewal that keeps the session is not retried by the 401 path for 30 s** (after the
  lead's e2e run; one window with the loop guard: the 401 path does not renew a token the last
  renewal ended with). Reason: the lead's AC-19 case expects exactly one refresh, and without it
  every wave of refused requests (the cart re-fetch after the failure) started another refresh
  against an identity provider that is down. The token left in place is recorded inside the shared
  renewal, before it settles, like the other outcomes.
- **e2e cases that really redeem a refresh token sign in on their own** (AC-1, AC-2, AC-8, AC-18).
  Reason: OpenIddict rotates refresh tokens and revokes one redeemed twice; several tests redeeming
  the token the setup run saved for every spec could sign later specs out. Refusal and failure cases
  fake the token endpoint and keep the saved session.
- **Fixed a pre-existing chat race the e2e exposed** (`3f8384e`): `ChatPopup` replaced its messages
  with the chat history when it arrived, dropping a message sent meanwhile and the reply streaming
  into it. The history now goes before what is already there. Small and in a file this ticket
  already changes; the renewal itself was right (trace: 401, one refresh, retry 200).
- **Confirmation page reached in-app with `history.pushState` + `popstate`** in the Vietnamese walk.
  Reason: it is reachable only after a checkout, and a reload resets the language; placing a real
  order would change stock and orders.
- **Keep `fetch` for the chat.** Reason: the reply is a streamed body, which axios' XHR adapter
  cannot read incrementally; the fetch adapter's stream mode would rewrite the reader for no gain.
  The chat still uses the shared getter and renewal.
- **userinfo goes through `apiClient`.** Reason: same token, same renewal. Side effect: an expired
  stored user with a working refresh token is renewed while `AuthContext` loads, before the guards run,
  so fewer sign-in redirects; the guards are unchanged.
- **Sign-out awaits a running renewal before revoking.** Reason: otherwise a renewal that finishes
  mid-revocation stores a refresh token nobody revokes (the hazard SEC-SPA-001 guarded with
  `stopSilentRenew()` for the timer only).
- **`stopSilentRenew()` is overridden to refuse new renewals too** (added while implementing).
  Reason: after the await above, a 401 could still start a fresh renewal between the await and the
  revocation; with the flag no renewal starts after sign-out begins, from any caller. Nothing calls
  `startSilentRenew()` again, which matches the timer (the page reloads after sign-out). Only
  `stopSilentRenew` is overridden, not `startSilentRenew`: the base constructor calls the latter
  before subclass fields exist.
- **The cross-tab sign-out awaits a running renewal too**, for the same reason as the local one.
- **Visible-text e2e kept passing by design**: only the OQ-3 strings changed wording, and no
  existing spec matched them.
- **App-wide boundary in `main.tsx`, around `<App />`.** Reason: it then covers the providers and
  `App` itself, not only `Navbar` and `ChatPopup`. It sits outside the router, so it cannot reset on
  navigation; its button reloads. The boundary class is shared with `RouteErrorBoundary`.
- **Text rule for moved strings:** a key that exists and reads correctly keeps its wording (e2e
  match visible text); missing keys get the fallback's text; dead `t('k') || 'English'` fallbacks go.
- **URL constants in `constants/urls.ts`, typed `VITE_*` in `vite-env.d.ts`.** Reason: one place per
  fallback, and `import.meta.env.VITE_*` stops being `any`.
- **Vite proxy fallback → `https://localhost:7000`, comment corrected.** Reason: nothing listens on
  5000 and the AppHost sets no `GATEWAY_URL`; the proxy only matters if `VITE_GATEWAY_URL` is set
  empty.

## Gotchas
- Vite merges `process.env` `VITE_*` over `.env` files (`loadEnv`, vite 8.3.8), so under the AppHost
  the committed `.env`'s `VITE_IDENTITY_URL=…7101` never applied; only runs outside the AppHost used it.
- The SPA's own `.gitignore` does not ignore `.env`; the root `.gitignore:413` does (and keeps
  `.env.example` with `!.env.example`).
- `src/UI/mango-ui/.vite/deps/` is tracked build output too (follow-up, not touched here).
- i18next returns the key itself for a missing key, so `t('k') || 'fallback'` never falls back; the
  product form showed `admin.stock *` and `— common.select —`.
- oidc-client-ts awaits every `userLoaded` handler before a renewal resolves, and requests now wait
  for the renewal: a handler that awaited an `apiClient` call would deadlock. `AuthContext` fires
  `fetchUserInfo()` without awaiting it.
- oidc-client-ts' `_revokeInternal` nulls the refresh token but keeps the (revoked) access token in
  the stored user, then raises `userLoaded`; the userinfo `401` that follows must not renew (it
  doesn't: no refresh token).
- Playwright's navigation waits (`goto` until load, `waitForURL`) reject when a navigation is
  aborted. The guard's sign-in redirect aborts the page load, and the dev build's StrictMode calls
  `login()` twice, aborting the first authorize request; wait on the `/callback` request instead.
- The locale files are CRLF with no trailing newline; a JSON round-trip with `indent=2` and CRLF
  reproduces them byte for byte.

## Open Questions
See `specs/spa-code-quality/open-questions.md` (OQ-1 to OQ-4, decided).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-06
- Agent C of three parallel agents, in its own worktree. Branched
  `refactor/SPA-DEBT-001-spa-code-quality` from `origin/master` `df3db7e`.
- Re-checked every piece of the audit's evidence; the i18n gap is about 70 strings, not 14, with five
  missing keys. Found the AppHost injects only `PORT` and `VITE_IDENTITY_URL` into Vite, and that
  oidc-client-ts 3.5.0 does not de-duplicate `signinSilent`.
- Wrote the spec and plan; stopped for the lead's approval.
- The lead approved the plan and OQ-1 to OQ-4, and asked for AC-14 in e2e (Vietnamese on each main
  screen), for existing e2e selectors to follow the OQ-3 label changes, and for the `UserManager`
  subclass to stay small and well commented. `.vite/deps/` and the root `.gitignore` are left alone.
- Implemented Steps 2-4 in small commits (listed under Links): env, single client and renewal,
  encoded URLs, app-wide boundary, i18n (about 70 strings, 5 missing keys, 3 dead keys removed),
  e2e spec, docs, memory. Lint, build and e2e typecheck pass; `-Check` reports OK. Static ACs ticked
  with evidence; runtime ACs left for the lead's e2e and manual checks. Status back to
  `awaiting_approval` for the lead's review and e2e.
- Lead code review: approve with one Important finding (renewal loop) and nine more. Fixed all ten:
  the 30 s renewal-loop guard; refused-grant-only session end inside the shared renewal, for the
  timer too (lead decision, changes SEC-SPA-001); token origins and stale-header removal; the
  `oidc-client-ts ~3.5.0` hold; preflight comments; render-time error text (`useFetch`,
  `UiMessage`); chat body cancel; `.env.example`; vi wording. New e2e case for the loop, and the
  refused-renewal case now expects exactly one refresh. AC-18 to AC-21 appended. Lint, build, e2e
  typecheck and `-Check` pass.
- Lead e2e run at `450be01`, no `.env`: 68/69 passed under Duende and OpenIddict; the one failure
  is the pre-existing `coupon-limits` 403 (fixed by the lead on `fix/e2e-coupon-limits-admin-stock`,
  not here). Recorded on AC-1, 3, 6, 10, 11, 14, 16, 18 and ticked the fully covered ones.
- Turned the manual ACs into e2e cases (AC-2 timer join, AC-3 protected page, AC-4 aborted token
  request, AC-8 chat 401, AC-19 503 / server_error / temporarily_unavailable, AC-21 language of a
  load error, AC-14 confirmation and delete dialog). Making AC-19's "exactly one refresh"
  deterministic needed a code change: a failed renewal is not retried by the 401 path for 30 s.
  Moved the cases that redeem a refresh token onto their own sign-ins. Typechecked; not yet run.
- Lead rerun at `71383fd`, Duende, no `.env`: 74/77, failures the known `coupon-limits` 403 and two
  new cases. From the traces: the protected-page case's product flow was right (refused refresh,
  silent re-sign-in, `/callback`), but its navigation waits rejected on the redirect's aborted
  navigations (test fix); the chat case's renewal was right (401, one refresh, retry 200 with the new
  token), but `ChatPopup` replaced the sent message and its reply with the chat history that arrived
  later (product fix in `3f8384e`, and the test now finds the reply by text).
- Lead e2e at `4270e62`, no `.env`: 76/77 under Duende and 76/77 under OpenIddict (authority
  `https://localhost:7101`); every case in `spa-code-quality.spec.ts` passed, the one failure being
  the pre-existing `coupon-limits` 403. Recorded on AC-1, 2, 3, 4, 6, 8, 10, 11, 14, 16, 18, 19 and
  21, all ticked. Left open as plain manual checks for the PR reviewer: AC-5 (revocation order when
  signing out with a renewal running) and AC-9's runtime `A/B?C` request. Status stays
  `awaiting_approval`.
