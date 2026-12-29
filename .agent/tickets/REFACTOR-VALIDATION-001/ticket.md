---
id: REFACTOR-VALIDATION-001
kind: refactor
status: completed
priority: normal
createdUtc: 2026-12-29T12:32:55Z
updatedUtc: 2026-12-29T13:06:37Z
completedUtc: 2026-12-29T13:04:19Z
tags: [validation, mediator, resultmodel, eventbus, routes]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REFACTOR-VALIDATION-001 — Return validation failures as results instead of throwing them

## Plan
*Approved by the user before Step 2 starts.*

### Motivation
The user asked on 2026-12-29 to switch validation rules from exceptions to a result type. Today
`ValidationBehavior` throws FluentValidation's `ValidationException` for ordinary bad input, and
`GlobalExceptionHandler` turns it into a 400. Each one is logged at Error with a stack trace and marks
the request's span as failed, although nothing went wrong in the service.

**Scope:** the FluentValidation rules run by `ValidationBehavior`. Business errors keep throwing
`DataVerificationException` (OQ-1).

### Before / after
| Area | Before | After |
|---|---|---|
| `Mango.Core/Domain/Cqrs.cs` | `ResultModel<T>` has `IsError` and `ErrorMessage` | Also a `ResultModel<T>.Invalid(message)` factory, exposed to generic code through a static abstract interface member, and an `IsValidationError` flag that is `[JsonIgnore]`d |
| `ValidationBehavior` | Throws `ValidationException` | Returns `TResponse.Invalid(<first error>)` without calling `next`; no reflection |
| 26 `SendAsync` calls in `Routes/` (Coupons 6, Products 10, ShoppingCart 7, Orders 2, Orchestrators 1) | `Results.Ok(result)`, `Results.Created(...)` or the raw result | `result.ToHttpResult()`, or `result.ToHttpResult(() => Results.Created(...))`: a 400 when `IsError`, else the same response as today |
| 8 integration handlers that send commands (Coupons 1, Orders 3, Payments 1, Products 2, ShoppingCart 1) | Ignore the result; the throw dead-letters the message | `(await mediator.SendAsync(...)).ThrowIfInvalid()`, which throws only for `IsValidationError` |
| `GlobalExceptionHandler` | Two `ValidationException` branches | Removed; no HTTP path throws it any more |

**The HTTP contract does not change:** status 400 and the body
`{"data":"","isError":true,"errorMessage":"<first error>"}`. The SPA and `Mango.Web` need no change, so
this ticket needs no spec.

### Risk and rollback
- **Lost messages.** `RabbitMQEventBus` dead-letters only when a handler throws; a returned failure is
  acked. Without `ThrowIfInvalid()` an invalid saga command would vanish. It must not throw for every
  `IsError`: `ReserveProductStock`, `ProcessPayment`, `CancelOrder` and `CompleteOrder` return business
  failures that must be acked (`.agent/memory/architecture.md`). Hence the separate flag.
- **500 on create coupon.** `POST /api/coupons` builds its Location from `NormalizeCode(command.Code)`,
  which fails on a null code. Validation used to throw first. The success response is therefore a
  lambda that runs only on success.
- **200 for a failure.** A route that still uses `Results.Ok(result)` would answer 200 with
  `isError: true`. All 26 are converted, including queries that have no validator yet.
- **Validator skipped.** The new generic constraint on `ValidationBehavior` makes DI leave it out for a
  request whose response is not a `ResultModel<T>`. Every request returns one today.
- **Intended side effects.** Validation failures no longer appear as Error logs or failed spans;
  `ValidationBehavior` logs each one at Warning instead (asked for by the user on 2026-12-29). The
  dead-letter reason becomes the first error only.
- **Rollback:** revert the commit. No schema, message or package change.

### Steps
1. `ResultModel<T>.Invalid` and `ValidationBehavior`, test first.
2. `ToHttpResult`, then the routes, service by service.
3. `ThrowIfInvalid`, then the 8 integration handlers.
4. Remove the `ValidationException` branches from `GlobalExceptionHandler`.
5. Update `AGENTS.md`, `.claude/rules/backend.md` (and its mirror), the `add-feature-slice` templates and
   `docs/api/endpoints.md`.

### Verification
- New tests: the behaviour returns a failure and never calls `next`; `ToHttpResult` gives today's status
  and body; `POST /api/coupons` with a null code gives 400; an invalid command throws from each
  integration handler, and a returned business failure does not.
