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
  - [x] Blueprint approved by the user
- [x] **Step 2 — Implementation (full-stack)**
  - [x] Backend slice: command/query, handler, validator, DTOs, route
  - [x] Persistence: DbContext configuration and EF Core migration
  - [x] Frontend: React UI and api/ client calls
  - [x] Sync TypeScript interfaces with backend DTOs
- [ ] **Step 3 — Verification and quality**
  - [x] Backend tests written and `dotnet test` passing
  - [x] `pnpm lint` and `pnpm build` passing for the SPA
  - [x] ~~Zero compiler warnings (fix-warnings)~~ — skipped: the repo's rule is "no new warnings", not zero; the solution build has the same 108 distinct warning lines as the baseline
  - [x] E2E tests written: `tests/e2e/tests/low-stock.spec.ts` (17 tests, typecheck passes)
  - [x] Run the e2e suite against this branch's stack and tick AC-16 to AC-21 and Accessibility with its results: 30 passed
  - [x] Final whole-branch review: "with fixes", no Critical. Fixed the lazy-route error boundary and the threshold-line contrast in `849053b`; nine minors deferred (listed in the hand-off).
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the implementation
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `worktree-feat-low-stock-view` (worktree `.claude/worktrees/feat-low-stock-view`)
- Commits: `88da3d0` (spec), `e435d64`, `ec15bad`, `ce182d5`, `9bbe609` (backend), `62d0aa1`, `e99d8a7`, `399a632` (SPA), `f2db731` (format)
- PRs: branch pushed as `origin/feat/low-stock-view`; PR to be opened from https://github.com/haidang9b/MangoAspire/pull/new/feat/low-stock-view
- Files: see the Files blocks in `specs/low-stock-view/plan.md`
- Docs: `docs/infrastructure/database-schema.md` (Store settings)
- Memory: `.agent/memory/domains/frontend-spa.md` (Lazy admin routes)

## Decisions
- Store-wide threshold in a general, typed key/value `settings` table in `Products.API`, not a
  new service and not per product (user, 2026-12-04).
- Admin pages are lazy-loaded to keep the main chunk under Vite's 500 kB warning (494.11 kB
  baseline) (user, 2026-12-04).
- Settings errors are translated in the SPA by key, then by type, falling back to the server's
  text (user, 2026-12-04).
- Low stock means strictly below the threshold. Number parsing is invariant with no thousands
  separators, so `"2,5"` is rejected rather than read as 25.
- `/api/settings` (GET and PUT) is admin-only: JWT bearer in `Products.API` plus the shared
  `Admin` policy (`mango` scope and admin role) from `Mango.Infrastructure`. The user chose this
  when asked to fix all code-review findings, 2026-12-05. Stock levels and the catalogue stay
  public. The branch first carried its own copy of the policy; merging master's COUPON-ADMIN-001,
  which moved the policy into `Mango.Infrastructure`, replaced it with the shared one.

## Gotchas
- `GlobalExceptionHandler` returns HTTP 400 with a `ResultModel<string>` body for
  `DataVerificationException`, not ProblemDetails as `AGENTS.md` states.
- The `@/pages` barrel must not re-export a lazy page, or the static import keeps it in the main
  chunk.
- After lazy-loading, shared admin styles ship only with the pages that import them. They now live
  in `pages/admin-shared.css`, which every admin page imports, or a direct visit renders unstyled.
- `Products.API` needs `ServiceUrls__IdentityApp` (AppHost and Docker Compose) now that
  `/api/settings` validates tokens; without it every settings call is 401.
- `dotnet ef` run from the repo root picks `docker-compose.dcproj` as the startup project; pass
  `--startup-project src/Services/Products.API`.
- New `.cs` files need a UTF-8 BOM (`.editorconfig` CHARSET). `dotnet format --verify-no-changes`
  already fails on master for about 25 older files, so check only the files you touch, with
  `--include`.
- The AppHost uses fixed host ports and fixed named volumes (`mango-postgres-data`), so a second
  AppHost from a worktree collides with a running one or shares its database.

## Open Questions

## Blockers

## Session Log
### 2026-12-04
- Brainstormed with the user; spec approved; builder check run, and its two open questions
  answered by the user.
- Baseline in the worktree: solution builds with 108 distinct warning lines; `Products.API.Tests`
  13/13 pass; SPA lint passes; main chunk 494.11 kB.
