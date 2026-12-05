---
id: SEC-DEPS-004
kind: security
status: not_started
priority: normal
createdUtc: 2026-12-05T06:30:00Z
updatedUtc: 2026-12-05T06:30:00Z
completedUtc: null
tags: [security, dependencies, nuget, identity, efcore]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-DEPS-004 — OpenIddict 7.6.0 vendor advisories: lift the EF Core 10 hold, then OpenIddict 7.10.1 and Quartz 4

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: not written yet. This is a `security` ticket, so Step 1 writes `specs/<slug>/` with the
analyze-requirement skill before any change. Origin: SEC-DEPS-003 OQ-4
(`specs/dependency-updates-2026-12/open-questions.md`, decided 2026-12-05: record a residual, fix
it here).

### Threat / goal
`OpenIdentity.App` runs OpenIddict 7.6.0. OpenIddict's repository advisories (not in the GitHub
global database, so `dotnet list package --vulnerable` stays silent) that affect it:

| Advisory | Severity | Fixed in | Exposure in this repo (2026-12-05) |
| --- | --- | --- | --- |
| GHSA-9g9r-8cxh-q5wq — RCE in `OpenIddict.Client.SystemIntegration` | high | 7.10.0 | Package is transitive; the client stack is never registered (`AddCore`/`AddServer`/`AddValidation` only) |
| GHSA-46m5-h4wg-43f6 — refresh-token rotation race | medium | 7.10.0 | Applies: rolling refresh tokens are on; needs a request timed against the victim's own |
| GHSA-7rcv-637m-gmc3 — token invalidation race | medium | 7.10.1 | Applies, same timing condition |
| GHSA-cxgj-hwwh-855g — authorization entry validation bypass | medium | 7.9.0 | Not configured (`EnableAuthorizationEntryValidation` unset) |
| GHSA-925x-4h4v-2792 — client assertion audience | medium | 7.7 | Not applicable: one server, no client assertions |

Goal: OpenIddict on 7.10.1 or later, with no advisory left in either identity provider.

### Scope
Why it is not a version bump:
- `OpenIddict.EntityFrameworkCore` ≥ 7.9.0 has a net11.0 dependency group requiring
  `Microsoft.EntityFrameworkCore.Relational` ≥ 11.0.0, so it needs the EF Core 11 lift that
  DOTNET11-001 blk-1 deferred. `dotnet list MangoAspire.sln package --outdated` on 2026-12-05 lists
  `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0 and `EFCore.NamingConventions` 11.0.0 as stable,
  which looks like that blocker's unblock condition — confirm first.
- `OpenIddict.Quartz` ≥ 7.7.0 requires `Quartz` ≥ 4; `Quartz.Extensions.Hosting` is pinned at 3.19.0.
- OpenIddict packages ship as one release train; mixing a 7.10.1 core with an older EF store is not
  an option.

In: the EF Core stack to 11.x (`Microsoft.EntityFrameworkCore.*`, `Npgsql.EntityFrameworkCore.PostgreSQL`,
`EFCore.NamingConventions`, `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `MockQueryable.Moq`,
and `Pgvector.EntityFrameworkCore` if it caps EF Core); `OpenIddict.*` 7.6.0 → 7.10.1 (or the latest
7.x); `Quartz.Extensions.Hosting` → 4.x; fresh model-snapshot checks for every `DbContext`.
Out: OpenIddict 8; Duende (current on 7.4.15 since SEC-DEPS-003); REFACTOR-IDP-001.

### Steps
1. Confirm the EF Core 11 unblock (DOTNET11-001 blk-1): provider and naming-conventions 11.x stable,
   and every EF-dependent package (`Aspire.Npgsql.EntityFrameworkCore.PostgreSQL`, Pgvector) accepts
   EF Core 11.
2. Write `specs/<slug>/`; re-read OpenIddict's advisory list for anything newer.
3. Bump the EF Core stack in `Directory.Packages.props`; build; run
   `dotnet ef migrations has-pending-model-changes` per `DbContext` (8 of them).
4. Bump `OpenIddict.*` and `Quartz.Extensions.Hosting`; adapt `OpenIdentity.App` if Quartz 4 or
   OpenIddict changed APIs (OpenIddict 7.10.0 now revokes the whole authorization on refresh-token
   replay, so a client replaying outside the 30 s leeway must sign in again).
5. Update `.agent/memory/stack.md` (EF Core deviation) and `.agent/memory/domains/identity.md`
   (remove the OpenIddict residual).

### Verification
- `dotnet build MangoAspire.sln` with no new warnings; `dotnet test MangoAspire.sln`.
- `project.assets.json`: one EF Core major across the solution; OpenIddict 7.10.1 everywhere.
- Lead e2e with `IdentityType=OpenIddict`: sign-in, silent renew, sign-out (refresh-token rotation).

### Risks and open questions
- EF Core 11 is a major upgrade across all services; it may change query translation or migrations.
- Quartz 4 changes hosting APIs used by `OpenIddict.Quartz` registration.
- Whether to bundle the EF Core lift here or run it as its own ticket first is a Step 1 question.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [ ] Define the vulnerability/hardening goal and scope
  - [ ] Write `specs/<slug>/` (analyze-requirement)
  - [ ] Write the plan above
  - [ ] Plan approved by the user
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
- Branch:
- Commits:
- PRs:
- Files: Directory.Packages.props, src/Services/OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs
- Docs:
- Memory:

## Decisions
## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
Filed by SEC-DEPS-003 (OQ-4, decided: residual + follow-up). Advisory list, exposure and the
EF Core 11 / Quartz 4 dependency chain read from NuGet and OpenIddict's advisory page; not started.
