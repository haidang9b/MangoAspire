---
id: SEC-DEPS-005
kind: security
status: completed
priority: high
createdUtc: 2026-12-29T14:25:00Z
updatedUtc: 2026-12-29T16:15:00Z
completedUtc: 2026-12-29T16:15:00Z
tags: [security, dependencies, nuget, dotnet-runtime]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-DEPS-005 — Clear the December 2026 NuGet advisories and confirm the patched .NET runtime

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/dependency-advisories-2026-12/` — the threat, the acceptance criteria and the test plan
live there.

### Threat / goal
Two high advisories (denial of service) and one moderate one, in 23 of 31 projects. Goal: a clean NuGet
scan, on a patched runtime.

### Scope
In: `Microsoft.Bcl.Cryptography`, `YamlDotNet`, Identity's EF Core store with the EF Core 10.0.16
patches, and a runtime check. Out: `axios` (#92), the CI audit gate, SEC-DEPS-004.

### Steps
1. `Directory.Packages.props`: the five 10.0.15 pins to 10.0.16; add `Microsoft.Bcl.Cryptography`
   10.0.16 and `YamlDotNet` 18.1.2 with comments.
2. Reference them from `Mango.Infrastructure.csproj` and `Mango.AppHost.csproj`.
3. Memory: `.agent/memory/stack.md` (pins) and `.agent/memory/ops/commands.md` (runtime advisories,
   refreshing base images).

### Verification
- `dotnet list MangoAspire.sln package --vulnerable --include-transitive`: 31 of 31 clean.
- Release build, all .NET tests, `dotnet format`.
- Full e2e on Duende, then sign-in and sign-out on OpenIddict, one after the other.

### Risks and open questions
- Low risk: patch versions only, and token validation keeps its version. No open question.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write `specs/<slug>/` (analyze-requirement)
  - [x] Write the plan above
  - [x] Plan approved by the user (2026-12-29)
- [x] **Step 2 — Execute**
  - [x] ~~Write a test that shows the weakness, where one can (tdd)~~ — skipped: the failing scan is the check
  - [x] Carry out the planned changes
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing
  - [x] Security check clean (scan/audit shows no new findings): 31 of 31 projects, and `pnpm audit` clean
  - [x] Zero compiler warnings (fix-warnings), if code changed: none new, 153 → 99
  - [x] No Critical review findings (code-review): own pass over the diff, which has no code
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable: the audit backlog says the audit gate is unblocked
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious
  - [x] Merge the PR; then `completed`

## Links
- Branch: `fix/SEC-DEPS-005-december-advisories` (from `origin/master` at `5230d7a`)
- Commits:
- PRs: #94 (squash `aef334b`, merged 2026-12-29)
- Files: Directory.Packages.props, src/Shared/Mango.Infrastructure/Mango.Infrastructure.csproj, src/Mango.AppHost/Mango.AppHost.csproj
- Docs: `specs/dependency-advisories-2026-12/`
- Memory: `.agent/memory/stack.md`, `.agent/memory/ops/commands.md`

## Decisions
- Pin only the vulnerable package instead of moving IdentityModel to 8.26.0, so the token-validation
  library stays as it is. The spec compares the three options tried.

## Gotchas
- `JwtBearer` 11.0.1 still brings the vulnerable `Microsoft.Bcl.Cryptography`: it asks for
  IdentityModel 8.19.2.
- On .NET 10 and later that package is mostly type forwards. A clean scan does not prove the runtime is
  patched; check `dotnet --list-runtimes` as well.

## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-29
- Scan: 23 of 31 projects affected. Read the three advisories, traced each package, and tried three
  fixes in throwaway copies. The chosen one scans clean and builds with 0 errors and 99 warnings
  (153 before; the difference is the advisory warnings).
- Spec written, then approved by the user.
- Pins applied. Scan clean, 0 new warnings, 1,309 .NET tests passed. e2e: Duende 119 passed and the two
  `cart-toast` failures `master` has; OpenIddict 15 passed. Evidence per criterion is in the spec.
- #94 merged (`aef334b`); ticket completed.
