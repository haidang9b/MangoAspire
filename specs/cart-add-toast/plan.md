# Add-to-cart toast Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show a toast in the bottom-right corner, above the chat button, after every Add to Cart on the product details page: success with a View cart link, or an error.

**Architecture:** A `ToastProvider` context holds the list of toasts and renders a fixed `ToastViewport`. Each toast runs its own timer, which pauses on hover or focus. `ProductDetailsPage` calls `useToast().showToast(...)` with the boolean that `CartContext.addToCart` already returns. Nothing changes outside the SPA and the e2e suite.

**Tech Stack:** React 19, TypeScript strict, react-router 7, react-i18next, plain CSS with the theme's variables, Playwright 1.65 (`page.clock`, `page.route`).

**Spec:** `specs/cart-add-toast/` (`spec.md`, `acceptance-criteria.md`, `test-plan.md`)

## Global Constraints

- No new npm dependency, in `src/UI/mango-ui` or `tests/e2e`. Use pnpm, never npm.
- TypeScript strict, no `any`, `import type` for type-only imports, `@/` alias in the SPA.
- Every user-facing string goes through i18next, with keys in both `locales/en` and `locales/vi`.
- Success toast: 3000 ms. Error toast: 5000 ms. At most 3 toasts at once. Newest at the bottom.
- Viewport: `position: fixed; right: 30px; bottom: 104px; z-index: 2100`, width `min(360px, calc(100vw - 32px))`. At `max-width: 480px`, `left: 16px; right: 16px; width: auto`.
- Success toasts get `role="status"`, error toasts `role="alert"`. The close button's `aria-label` is `t('common.close')`.
- Copy, exactly:
  - EN: `cart.addedToast` = `Added {{quantity}} × {{name}} to your cart`, `cart.addFailedToast` = `Couldn't add to cart, please try again.`, `cart.viewCart` = `View cart`
  - VI: `cart.addedToast` = `Đã thêm {{quantity}} × {{name}} vào giỏ hàng`, `cart.addFailedToast` = `Không thể thêm vào giỏ hàng, vui lòng thử lại.`, `cart.viewCart` = `Xem giỏ hàng`
- Verify the SPA with `pnpm --dir src/UI/mango-ui lint` and `build`. There is no frontend unit runner.
- The e2e spec runs against the AppHost on this branch (SPA `http://localhost:5173`, gateway `https://localhost:7000`). Only the lead starts the AppHost.

## Review Focus

1. **Product names with markup or great length.** `Tom & Jerry <b>Mango</b>` must show as typed, not as bold text, and a 150-character name must wrap inside the toast and stay within the window. Pinned in Task 1, test `renders an odd product name as plain text inside the toast`.
2. **A new toast must not restart an older toast's timer.** Re-rendering the list must leave the first toast's timer alone. This breaks if the timer effect depends on an unstable callback. Pinned in Task 1, test `keeps each toast on its own timer`.
3. **Leaving the page while a toast shows.** The toast stays and still closes on time. Pinned in Task 1, test `keeps the toast and its timer across navigation`.
4. **Switching theme while a toast shows.** Colours follow the CSS variables. Covered by the Manual theme pass in Task 2.

---

### Task 1: Toast system and Add to Cart toasts

**Files:**
- Create: `tests/e2e/tests/cart-toast.spec.ts`
- Create: `src/UI/mango-ui/src/context/ToastContextObject.ts`
- Create: `src/UI/mango-ui/src/context/ToastContext.tsx`
- Create: `src/UI/mango-ui/src/hooks/useToast.ts`
- Create: `src/UI/mango-ui/src/components/Toast/ToastViewport.tsx`, `Toast.css`, `index.ts`
- Modify: `src/UI/mango-ui/src/hooks/index.ts` (export `useToast`)
- Modify: `src/UI/mango-ui/src/App.tsx` (`<ToastProvider>` directly inside `<BrowserRouter>`, wrapping `<div className="app">`)
- Modify: `src/UI/mango-ui/src/pages/ProductDetailsPage/ProductDetailsPage.tsx:32-38` (`handleAddToCart`)
- Modify: `src/UI/mango-ui/src/locales/en/translation.json`, `src/UI/mango-ui/src/locales/vi/translation.json` (`cart` block)

**Interfaces:**
- Produces, in `context/ToastContextObject.ts`:
  - `type ToastVariant = 'success' | 'error'`
  - `interface ToastAction { label: string; to: string }`
  - `interface ToastOptions { message: string; variant?: ToastVariant; action?: ToastAction }`, where `variant` defaults to `'success'`
  - `interface Toast { id: number; message: string; variant: ToastVariant; action?: ToastAction }`
  - `interface ToastContextType { showToast: (options: ToastOptions) => void; dismissToast: (id: number) => void }`
  - `const TOAST_DURATION_MS: Record<ToastVariant, number> = { success: 3000, error: 5000 }`, `const MAX_TOASTS = 3`
  - `const ToastContext = createContext<ToastContextType | undefined>(undefined)`
