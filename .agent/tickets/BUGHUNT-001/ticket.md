---
id: BUGHUNT-001
kind: security
status: in_progress
priority: high
createdUtc: 2026-12-11T00:00:00Z
updatedUtc: 2026-12-11T00:00:00Z
completedUtc: null
tags: [security, review, identity, eventbus, chat-agent, spa, mango-web]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# BUGHUNT-001 — Fix the findings of the 2026-12-11 BugHunter review in one PR

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/bughunt-review-fixes/`. The findings, the acceptance criteria and the test plan live
there.

Requested by the repo owner on 2026-12-11: review the repository with the Claude-BugHunter skills,
fix everything in one PR without waiting for them, then review again after the fixes and repeat
until nothing is left.

### Threat / goal
Sixteen new findings (one High, four Medium, eleven Low) and twelve known backlog items that are
still present and small enough to fix here; the table is in the spec. The High one (C1) lets an
OpenIddict user who was removed from Admin keep Admin in every new access token.

### Scope
In: the findings and items in the spec's two tables. Out: the spec's Scope → Out list (B1 stock to
anonymous callers needs a product decision; client secrets need a rotation; larger backlog tickets).

### Steps
1. Review: five read-only reviewers, one per area, each applying the BugHunter checklists and the
   triage gate to `origin/master` at `276a1ea`.
2. Fix: one fix agent per area, each in its own worktree and branch from `276a1ea`, test first where
   a test project exists: identity (C1, C1b, C3, K1–K3), event bus (A1, A2), shared infrastructure
   and commerce (B2, H1–H3, C2, F6), chat agent (D1–D5), frontends (E1–E5, H5, H6, F10, F14).
3. Merge the area branches into `fix/BUGHUNT-001-review-fixes`; full build, tests, format and harness
   check.
4. Second review of the merged diff with the same checklists; fix what it finds; repeat until it
   finds nothing.
5. Docs, memory, ACs with evidence; push and open one PR.

### Verification
`dotnet build MangoAspire.sln` compared with the baseline build of `276a1ea` (0 errors); `dotnet test
MangoAspire.sln` (baseline 1091 passed across 10 projects); `dotnet format --verify-no-changes` on
changed files; `pnpm --dir src/UI/mango-ui lint` and `build`;
`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`;
the second BugHunter review reporting no open finding.

### Risks and open questions
- Login lockout lets anyone lock an account for 15 minutes by guessing; that is the trade-off
  SEC-CRED-001 chose. The rate limiter bounds it per IP.
- Retrying transient handler failures (A2) delays dead-lettering by up to the retry window; handlers
  are idempotent, so a retry cannot double-apply.
- No open question. B1 needs a product decision and is listed under Follow-ups.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope — five BugHunter reviewers on `276a1ea`
  - [x] Write `specs/bughunt-review-fixes/` (analyze-requirement)
  - [x] Write the plan above
  - [x] Plan approved by the user — delegated: the owner asked on 2026-12-11 for every finding to be
    fixed in one PR without waiting for them; they review it in the PR
- [ ] **Step 2 — Execute**
  - [ ] Carry out the planned changes
- [ ] **Step 3 — Verification**
  - [ ] Affected build/lint/tests passing
  - [ ] Security check clean (scan/audit shows no new findings)
  - [ ] Zero compiler warnings (fix-warnings), if code changed
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`, if applicable
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `fix/BUGHUNT-001-review-fixes` (from `origin/master` at `276a1ea`)
- Commits:
- PRs:
- Files:
- Docs:
  - Spec: `specs/bughunt-review-fixes/`
- Memory:

## Decisions
## Gotchas
## Open Questions
## Follow-ups
- **B1, exact stock to anonymous callers.** `GET /api/products` and `GET /api/products/{id}` are
  anonymous and return `Stock` and `Version`; the SPA shows shoppers "In stock: N". That contradicts
  `specs/token-audience/` OQ-3 ("shoppers never see stock levels"). Either return an in-stock flag to
  non-admins, or correct OQ-3's premise. Needs the product owner.

## Blockers

## Session Log
### 2026-12-11
- Baseline at `276a1ea`: `dotnet build MangoAspire.sln` 0 errors; `dotnet test MangoAspire.sln`
  1091 passed, 0 failed across 10 projects.
- Review round 1: 16 new findings (C1 High; A1, A2, D1, E1 Medium; the rest Low).
