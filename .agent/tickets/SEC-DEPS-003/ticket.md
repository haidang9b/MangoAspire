---
id: SEC-DEPS-003
kind: security
status: in_progress
priority: high
createdUtc: 2026-12-05T06:21:20Z
updatedUtc: 2026-12-05T06:21:20Z
completedUtc: null
tags: [security, dependencies, nuget, frontend, identity]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-DEPS-003 — Dependency updates since SEC-DEPS-002

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/dependency-updates-2026-12/` — the threat, the acceptance criteria and the test plan live there.

Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md` §12 (P1, severity Medium, effort M;
depends on REFACTOR-IDP-001 for the Duende part).

> **Partly done (backlog):** Dependabot moved `i18next` to 26 (#44, `3ea5428`) and `cross-spawn` to
> 7.1.2 (#61, `baf6b14`). `pnpm audit` on 2026-12-05 reports 2 moderate findings, both `minimatch`:
> the accepted residual GHSA-g3hv-75wg-m249 and GHSA-c859-jr93-m5j4, which is not yet documented.

**Description (backlog).** New advisories and deprecations have appeared since SEC-DEPS-002.
`dotnet list package --vulnerable` reports **no** vulnerable NuGet packages. The `pnpm audit` items
come from a run on 2026-12-04.

**Evidence (backlog).**
- `Directory.Packages.props:17-18`: `Duende.IdentityServer` 7.4.7 is **deprecated on NuGet**
  ("CriticalBugs"). No Duende `LicenseKey` is configured, which matters for commercial use.
- `src/UI/mango-ui/package.json:14`: `i18next ^25.10.10` had GHSA-6jcc-5g8w-32mx — fixed by #44.
- Development only, through eslint: `cross-spawn` 7.0.6 (fixed by #61); `minimatch` has
  GHSA-c859-jr93-m5j4 (fixed in 11.0.8), joining the accepted residual GHSA-g3hv-75wg-m249.
- `Directory.Packages.props:35`: `Microsoft.SemanticKernel.Abstractions` 1.70.0 is pinned but no
  project uses it, and it differs from the 1.78.0 used elsewhere.
- `xunit` 2.9.3 is marked legacy; xunit.v3 is the successor.

**What we do (backlog).**
1. Move Duende to the latest 7.4.x patch, or skip this step if REFACTOR-IDP-001 removes Duende.
   Settle the licence question either way.
2. Upgrade to i18next 26 with a compatible react-i18next, and test language switching.
3. Add pnpm `overrides` for patched `cross-spawn` and `minimatch ≥ 11.0.8` where compatible.
   Re-review the accepted residual and update `frontend-spa.md`.
4. Remove the unused `Microsoft.SemanticKernel.Abstractions` pin.
5. Plan the xunit.v3 migration. Split it into its own ticket if it is large.

**Done when (backlog).** `pnpm audit` is clean apart from documented residuals; Duende is current
or gone; build and tests pass.

### Threat / goal
Fresh scans on 2026-12-05 (this ticket's Step 1):

| Source | Finding | Severity | Fix |
| --- | --- | --- | --- |
| `pnpm audit` (mango-ui) | `minimatch` 10.2.6: GHSA-g3hv-75wg-m249 (accepted residual) + GHSA-c859-jr93-m5j4 (new) | 2 moderate, lint-time only | `typescript-eslint` ≥ 8.73.0 now declares `minimatch ^11.0.1` → 11.0.10, in range of `^8.72.2` |
| `pnpm audit` (tests/e2e) | none | — | — |
| `dotnet list … --vulnerable --include-transitive` | none (30 projects) | — | — |
| `dotnet list … --deprecated` | `Duende.IdentityServer` 7.4.7 CriticalBugs; `xunit` 2.9.3 Legacy (9 test projects) | — | 7.4.15; xunit.v3 (OQ-3) |
| Vendor repo advisories (not in the GitHub global DB, so invisible to NuGet audit) | Duende 7.4.7: GHSA-qqfr-626g-64rp, GHSA-mv65-jhg4-3qh6 (critical), GHSA-mxv6-xwqj-ww2p (high), GHSA-478v-p4g7-f7g4, GHSA-4xw7-58r7-8h6h (medium) | up to critical | Duende 7.4.15 fixes all five |
| Vendor repo advisories | OpenIddict 7.6.0: GHSA-9g9r-8cxh-q5wq (high), GHSA-46m5-h4wg-43f6, GHSA-7rcv-637m-gmc3, GHSA-cxgj-hwwh-855g, GHSA-925x-4h4v-2792 (medium) | up to high | 7.10.1 — needs EF Core 11 + Quartz 4 (OQ-4) |

### Scope
In:
1. `typescript-eslint` `^8.72.2` → `^8.74.0` (lockfile: `minimatch` 10.2.6 → 11.0.10). No
   `pnpm.overrides` needed. Remove the accepted residual from `frontend-spa.md`.
2. `Duende.IdentityServer` + `.AspNetIdentity` 7.4.7 → 7.4.15 (OQ-1).
3. Duende licence position documented (OQ-2).
4. Remove the `Microsoft.SemanticKernel.Abstractions` 1.70.0 pin.
5. xunit.v3 plan in a split chore ticket (OQ-3).
6. i18next 26 language-switching code-path check; runtime check left to the lead's e2e.
7. OpenIddict vendor advisories recorded as a residual with a follow-up ticket (OQ-4).

Out: every other outdated package (Aspire 17, OpenTelemetry 1.21, Refit 17, …); the EF Core 11
lift; Duende 8; the CI audit gate (CI-GATE-001); REFACTOR-IDP-001.

### Steps
1. SPA lockfile → `src/UI/mango-ui/package.json`, `src/UI/mango-ui/pnpm-lock.yaml`.
2. NuGet pins → `Directory.Packages.props` (Duende lines and the Abstractions line only).
3. Split tickets → `.agent/tickets/CHORE-XUNIT3-001/ticket.md`, `.agent/tickets/SEC-DEPS-004/ticket.md`.
4. Docs + memory → `docs/architecture/overview.md`, `docs/PACKAGE_MANAGEMENT.md`,
   `.agent/memory/domains/frontend-spa.md`, `.agent/memory/domains/identity.md`,
   `.agent/memory/stack.md`.

### Verification
- `pnpm audit` in `src/UI/mango-ui` and `tests/e2e` → "No known vulnerabilities found".
- `pnpm --dir src/UI/mango-ui lint` + `build`; `pnpm --dir tests/e2e typecheck`.
- `dotnet list MangoAspire.sln package --vulnerable --include-transitive` and `--deprecated`.
- `dotnet build MangoAspire.sln` (baseline 107 warnings, 0 errors), `dotnet test MangoAspire.sln`,
  `dotnet format --verify-no-changes MangoAspire.sln`.
- Lead e2e: Duende sign-in (`auth.setup.ts`, run-app.ps1 defaults to Duende) and EN↔VI switching
  (`low-stock.spec.ts`, `coupons.spec.ts`).

### Risks and open questions
- Duende 7.4.15 is a patch on the same line and TFM set (net8/9/10) as 7.4.7; its only dependency
  change is `Microsoft.AspNetCore.Authentication.OpenIdConnect` ≥ 10.0.13 (was ≥ 10.0.4).
- `typescript-eslint` 8.74 minor may add type-aware checks; lint is the gate.
- Hotspot files shared with sibling agents: `Directory.Packages.props`, `src/UI/mango-ui/package.json`,
  `pnpm-lock.yaml`, `.agent/memory/domains/frontend-spa.md`, `.agent/memory/stack.md` — change
  only the lines needed; no reordering or reformatting.
- OQ-1…OQ-4 in `specs/dependency-updates-2026-12/open-questions.md`.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope — scans on 2026-12-05, see Threat / goal
  - [x] Write `specs/dependency-updates-2026-12/` (analyze-requirement)
  - [x] Analyze OQ-1…OQ-4 (analyze-open-questions) — all decided under the blanket approval, spec
        `**Status:** approved`
  - [x] Write the plan above
  - [x] Plan approved by the user — approved by the user's blanket approval, 2026-12-05 lead session
  - [x] ~~Set activeTicketId in `.agent/state/current.json`~~ — skipped: parallel run (six agents)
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
- Branch: fix/SEC-DEPS-003-dependency-updates
- Commits:
- PRs:
- Files: Directory.Packages.props, src/UI/mango-ui/package.json, src/UI/mango-ui/pnpm-lock.yaml,
  src/UI/mango-ui/src/i18n.ts (read), src/UI/mango-ui/src/components/Navbar/LanguageSelector.tsx (read),
  src/Services/Identity.API/Extensions/IdentityServerExtensions.cs (read),
  src/Services/OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs (read)
- Docs: specs/dependency-updates-2026-12/
- Memory:

## Decisions
## Gotchas
## Open Questions
See `specs/dependency-updates-2026-12/open-questions.md` (OQ-1 … OQ-4).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*
