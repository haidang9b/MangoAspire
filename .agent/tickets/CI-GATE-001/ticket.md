---
id: CI-GATE-001
kind: chore
status: completed
priority: high
createdUtc: 2026-12-29T13:30:00Z
updatedUtc: 2026-12-29T14:25:00Z
completedUtc: 2026-12-29T14:25:00Z
tags: [ci, lint, architecture-tests, harness]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# CI-GATE-001 — Enforce the written guardrails with CI checks, architecture tests and lint rules

## Plan
*Approved by the user before Step 2 starts.*

### Goal
Most guardrails in `AGENTS.md` and `.claude/rules/` are prose that only a reviewer enforces. Turn the
ones a machine can check into checks, so a violation fails CI instead of waiting to be noticed.
Extends item 11 of `docs/audits/2026-12-05-security-tech-debt-backlog.md`.

### Scope
- **In:** SPA lint, e2e type-check and `dotnet format` in CI; architecture tests for the backend
  guardrails; SPA lint rules for patterns that get copied; a check that `tests/e2e/README.md` lists
  every spec; stale and commented-out code comments.
- **Out:** the dependency-audit gate and the nightly e2e run (see Follow-ups); the `DateTime.Now` and
  Npgsql timestamp-switch bug, which needs its own `bug` ticket and spec; branch protection, which is
  a GitHub setting for the owner.

### Steps
1. CI: lint the SPA, type-check `tests/e2e`, verify formatting after fixing today's drift.
2. `tests/Mango.Architecture.Tests`: one test per backend guardrail; fix what has slipped.
3. SPA: remove the `setTimeout(..., 0)` in `ChatPopup.tsx`, move the cart refresh on mount shared by
   `CartPage` and `CheckoutPage` into a hook, wrap `isAxiosError` in `api/`; then ban each pattern in
   `eslint.config.js`.
4. Harness: fail `-Check` when a spec in `tests/e2e/tests/` is missing from its README; add the four
   missing ones (`chat-switch`, `coupon-limits`, `perf-spa`, `product-sync`).
5. Comments: correct those that describe the removed CDC pipeline as live; delete commented-out code.

### Verification
Every new check is seen failing on a deliberate violation before it counts. `dotnet test`,
`dotnet format --verify-no-changes`, SPA lint and build, e2e type-check and `-Check` all pass.
Step 3 changes running code, so it also needs `pnpm --dir tests/e2e test` against the AppHost.

### Risks and open questions
- `master` has no branch protection, so a red check doesn't block a merge until the owner turns it on.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user: 2026-12-29, after the review that proposed it
- [x] **Step 2 — Execute**
  - [x] CI checks: `lint` in the frontend job, new `format` and `e2e-types` jobs, 16 files reformatted
  - [x] Architecture tests: 8 tests; `CheckoutHandler` made internal, two xUnit assertions replaced
  - [x] SPA lint rules: no zero-delay `setTimeout`, axios only in `api/`, no effects in `pages/`; fixed
    with `readApiError`, `useFreshCart` and a chat history load on click
  - [x] e2e README check: new `E2e` lint category with 5 Pester tests; four missing specs added
  - [x] Stale comments: `UpsertCart.cs`, `GuardOptions.cs`, `EmbeddingBackfillService.cs`,
    `RelevanceGuard.cs`, `ProductSummaryDto.cs`; commented-out code in `AppHost.cs`,
    `CreateProduct.cs`, `UpdateProduct.cs`
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing: `dotnet test` 1,309 passed, 0 failed; Pester 299 passed, 0
    failed; `-Check` OK; format, SPA lint and build, e2e type-check exit 0; e2e 119 passed, 2 failed as
    on master
  - [x] Zero compiler warnings (fix-warnings), if code changed: no new ones, 153 before and after
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable: the audit backlog item says what is done and what is left
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious
  - [x] Merge the second PR; then `completed`

