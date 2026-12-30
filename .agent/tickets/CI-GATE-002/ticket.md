---
id: CI-GATE-002
kind: chore
status: completed
priority: normal
createdUtc: 2026-12-29T16:15:00Z
updatedUtc: 2026-12-29T16:25:00Z
completedUtc: 2026-12-29T16:25:00Z
tags: [ci, dependencies, security]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# CI-GATE-002 — Fail CI when a dependency has a high or critical advisory

## Plan
*Approved by the user before Step 2 starts.*

### Goal
The last PR gate from CI-GATE-001 (`docs/audits/2026-12-05-security-tech-debt-backlog.md` §11, step 3).
Three NuGet advisories sat in the build log as warnings until SEC-DEPS-005; from now on a high or
critical one fails the checks.

### Scope
- **In:** a `Dependency audit` job in `.github/workflows/build.yml`: NuGet, direct and transitive, and
  the SPA's production packages. How to accept an exception, in memory.
- **Out:** moderate and low advisories, which stay visible as warnings; development-only npm packages
  (the SPA's tools and `tests/e2e`), which never ship; the nightly e2e run; branch protection, a GitHub
  setting for the owner.

### Steps
1. Add the job.
2. Document it in `.agent/memory/ops/commands.md` and update the audit backlog.

### Verification
- The NuGet command fails on `master` before SEC-DEPS-005 and passes after it.
- The pnpm command fails on a project with old packages and passes on the SPA, with the pnpm 9 CI uses.
- The job passes on the PR.

### Risks and open questions
- A new advisory can turn an unrelated PR red. That is the point of the gate; the way out is a bump, or
  a documented exception.
- The job needs nuget.org and the npm registry. If either cannot answer, it fails instead of passing
  unchecked.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user (2026-12-29: "go ahead with the audit gate")
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing: the job's own commands, before and after the fix (Session Log)
  - [x] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no code changed
  - [x] The job passes on GitHub: 32 s on #95
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable: the audit backlog item
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious
  - [x] Merge the PR; then `completed`

## Links
- Branch: `chore/CI-GATE-002-dependency-audit`
- Commits:
- PRs: #95 (squash `dab33b3`, merged 2026-12-29)
- Files: `.github/workflows/build.yml`
- Docs: `docs/audits/2026-12-05-security-tech-debt-backlog.md`
- Memory: `.agent/memory/ops/commands.md`

## Decisions
- Restore with warnings as errors, not `dotnet list package --vulnerable`: the latter exits 0 even when
  it finds something, so it would need its output parsed.
- Only this job turns the warnings into errors. A local restore and the build and test jobs still work
  while an advisory is open.

## Gotchas
- `NU1900` (advisory data could not be read) is an error too. As a warning, the gate would pass with
  nothing checked.

## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-29
- NuGet command: exit 1 on `master` at `5230d7a` (22 × `Microsoft.Bcl.Cryptography`, 1 × `YamlDotNet`,
  both high; the moderate one stays a warning), exit 0 on the SEC-DEPS-005 branch.
- pnpm command, on 9.12.2: exit 1 on a probe project with old packages (14 high), exit 0 on the SPA,
  exit 1 with the registry unreachable.
- Exceptions tried: `NuGetAuditSuppress` and pnpm's `ignoreGhsas` each silence only the advisory named.
- #95 merged (`dab33b3`); ticket completed.