- Implemented Tasks 1–8 inline (plan `specs/low-stock-view/plan.md`). Results:
  - Solution build: same 108 warning lines as the baseline, none new.
  - `dotnet test MangoAspire.sln`: 287 passed, 0 failed (Products.API.Tests 42).
  - `dotnet format` is clean for every branch `.cs` file.
  - SPA lint passes. Build: main chunk 294.31 kB, three admin chunks.
- Live check without the AppHost, because the user's Aspire containers were running on the same
  fixed ports and volumes: a throwaway Postgres plus `Products.API` and `Mango.Gateway` run
  directly. Confirmed:
  - the migration and its seed;
  - both endpoints through the gateway;
  - the 400 `ResultModel` bodies;
  - normalisation of `" 007 "` to `"7"`;
  - the strictly-below flag on Npgsql, computed in two SQL commands.
- Still manual: AC-16 to AC-21 and Accessibility, which need the SPA with a signed-in admin.
- Merged `origin/master` (`3a19370`, CHECKOUT-HEALTH-001) into the branch as `c7735f5`.
  - Took master's `RouteErrorBoundary`, `App.tsx` shell and pages barrel, and dropped this
    branch's duplicate boundary and its strings.
  - Re-added Inventory and Settings as lazy routes.
  - Merged tree: no new warnings; 299 tests pass across 8 projects; SPA lint and build pass.
- Added `tests/e2e/tests/low-stock.spec.ts`: 17 Playwright tests covering AC-1, 3, 4, 10, 12, 13
  and 15–21, plus Review Focus 3, 4 and 5. `pnpm --dir tests/e2e typecheck` and `playwright test
  --list` pass. Not run: the stack on the fixed ports (5173, 7000, 5435, 15672, 8083) belonged to
  another worktree's AppHost (`feat-coupon-admin`), so this branch's AppHost could not start
  beside it.
- Pushed to `origin/feat/low-stock-view`. `gh` is not installed, so the PR is opened by hand
  (body prepared from the repo template).
- Ran the e2e suite against this branch's AppHost (containers `*-1cecd215`, shared
  `mango-postgres-data`): `pnpm --dir tests/e2e test` -> 30 passed (40.4 s), including all 17
  new tests.
  - Failure check: deleting the "Low stock" label made the label test fail; restoring it made it
    pass.
  - The threshold was restored to 10.
  - Ticked AC-16 to AC-21 and Accessibility. Label contrast: 8.69:1 dark, 6.57:1 light.
  - Stopped the AppHost and its containers afterwards. Identity.API rotated its dev signing key
    during the run; the committed key file was restored and the generated one removed.
### 2026-12-05
- `/code-review` on the branch returned "changes". Its one Critical finding was the
  unauthenticated `/api/settings`; the user asked to fix all findings.
  - Auth: `Products.API` now validates JWTs and applies the `Admin` policy to `/api/settings`. The
    AppHost and Docker Compose pass `ServiceUrls__IdentityApp`.
  - Tests: 6 new `AdminPolicyTests` (failed to compile, then passed). Four new e2e auth tests went
    from failing (200 against the unprotected stack) to passing (401/403).
  - Suggestions applied:
    - `GetSettings` uses a `Select` projection;
    - an empty-string case added to the invalid-integer theory;
    - shared admin styles extracted to `pages/admin-shared.css`;
    - `SettingRow` imports `CommonUI.css` and disables its inputs while saving;
    - `role="list"` on the chart.
  - Added AC-24 and refreshed the evidence that cited anonymous `curl` calls. All 27 items ticked.
- Verification:
  - Products.API.Tests 49 passed.
  - `pnpm --dir tests/e2e test` 34 passed.
  - SPA lint and build pass. No new warnings. `dotnet format` is clean on the touched files.
- The first attempt to start the stack overlapped another worktree's stack on the fixed ports. I
  checked again once the ports were free, ran the suite, then stopped this run's AppHost and
  containers and undid the Identity signing-key rotation.
- Merged `origin/master` again (`194aba7`: COUPON-ADMIN-001 and the audit backlog doc).
  - Text conflicts in `App.tsx` and `tests/e2e/README.md`: kept both sides (the coupons admin page
    beside Inventory and Settings).
  - Conflict git couldn't see: master moved the `Admin` policy into `Mango.Infrastructure`.
    `Products.API` now uses that shared policy; its own copy and the 6 duplicate policy tests are
    removed. AC-24 cites the shared policy tests in `Mango.Orchestrators.Tests`, and
    Products.API.Tests is back to 43.