- Produces: `ToastProvider({ children }: { children: ReactNode })` in `context/ToastContext.tsx`; `useToast(): ToastContextType` in `hooks/useToast.ts`, which throws `'useToast must be used inside <ToastProvider>'` outside it; `ToastViewport({ toasts, onDismiss }: { toasts: Toast[]; onDismiss: (id: number) => void })` in `components/Toast/`.
- DOM contract the e2e relies on: `.toast-viewport` (always rendered), one `.toast.toast--success` / `.toast.toast--error` per toast with its role, a `<Link>` named by the action label, and a `<button>` named `Close` / `Đóng`.

- [ ] **Step 1: Write the failing e2e spec `tests/e2e/tests/cart-toast.spec.ts`**

  Header comment: `// CART-TOAST-001: specs/cart-add-toast/acceptance-criteria.md`. Imports: `test`, `expect` from `../support/fixtures`; `env`, `storageStatePath` from `../support/env`; `emptyCart`, `findProductInStock`, `type Product` from `../support/api`. Module helpers:

  ```ts
  const spaOrigin = new URL(env.spaUrl).origin;
  const cors = { 'access-control-allow-origin': spaOrigin };
  const addedText = (quantity: number, name: string) => `Added ${quantity} × ${name} to your cart`;
  const failedText = "Couldn't add to cart, please try again.";
  // Answers POST /api/carts with `body` (or `status`), so the cart service is never called.
  async function answerAddToCart(page: Page, answer: { status?: number; body?: unknown }): Promise<void>
  // page.goto(`/product/${encodeURIComponent(product.id)}`), then waits for the Add to Cart button.
  async function openProduct(page: Page, product: Product): Promise<void>
  // Pauses the page clock one second ahead, so timers fire only on page.clock.runFor.
  async function pauseClock(page: Page): Promise<void>  // install() must run before goto
  ```

  `answerAddToCart` routes `` `${env.gatewayUrl}/api/carts` ``, falls back for anything but `POST`, and fulfils with `cors` headers and `contentType: 'application/json'`. `pauseClock` reads the page's own time with `await page.evaluate(() => Date.now())` and calls `page.clock.pauseAt(pageNow + 1000)`. Node's clock can be behind the page's after a slow load, and `pauseAt` refuses a time in the past.

  `describe('add-to-cart toast, signed in')` uses `test.use({ storageState: storageStatePath('customer') })`. `beforeEach` gets `product = await findProductInStock(await gateway('customer'), 4)` and calls `emptyCart(…, 'customer')`. `afterEach` calls `emptyCart` again. Tests, with `toast = page.locator('.toast')`:

  | Test | Setup and action | Assertions |
  |---|---|---|
  | `confirms the add with a toast above the chat button` (AC-1, AC-8) | real cart; fill `getByLabel('Quantity')` with `2`, click Add to Cart | `getByRole('status').filter({ hasText: addedText(2, product.name) })` visible; toast box bottom `<` `.chat-toggle-btn` box top; `viewport.width - (box.x + box.width)` `<= 40` |
  | `opens the cart from the toast` (AC-2) | real cart, add 1 | click `getByRole('link', { name: 'View cart' })` inside the toast → `toHaveURL(/\/cart$/)`, `toast` `toHaveCount(0)` |
  | `reports a refused add` (AC-3) | `answerAddToCart({ body: { isError: true, errorMessage: 'refused', data: false } })` | `getByRole('alert').filter({ hasText: failedText })` visible; `.toast--success` count 0 |
  | `reports a failed request` (AC-3) | `answerAddToCart({ status: 503 })` | same as above |
  | `closes on the close button` (AC-4) | add 1 | click toast's `getByRole('button', { name: 'Close' })` → `toast` count 0 |
  | `closes on its own after 3 s or 5 s` (AC-5) | `clock.install()`, open, `pauseClock`; success add | `runFor(2999)` visible, `runFor(1)` count 0; then refused add: `runFor(4999)` visible, `runFor(1)` count 0 |
  | `pauses while hovered or focused` (AC-6) | paused clock, add 1 | `toast.hover()`, `runFor(10_000)` visible; `page.mouse.move(0, 0)`, `runFor(2999)` visible, `runFor(1)` gone. Add again, focus the View cart link, `runFor(10_000)` visible; focus the Add to Cart button, `runFor(3000)` gone |
  | `stacks at most three toasts, newest at the bottom` (AC-7) | paused clock, `answerAddToCart({ body: { isError: false, data: true } })`; quantities 1–4, waiting for the button to be enabled between clicks | `page.locator('.toast-viewport .toast')` `toHaveText([addedText(2,n), addedText(3,n), addedText(4,n)])` |
  | `keeps each toast on its own timer` (Review Focus 2) | paused clock, faked success; add 1, `runFor(2000)`, add 2 | `runFor(1000)`: only `addedText(2, n)` left; `runFor(2000)`: count 0 |
  | `fits a narrow window` (AC-9) | `setViewportSize({ width: 375, height: 740 })`, add 1 | box `x` within 1px of 16, `width` within 1px of 343, bottom `<` chat button top |
  | `draws over the open chat window` (AC-10) | click `.chat-toggle-btn`, wait for `.chat-window`, add 1 | `.toast-viewport` `toHaveCSS('z-index', '2100')`; the toast's Close click succeeds and count becomes 0 |
  | `speaks Vietnamese` (AC-11) | after opening, `nav.navbar select` with `option[value="vi"]` → `selectOption('vi')`; real add 1, then a refused add | status text `Đã thêm 1 × ${n} vào giỏ hàng`, link `Xem giỏ hàng`, button `Đóng`; alert text `Không thể thêm vào giỏ hàng, vui lòng thử lại.` |
  | `renders an odd product name as plain text inside the toast` (Review Focus 1) | route `GET` `` `${env.gatewayUrl}/api/products/${encodeURIComponent(product.id)}` `` to the real product (`route.fetch()`, then fulfil with the changed body and `cors`) with `name: 'Tom & Jerry <b>Mango</b> ' + 'x'.repeat(130)`; faked add success | the status toast contains that exact string as text; `toast.locator('b')` count 0; toast box right edge `<=` viewport width and width `<= 360` |
  | `keeps the toast and its timer across navigation` (Review Focus 3) | paused clock, add 1, click `page.locator('.back-link')` ("← Back to Products") | URL is `/`, toast still visible; `runFor(3000)` → count 0 |

  Separately, `describe('add-to-cart toast, signed out')` uses no storage state. `test('starts sign-in and shows no toast')` (AC-12) gets the product with an anonymous gateway client, records `POST /api/carts` requests via `page.on('request')`, clicks Add to Cart, then `page.waitForURL(url => url.origin !== spaOrigin)`. Assert that no POST was recorded.

