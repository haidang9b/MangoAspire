---
id: LOW-STOCK-001
kind: feature
status: awaiting_approval
priority: normal
createdUtc: 2026-12-04T00:00:00Z
updatedUtc: 2026-12-04T00:00:00Z
completedUtc: null
tags: [products, mango-ui, settings, inventory]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# LOW-STOCK-001 — Low-stock bar chart and typed store settings

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/low-stock-view/`. The problem, acceptance criteria and test plan live there. The
task-by-task plan is `specs/low-stock-view/plan.md`.

### Backend
- **Slice:** `Products.API`, in `Features/Settings/` (`GetSettings`, `UpdateSetting`) and
  `Features/Products/GetStockLevels.cs`.
- **Command/Query + Handler:**
  - `GetSettings.Query` returns `ResultModel<List<SettingDto>>`.
  - `UpdateSetting.Command` returns `ResultModel<SettingDto>`.
  - `GetStockLevels.Query` returns `ResultModel<StockLevelsDto>`.
- **Validator:** `UpdateSetting`: `Key` not empty and max 100; `Value` not null and max 500.
  Parsing against the setting's type happens in the handler, because it needs the stored row.
- **Route:** `GET /api/settings`, `PUT /api/settings`, `GET /api/products/stock-levels`. The
  gateway routes `/api/settings/{**catch-all}` to `products-cluster`.
- **Persistence:** a new `settings` table (`key` PK, `value`, `value_type`), seeded
  `inventory.reorder_threshold = 10` (`Integer`). EF Core migration `AddSettings`.
- **Integration events:** none. `settings` stays out of the Debezium include list.

### Frontend
- **Components:** `pages/AdminInventoryPage/` (with `StockBarChart`), `pages/AdminSettingsPage/`
  (with `SettingRow`). All admin pages are lazy-loaded.
- **API client:** `api/settingsApi.ts`, plus `productsApi.fetchStockLevels`.
- **State:** `useFetch` (the inventory page uses `ttl: 0`); `AuthContext` through `AdminRoute`.
- **Types:** `types/setting.ts`; `StockLevel` and `StockLevels` in `types/product.ts`.

### Touchpoints
See the **Files** block of each task in `specs/low-stock-view/plan.md`.

### Risks and open questions
- `PUT /api/settings` is unauthenticated at the service, like every other `Products.API` write.
  Out of scope by agreement.
- The SPA pages have no automated tests; their ACs rest on lint, build and a manual pass.

## Steps
- [ ] **Step 1 — Business analysis and technical planning**
  - [x] Write `specs/low-stock-view/` (analyze-requirement)
  - [x] Context search: identify backend and frontend touchpoints
  - [x] Write the technical blueprint above (`specs/low-stock-view/plan.md`)
  - [x] Present clarifying questions to the user
  - [ ] Blueprint approved by the user
- [ ] **Step 2 — Implementation (full-stack)**
  - [ ] Backend slice: command/query, handler, validator, DTOs, route
  - [ ] Persistence: DbContext configuration and EF Core migration
  - [ ] Frontend: React UI and api/ client calls
  - [ ] Sync TypeScript interfaces with backend DTOs
- [ ] **Step 3 — Verification and quality**
  - [ ] Backend tests written and `dotnet test` passing
  - [ ] `pnpm lint` and `pnpm build` passing for the SPA
  - [ ] Zero compiler warnings (fix-warnings)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` with the implementation
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `worktree-feat-low-stock-view` (worktree `.claude/worktrees/feat-low-stock-view`)
- Commits:
- PRs:
- Files:
- Docs:
- Memory:

## Decisions
- Store-wide threshold in a general, typed key/value `settings` table in `Products.API`, not a
  new service and not per product (user, 2026-12-04).
- Admin pages are lazy-loaded to keep the main chunk under Vite's 500 kB warning (494.11 kB
  baseline) (user, 2026-12-04).
- Settings errors are translated in the SPA by key, then by type, falling back to the server's
  text (user, 2026-12-04).
- Low stock means strictly below the threshold. Number parsing is invariant with no thousands
  separators, so `"2,5"` is rejected rather than read as 25.

## Gotchas
- `GlobalExceptionHandler` returns HTTP 400 with a `ResultModel<string>` body for
  `DataVerificationException`, not ProblemDetails as `AGENTS.md` states.
- The `@/pages` barrel must not re-export a lazy page, or the static import keeps it in the main
  chunk.

## Open Questions

## Blockers

## Session Log
### 2026-12-04
- Brainstormed with the user; spec approved; builder check run, and its two open questions
  answered by the user.
- Baseline in the worktree: solution builds with 108 distinct warning lines; `Products.API.Tests`
  13/13 pass; SPA lint passes; main chunk 494.11 kB.
