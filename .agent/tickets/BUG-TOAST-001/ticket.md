---
id: BUG-TOAST-001
kind: bug
status: in_progress
priority: high
createdUtc: 2026-12-29T16:25:00Z
updatedUtc: 2026-12-30T15:30:00Z
completedUtc: null
tags: [mango-ui, toast, cart, e2e]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# BUG-TOAST-001 — Toasts cover the Add to Cart button on laptop windows, so repeated clicks are lost

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/toast-placement/` — the failure, the acceptance criteria for the fix and the test plan live
there.

### Repro
Stack up, signed in as the customer, 1280×720 window, product "Chicken Seekh Kebab": click the middle of
**Add to Cart** four times, 0.45 s apart. Expected 4 adds, observed 1. As a command:
`pnpm --dir tests/e2e exec playwright test cart-toast.spec.ts --timeout 25000 -g "stacks at most three|own timer"`
-> 2 failed, `<p class="toast__message">` "intercepts pointer events".

### Root cause
The toast area has a fixed place that was only checked against the chat button, not against the pages under
it.

1. `src/UI/mango-ui/src/components/Toast/Toast.css:3-13` fixes the area to the bottom-right corner:
   `right: 30px; bottom: 104px`, up to 360px wide. At 1280×720 its toasts fill x 890-1250, upwards from
   y 616.
2. `src/UI/mango-ui/src/pages/ProductDetailsPage/ProductDetailsPage.css`: the two-column
   `.product-details__container` puts **Add to Cart** in the right column, at x 967-1231 and y 515-565, or
   541-591 with a longer description. The two areas overlap.
3. `Toast.css`, `.toast { pointer-events: auto }`: a toast takes the clicks, so the button under it never
   gets them.

Proof:
- Only the position decides. With CSS injected by the probe and nothing else changed, 1 of 4 clicks counts
  at the bottom right, 4 of 4 at the bottom left and at the top right.
- It explains when the bug does not happen: at 1920×950 the areas don't meet. At 1280×720 a one-line toast
  starts at y 541 and misses a button centred at y 540, so 25 of 34 products survive a second click.
- Ruled out: a later code change (no SPA style changed since the toast shipped in #80), and the tests'
  paused clock (the loss happens with a real clock and mouse).

Why the tests did not catch it: `cart-toast.spec.ts` opens the first product in stock. On 2026-12-10 that
product's button was clicked at y 540, one pixel above the toast, and later toasts leave a 10px gap there.
Every e2e run buys stock; once the first five products sold out, the tests moved to one with a longer name.

### Fix
Move `.toast-viewport` for windows wider than 900px, to the bottom-left corner (OQ-1, OQ-2), 30px from the left
and bottom edges. Narrower windows keep their place.
Files: `Toast.css`, the comment in `ToastViewport.tsx`, `docs/frontend/components.md`, the frontend memory.

### Regression test
`tests/e2e/tests/cart-toast.spec.ts`: no toast overlaps the main button in four laptop windows, and four
real mouse clicks give four adds. A faked product with a fixed long name replaces the first one in stock.

### Risks and open questions
- Decided on 2026-12-30: bottom left (OQ-1), only above 900px (OQ-2).
- On phones a toast still covers the quantity buttons for 3 seconds; out of scope, noted in the spec.

## Steps
- [x] **Step 1 — Reproduce and diagnose**
  - [x] Build a command that goes red on the reported symptom, and minimise it (diagnose-bug, phases 1-2)
  - [x] Prove the root cause (diagnose-bug, phases 3-4)
  - [x] Write `specs/<slug>/` (analyze-requirement)
  - [x] Write the fix plan above
  - [x] Fix plan approved by the user (2026-12-30: "Bottom left")
- [x] **Step 2 — Fix**
  - [x] Add a regression test and watch it fail on the unfixed code (tdd): 14 failed, 15 passed; the click test got 1 add of 4
  - [x] Implement the fix in the affected slice(s); the regression test passes: 36 passed
  - [x] Search for the same mistake elsewhere and report what turns up: the chat button on small windows, not fixed here (Session Log)
- [x] **Step 3 — Verification and quality**
  - [x] Affected `dotnet test` / `pnpm lint`+`build` passing: lint and build exit 0; full e2e suite 139 passed (Duende)
  - [x] ~~Zero compiler warnings (fix-warnings)~~ — skipped: no .NET code changed
  - [x] No Critical review findings (code-review): none; two warnings, both fixed
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the fix, if applicable: `components.md`, `state-management.md`, `tests/e2e/README.md`
  - [x] Conventional commit created
  - [x] Promote the root cause below to `.agent/memory/domains/`, if non-obvious
  - [ ] Merge the PR; then `completed`, and the spec `shipped`

## Links
- Branch: `fix/BUG-TOAST-001-toast-covers-button` (from `origin/master` at `dab33b3`)
- Commits: `a9e85d5` (spec), `a888376` (fix)
- PRs:
- Files: `src/UI/mango-ui/src/components/Toast/Toast.css`, `tests/e2e/tests/cart-toast.spec.ts`
- Docs: `specs/toast-placement/`, `docs/frontend/components.md`, `docs/frontend/state-management.md`
- Memory: `.agent/memory/domains/frontend-spa.md`

## Decisions
- The new place applies above 900px only (OQ-2, the user, 2026-12-30). The breakpoint is the pages' own: up to
  900px they have one column, and the bottom-left corner covers their main button.
- The tests fake the product and the add. One test still adds to the real cart, because no other e2e test
  clicks **Add to Cart** against the real service.
- The "over the open chat window" test now runs at 375px: on a desktop the two no longer overlap.
## Gotchas
- Playwright's `click()` waits for a covered button, so a lost click shows up as a timeout. Use
  `page.mouse.click(x, y)` to see what a shopper gets.
- Measuring straight after the button appears is too early: the fonts load later and move it by up to 27px.

## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-29
- Reproduced, root cause proven, four positions measured on five pages and seven window sizes with a
  throwaway probe outside the repo. `src/` unchanged. Spec written; waiting for OQ-1 and approval.

### 2026-12-30
- The user approved the plan with the bottom-left corner (OQ-1). AC-7 added for the position. Step 2 started.
- Same mistake elsewhere: one, not fixed here. The SPA's chat button is fixed too. It covers nothing on the
  desktop sizes, but a corner of **Add to Cart** at 768x1024 and 375x740, and of **Proceed to Checkout** at
  375x740. It was so before this ticket, and the spec leaves the chat button out.
  The modal covers the page on purpose; Mango.Web's only fixed element is its own chat button.
- Code review: nothing Critical. It found that the bottom-left corner covers the main buttons from 481 to about
  780px wide; measured, confirmed, and put to the user as OQ-2. Its test findings are fixed: both sides of the
  480px breakpoint, no pass without a toast, waits on state instead of time, no need for stock.
- `sync-agent-harness.ps1 -Check` without `-Category` crashes on this machine: `Links` and `Facts` walk into
  `.claude/worktrees/EVAL-REVIEW-001/**/node_modules`. Both pass on a clean copy of this tree.