- [ ] **Step 2: Typecheck the spec**

  Run: `pnpm --dir tests/e2e typecheck`
  Expected: exit 0.

- [ ] **Step 3: Run it red against the AppHost on this branch (lead only)**

  Start the AppHost and the readiness probe as in memory `lead-e2e-runner-gotchas`. Then run `cmd /c "pnpm --dir tests/e2e exec playwright test tests/cart-toast.spec.ts --no-deps > %TEMP%\cart-toast-red.log 2>&1"`.
  Expected: every signed-in test fails waiting for `.toast` or the role locator. `starts sign-in and shows no toast` passes, because that behaviour already exists.

- [ ] **Step 4: Add the toast context, hook and viewport**

  `ToastContextObject.ts` holds exactly the Interfaces block. In `ToastProvider`:
  - Toasts live in `useState<Toast[]>`, and ids come from a `useRef` counter.
  - `showToast` appends `{ variant: 'success', ...options, id }` and keeps the last `MAX_TOASTS` with `.slice(-MAX_TOASTS)`.
  - `dismissToast` filters by id.
  - Both go through `useCallback`, and the value through `useMemo`.
  - The provider renders `{children}<ToastViewport toasts={toasts} onDismiss={dismissToast} />`.

  `useToast` copies `hooks/useCart.ts`.

  `ToastViewport` renders `<div className="toast-viewport">` with one `ToastItem` per toast, keyed by `id`. `ToastItem` is a non-exported component in the same file:
  - It keeps `hovered` and `focused` booleans. `onBlur` clears `focused` only when `!e.currentTarget.contains(e.relatedTarget as Node | null)`.
  - It runs `useEffect(() => { if (hovered || focused) return; const timer = window.setTimeout(() => onDismiss(id), TOAST_DURATION_MS[variant]); return () => window.clearTimeout(timer); }, [hovered, focused, id, variant, onDismiss])`.
  - It renders `role={variant === 'error' ? 'alert' : 'status'}`, the message in `<p className="toast__message">`, the optional `<Link className="toast__action" to={action.to} onClick={() => onDismiss(id)}>`, and `<button type="button" className="toast__close" aria-label={t('common.close')}>✕</button>`.

  `Toast.css`:
  - Viewport values from Global Constraints, `display: flex; flex-direction: column; gap: 10px; pointer-events: none`.
  - `.toast`: `pointer-events: auto`, `background: var(--card-bg)`, `color: var(--text-main)`, `border: 1px solid var(--border-color)`, `border-left: 4px solid var(--accent-green)`, `border-radius: 12px`, a shadow, `overflow-wrap: anywhere`, and a 200 ms slide-in from the right.
  - `.toast--error { border-left-color: var(--accent-red) }`.
  - `@media (prefers-reduced-motion: reduce) { .toast { animation: none } }`, plus the 480px rule.

  `index.ts` re-exports `ToastViewport`.