## Links
- Branch: `chore/CI-GATE-001-enforced-guardrails`, then `chore/CI-GATE-001-spa-lint-rules`
- Commits: 57322e4, 09ad70d, a1426d0, 23de157
- PRs: #91 (CI checks and architecture tests, merged 2026-12-29); #93 (SPA lint rules, e2e README check, comments, merged 2026-12-29)
- Files: `.github/workflows/build.yml`, `tests/Mango.Architecture.Tests/`,
  `src/UI/mango-ui/eslint.config.js`, `scripts/harness/AgentHarness.psm1`
- Docs: `docs/audits/2026-12-05-security-tech-debt-backlog.md`
- Memory: `.agent/memory/architecture.md`, `.agent/memory/ops/commands.md`,
  `.agent/memory/domains/frontend-spa.md`

## Decisions
- **Plain reflection, no architecture-test package.** The rules are simple type queries, and a package
  would be one more dependency to keep updated.
- **Sources are embedded in the test assembly.** Three rules read source text. Embedding keeps the
  "no file system in tests" rule and works with `dotnet test --no-build` in CI.
- **Services come from a wildcard project reference,** so a new service is covered without an edit.
- **`Results.Ok` is banned only in route files that use `ISender`.** `ChatRoute` and OpenIdentity.App
  don't send requests, and their results can't be a failed `ResultModel`.

## Gotchas
- The handler rules look at constructor parameters. A slice that creates another slice's handler with
  `new`, or resolves it from `IServiceProvider`, still needs a reviewer.
- `-Check` fails locally on Windows PowerShell 5.1 while a worktree with `node_modules` sits under
  `.claude/worktrees/`: the scan of `.claude/` meets paths over 260 characters.

- A pipe or a later command hides Playwright's exit code. Read the "N failed" line, not the shell's 0.

## Open Questions
## Follow-ups
- **Audit gate.** `dotnet list MangoAspire.sln package --vulnerable --include-transitive` reports a
  high-severity advisory today (`Microsoft.Bcl.Cryptography` 10.0.2, GHSA-jhxf-6qff-p2jg) and a
  moderate one (`Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.15, GHSA-47j5-f64q-w7xc). Fix
  them in a `security` ticket first, or the gate is red from day one.
- **Nightly e2e run** that starts the AppHost.
- **Two `cart-toast.spec.ts` tests fail on master too** ("stacks at most three toasts", "keeps each
  toast on its own timer"): the toast covers Add to Cart at 1280x720 when the first product in stock
  has a short page. It is the open point in CART-TOAST-001, and shoppers can meet it as well.
- **`DateTime.Now`** in `CreateOrder.cs` and the timestamp switch in `OrdersDbContext.cs`: a `bug`
  ticket, then a ban on the API.

## Blockers

## Session Log
### 2026-12-29
- CI checks and architecture tests done. First run of the tests: 3 of 8 failed, two for real slips and
  one for a test bug (compiler-generated nested types counted as repositories).
- With a deliberate violation of every rule, 8 of 8 failed; after the restore, 8 of 8 passed.
- `dotnet test`: 1,309 passed, 0 failed across 11 projects. `dotnet build`: 0 errors, 153 warnings.
  `dotnet format --verify-no-changes`, SPA lint and e2e type-check exit 0.
- PR #91 opened. Every check passed, including the first Linux runs of `format` and `e2e-types`.
- #91 merged. Second branch: each lint rule and the `E2e` check first caught today's code (7 lint
  errors, 4 README findings), then passed after the fixes.
- `pnpm --dir tests/e2e test` on Duende: 119 passed, 2 failed. The two failures are the same with
  master's SPA code (see Follow-ups). Two new tests in `spa-code-quality.spec.ts` cover the chat history
  and cart reloads; both failed with the behaviour broken on purpose.
- #93 merged (`55eefa3`); ticket completed. The advisories that block the audit gate are SEC-DEPS-005.
