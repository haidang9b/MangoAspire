---
id: CHORE-XUNIT3-001
kind: chore
status: not_started
priority: normal
createdUtc: 2026-12-05T06:30:00Z
updatedUtc: 2026-12-05T06:30:00Z
completedUtc: null
tags: [testing, dependencies, xunit]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# CHORE-XUNIT3-001 — Migrate the .NET test projects from xunit 2.9.3 to xunit.v3

## Plan
*Approved by the user before Step 2 starts.*

### Goal
`dotnet list MangoAspire.sln package --deprecated` flags `xunit` 2.9.3 as "Legacy" (alternative
`xunit.v3`) in all 9 test projects. No advisory is attached; the goal is a deprecation scan that
shows only real findings, and staying on the maintained xunit line. Split out of SEC-DEPS-003
(OQ-3 in `specs/dependency-updates-2026-12/open-questions.md`) so it runs after the 2026-12-05
parallel batch merges, not alongside it.

### Scope
In: the 9 projects that reference `xunit` —
`tests/EventBus.RabbitMQ.Tests`, `tests/Mango.Infrastructure.Tests`, and
`tests/Services/{ChatAgent.App,Coupons.API,Mango.Orchestrators,Orders.API,Payments.API,Products.API,ShoppingCart.API}.Tests`;
`Directory.Packages.props` (testing block); the xunit lines in `.claude/skills/run-tests`,
`.claude/skills/create-unit-test` and `.claude/rules/backend-testing.md` if any wording changes.

Out: Microsoft.Testing.Platform (stay on VSTest through `xunit.runner.visualstudio`); other test
package bumps (Moq, Shouldly, coverlet) unless v3 requires them; new tests.

Sizing (grep of `tests/`, 2026-12-05) — small:
- `[Fact]` / `[Theory]` only (423 attribute lines), one `TheoryData<string>` + `[MemberData]`
  (Products.API.Tests `UpdateSettingTests`), one `[Collection]` / `[CollectionDefinition(...,
  DisableParallelization = true)]` (Orders.API.Tests `OrdersDbContextTests` /
  `NpgsqlModelCollection`), two `Assert.ThrowsAsync`.
- No `IAsyncLifetime`, `ITestOutputHelper`, `Xunit.Abstractions`, class/collection fixtures or
  `async void` tests. Some classes implement `IDisposable` only (v3 still calls `Dispose`).
- Each csproj has `<Using Include="Xunit" />`, which v3 keeps.

### Steps
1. Re-grep `tests/` for v2-only APIs (new tests may have landed since 2026-12-05):
   `Xunit.Abstractions`, `ITestOutputHelper`, `IAsyncLifetime`, `async void`, custom
   `DataAttribute`, `CollectionBehavior`/orderer attributes with string arguments.
2. `Directory.Packages.props`: replace `<PackageVersion Include="xunit" Version="2.9.3" />` with
   `xunit.v3` (latest stable); keep `xunit.runner.visualstudio` (3.1.5 already supports v3; check
   whether 4.x is needed or advisable).
3. Each of the 9 csproj: `PackageReference Include="xunit"` → `xunit.v3`, and add
   `<OutputType>Exe</OutputType>` to the first `PropertyGroup`.
4. Fix any compile errors (ambiguous `Assert` overloads are the documented v3 risk).
5. Update the skills/rules wording if they name the `xunit` package.

### Verification
- `dotnet build MangoAspire.sln` — no new warnings against a baseline build.
- `dotnet test MangoAspire.sln` — the same test count as before the migration, all passing.
- `dotnet list MangoAspire.sln package --deprecated` — no `xunit` line.
- `dotnet format --verify-no-changes MangoAspire.sln`.

### Risks and open questions
- v3 test projects are executables; `dotnet test` output format changes slightly — check
  `.claude/skills/run-tests` triage instructions still match.
- The ordering-sensitive Npgsql model collection (DATA-CONC-001) must keep
  `DisableParallelization = true` semantics.
- Merge after the parallel batch so no sibling branch adds v2-only tests to a migrated project.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [ ] Define goal and scope
  - [ ] Write the plan above
  - [ ] Plan approved by the user
- [ ] **Step 2 — Execute**
  - [ ] Carry out the planned changes
- [ ] **Step 3 — Verification**
  - [ ] Affected build/lint/tests passing
  - [ ] Zero compiler warnings (fix-warnings), if code changed
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`, if applicable
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch:
- Commits:
- PRs:
- Files: Directory.Packages.props, tests/**/*.Tests.csproj
- Docs: specs/dependency-updates-2026-12/open-questions.md (OQ-3, origin of this ticket)
- Memory:

## Decisions
## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
Filed by SEC-DEPS-003 (OQ-3, decided: split). Sizing grep and plan above; not started.