- [ ] **Step 5: Wire the provider, the page and the strings**

  In `App.tsx`, `ToastProvider` goes directly inside `BrowserRouter`. In `ProductDetailsPage`, `handleAddToCart` keeps `const added = await addToCart(product.id, quantity)`, then `setAdding(false)`, then:
  - success: `showToast({ message: t('cart.addedToast', { quantity, name: product.name }), action: { label: t('cart.viewCart'), to: ROUTES.CART } })`
  - failure: `showToast({ message: t('cart.addFailedToast'), variant: 'error' })`

  Add the three keys after `cart.loadFailed` in both locale files, with the exact copy from Global Constraints.

- [ ] **Step 6: Lint and build**

  Run: `pnpm --dir src/UI/mango-ui lint` and `pnpm --dir src/UI/mango-ui build`
  Expected: lint reports no problems. Build ends with `✓ built in`. No new TypeScript errors.

- [ ] **Step 7: Run the spec green (lead only)**

  Run: the same command as Step 3, logging to `cart-toast-green.log`.
  Expected: `15 passed`. Vite hot-reloads the SPA, so the AppHost from Step 3 can stay up.

- [ ] **Step 8: Commit**

  ```bash
  git add tests/e2e/tests/cart-toast.spec.ts src/UI/mango-ui/src
  git commit -m "feat(mango-ui): toast in the bottom-right after add to cart (CART-TOAST-001)"
  ```
  The message body lists the toast system and the page wiring, and ends with the repo's Co-Authored-By line.

### Task 2: Regression run, evidence and completion

**Files:**
- Modify: `specs/cart-add-toast/acceptance-criteria.md` (tick ACs with evidence), `specs/cart-add-toast/spec.md` (Status stays `approved` until merge)
- Modify: `.agent/tickets/CART-TOAST-001/ticket.md` (steps, Links, Gotchas, Session Log)
- Modify: `.agent/memory/domains/frontend-spa.md` (a Key-facts bullet: the toast system and where it sits next to the chat button)
- Modify: `docs/frontend/state-management.md` (add `ToastContext` beside the cart and theme contexts), only if it lists the contexts

**Interfaces:**
- Consumes: Task 1's commit and the test names in `cart-toast.spec.ts`.

- [ ] **Step 1: Run the full e2e suite on this branch (lead only)**

  Run: `cmd /c "pnpm --dir tests/e2e test > %TEMP%\cart-toast-full.log 2>&1"`
  Expected: the same pass count as `origin/master` plus 15. Any failure outside `cart-toast.spec.ts` must also fail on `origin/master`, for example the known `coupon-limits` 403 if that fix hasn't merged. Name it in the ticket.

- [ ] **Step 2: Do the manual theme pass**

  Show one success toast and one error toast in each theme (navbar theme toggle). Expected: the text is readable, the green and red edges are visible, and the colours change while a toast is showing (Review Focus 4). Record the result under Theme with the date.

- [ ] **Step 3: Gather the source evidence**

  Run:
  - `git diff origin/master -- src/UI/mango-ui/package.json tests/e2e/package.json`. Expected: empty (Performance).
  - `grep -rn "dangerouslySetInnerHTML" src/UI/mango-ui/src/components/Toast src/UI/mango-ui/src/context/Toast*`. Expected: no output (Security).
  - `grep -n "prefers-reduced-motion" src/UI/mango-ui/src/components/Toast/Toast.css`. Expected: one line (Accessibility).
  - A key-parity check: `node -e` comparing `Object.keys(cart)` in both locale files. Expected: `parity ok` (AC-11).

- [ ] **Step 4: Tick the ACs and close out the docs**

  Tick each AC and non-functional item, with an indented `- Evidence:` naming its test in backticks plus the run's `N passed` line, or the command and its output line. Then:
  - Fill the ticket's Links (commits) and Gotchas, and check off Steps 2–4 that are done.
  - Add the memory bullet and the docs line.
  - Run `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`. Expected: `harness check: OK`.

- [ ] **Step 5: Commit**

  ```bash
  git add specs/cart-add-toast .agent docs
  git commit -m "docs(cart-toast): evidence, memory and docs for CART-TOAST-001"
  ```