- `dotnet build`, `dotnet test MangoAspire.sln`, `dotnet format --verify-no-changes`, and no new warnings
  against a baseline build.
- `scripts/sync-agent-harness.ps1 -Check`.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define motivation and the before/after shape
  - [x] Identify risk and rollback strategy
  - [x] Write the plan above
  - [x] Plan approved by the user (2026-12-29)
- [x] **Step 2 — Execute**
  - [x] `ResultModel<T>.Invalid` and `ValidationBehavior`
  - [x] `ToHttpResult` and the 26 route calls
  - [x] `ThrowIfInvalid` and the 8 integration handlers
  - [x] Remove the `ValidationException` branches from `GlobalExceptionHandler`
- [x] **Step 3 — Verification**
  - [x] Build/tests green with behavior unchanged
  - [x] No new compiler warnings (fix-warnings)
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync rules, skill templates, `docs/api/endpoints.md` and `docs/EVENT_BUS.md` (`AGENTS.md` is still true and has no budget left)
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`

- [x] **Step 5 — Return every validation error (added 2026-12-29)**
  - [x] Write `specs/validation-error-details/`
  - [x] Spec approved by the user (2026-12-29)
  - [x] Implement test first and tick the ACs with evidence
  - [x] Update `docs/api/endpoints.md`, then commit and push to PR #89

## Links
- Branch: `refactor/REFACTOR-VALIDATION-001-validation-results`
- Commits: `ea6e24d` (squash merge of #89)
- PRs: #89
- Files:
- Docs: `specs/validation-error-details/` (Step 5 changes the 400 body)
- Memory:

## Decisions
- **OQ-1:** no. The user approved the plan limited to FluentValidation rules; business errors still throw.
- Validation failures are logged at Warning with the request's full type name (feature commands are all
  nested classes named `Command`), the fields and the rule codes. Never the error message, which can
  repeat the submitted value.
- `ToHttpResult()` answers 400 for any `IsError`, not only validation, so no route can return 200 for a
  failure.
- `GET /api/coupons/{code}` now returns an `IResult`, like every other route, so its OpenAPI entry no
  longer lists a response schema.

## Gotchas
- `sync-agent-harness.ps1 -Check` crashes in the Links and Staleness/Drift/Facts groups on this machine:
  it walks `.claude/worktrees/EVAL-REVIEW-001`, whose `node_modules` paths are too long for PowerShell
  5.1. In a clean clone with these changes, every category passes.

## Open Questions
- **OQ-1:** Should business errors (`DataVerificationException`) become results too? Recommended: no, not
  in this ticket. `TxBehavior` commits whenever a handler returns, so a failure returned after a save
  would commit partial work; the throw is what rolls it back.

## Blockers

## Session Log
### 2026-12-29
- Read the pipeline, routes, integration handlers and the RabbitMQ consumer; wrote the plan. No source
  code changed.
- Approved; implemented test first. Red: the behaviour threw, `ToHttpResult` answered 200,
  `POST /api/coupons` with a null code threw `NullReferenceException`, and all 8 integration handlers
  "should throw but did not". Green: 1,291 tests in 10 projects, no failures.
- Before the old branch was removed, a test compared its 400 with the new one: same status, content type
  and body.
- Full rebuild: 104 distinct warnings before and after, none new. `dotnet format` is clean for the changed
  files; the solution-wide check still fails on files this ticket doesn't touch.
- Not run: the AppHost, the e2e suite and the `add-feature-slice` skill evals.
- The user asked for the failed fields to be readable, not only logged. Step 5 adds them to the result and
  to the 400, in `validationErrors` rather than `data`. This changes the API response, so it has a spec.
- Spec approved. The user then asked to fix the two points raised with it: `field` is now the full path the
  client sent (AC-10), not only its last name, and `ThrowIfInvalid()` names fields and rules, because the
  text it threw before could repeat a submitted value in logs, spans and dead-letter headers.
- Red: 13 tests failed on their assertions. Green: 1,301 tests in 10 projects, no failures; no new warnings.
- `ValidationErrors` replaced the `IsValidationError` flag. Not run: the AppHost and the e2e suite.
- #89 merged at 13:04 UTC as `ea6e24d`; every check passed on the pull request. Ticket completed, spec shipped.
