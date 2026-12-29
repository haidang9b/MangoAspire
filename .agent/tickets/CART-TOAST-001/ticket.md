---
id: CART-TOAST-001
kind: feature
status: completed
priority: normal
createdUtc: 2026-12-07T00:00:00Z
updatedUtc: 2026-12-29T13:07:45Z
completedUtc: 2026-12-10T16:24:26Z
tags: [mango-ui, cart, ux, toast]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# CART-TOAST-001 — Bottom-right toast when adding an item to the cart

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/cart-add-toast/`. The problem, acceptance criteria and test plan live there. The
task-by-task plan is `specs/cart-add-toast/plan.md`.

### Backend
None. The toast reacts to the existing `POST /api/carts` result through `CartContext.addToCart`.

### Frontend
- **Components:** new `components/Toast/` (`ToastViewport`, `Toast.css`); `ProductDetailsPage`
  shows a success or error toast after `addToCart`.
- **API client:** none added.
- **State:** a new `ToastContext` (`context/ToastContext.tsx` + `context/ToastContextObject.ts`) and
  `hooks/useToast.ts`, split like `ThemeContext`. `CartContext` is reused unchanged.
- **Types:** `Toast`, `ToastOptions`, `ToastVariant` and `ToastContextType` in
  `context/ToastContextObject.ts`. No backend DTOs change.

### Touchpoints
See the **Files** block of each task in `specs/cart-add-toast/plan.md`.

### Risks and open questions
- The bottom-right corner already holds the chat button, so toasts stack above it and on a higher
  layer than the chat window.
- The SPA has no unit tests. The ACs rest on lint, build, the new e2e spec and one manual theme pass.

## Steps
- [x] **Step 1 — Business analysis and technical planning**
  - [x] Write `specs/cart-add-toast/` (analyze-requirement)
  - [x] Context search: identify backend and frontend touchpoints
  - [x] Write the technical blueprint above (`specs/cart-add-toast/plan.md`)
  - [x] Present clarifying questions to the user
  - [x] Blueprint approved by the user
- [x] **Step 2 — Implementation (full-stack)**
  - [x] ~~Backend slice: command/query, handler, validator, DTOs, route~~ — skipped: SPA-only change
  - [x] ~~Persistence: DbContext configuration and EF Core migration~~ — skipped: SPA-only change
  - [x] Frontend: React UI and api/ client calls (no api/ change: the toast reacts to `addToCart`'s result)
  - [x] ~~Sync TypeScript interfaces with backend DTOs~~ — skipped: no DTO changes
- [x] **Step 3 — Verification and quality**
  - [x] ~~Backend tests written and `dotnet test` passing~~ — skipped: no backend code changes
  - [x] `pnpm lint` and `pnpm build` passing for the SPA
  - [x] ~~Zero compiler warnings (fix-warnings)~~ — skipped: no C# changes
  - [x] E2E tests written: `tests/e2e/tests/cart-toast.spec.ts` (15 tests, typecheck passes)
  - [x] Run the e2e suite against this branch's stack and tick the ACs with its results: spec 15 passed (red first: 14 failed), full suite 96 passed, Duende
  - [x] Final whole-branch review: "with fixes", no Critical. Fixed the resting-pointer pin (Important 1) with a red-first e2e test; placement over the Add to Cart button and screen-reader announcement raised with the user; five minors deferred (listed in the hand-off).
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the implementation (`docs/frontend/components.md` → Toast, `docs/frontend/state-management.md`)
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` (`frontend-spa.md` → Toasts)

## Links
- Branch: `feat/cart-add-toast`
- Commits: `9a737ad` (squash merge of #80)
- PRs: #80
- Files: `src/UI/mango-ui/src/context/ToastContext.tsx`, `context/ToastContextObject.ts`, `hooks/useToast.ts`, `components/Toast/`, `pages/ProductDetailsPage/ProductDetailsPage.tsx`, `App.tsx`, locales; `tests/e2e/tests/cart-toast.spec.ts`
- Docs: `specs/cart-add-toast/`
- Memory: `.agent/memory/domains/frontend-spa.md`

## Decisions
- In-house `ToastProvider` + `useToast()`, not a toast library: no new dependency for one message,
  and the frontend rule says to reuse or add contexts before globals (user approved 2026-12-07).
- Toasts stack above the chat button (`bottom: 104px`, `z-index: 2100` over the chat's 2000) because
  `ChatPopup` already holds the bottom-right corner.
- `ToastProvider` sits inside `BrowserRouter` so a toast action can be a router `<Link>`.
- The quantity is interpolated as `{{quantity}}`, not `{{count}}`, to keep i18next from looking up
  plural keys.

## Gotchas
- A toast's `boundingBox` includes its slide-in transform: measured too early, x is off by up to 24px.
  The e2e waits for `element.getAnimations()` to finish before measuring.
- `toHaveText` on a whole toast includes the View cart link and the ✕; assert on `.toast__message`.
- Timer tests pause `page.clock` from the page's own `Date.now()`: Node's clock can trail the page's,
  and `pauseAt` refuses a time in the past.
- On a 1280×720 window the stack rises over the product page's Add to Cart button (two toasts cover
  most of it). It closes on its own or with ✕; raised with the user as a follow-up choice.
- The browser fires `mouseenter` on an element that appears under a resting pointer. A hover pause
  on `mouseenter` pinned a toast that appeared over the button just clicked; it listens to mouse
  `pointermove` instead.

## Open Questions

## Blockers

## Session Log
### 2026-12-07
- Request: a toast in the bottom-right corner when a shopper adds an item to the cart. Design approved
  in conversation: an in-house provider, success toast with View cart, error toast, stacked above the
  chat button, EN + VI, e2e coverage. Branched `feat/cart-add-toast` from `origin/master` (`4cb7b1c`).
  Wrote `specs/cart-add-toast/`.
- Task 1: wrote `cart-toast.spec.ts` first and ran it red (14 failed, signed-out test passing), then
  the toast system and the page wiring; lint and build clean; spec 15 passed twice. Two test defects
  fixed on the way (whole-toast text, mid-animation box).
- Task 2: full e2e suite 96 passed (Duende). Manual theme pass from screenshots in both themes.
  ACs and non-functional items ticked with evidence. Docs and memory updated.
- Final review (fresh reviewer): "with fixes", no Critical. Fixed Important 1: a toast that
  appeared under the resting pointer got `mouseenter`, never closed and took the next click. New
  test `closes on time when it appears under a resting pointer` failed first (Expected 0, Received 1),
  then passed after moving the pause to mouse `pointermove`; spec 16 passed, full suite 97 passed.
  For the user: the stack covering the Add to Cart button on ~720–860px-tall windows, and a
  screen-reader smoke test of the success announcement.
### 2026-12-29
- #80 merged on 2026-12-10 as `9a737ad`. Ticket completed, spec shipped. Still undecided by the user,
  and not blocking: the stack covering the Add to Cart button on short windows, and the
  screen-reader smoke test.
