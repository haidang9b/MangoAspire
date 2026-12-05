---
id: SEC-DEPS-003
kind: security
status: awaiting_approval
priority: high
createdUtc: 2026-12-05T06:21:20Z
updatedUtc: 2026-12-05T07:40:00Z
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

> **Status note (2026-12-05):** implementation done; lead review done and e2e passed (48/48, AC-10
> ticked; `language.spec.ts` passed, AC-8 ticked). Waiting on PR merge.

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
- [x] **Step 2 — Execute**
  - [x] SPA: `pnpm --dir src/UI/mango-ui update typescript-eslint` → `^8.74.0`, `minimatch`
        10.2.6 → 11.0.10, no override — 9421837
  - [x] Duende.IdentityServer + .AspNetIdentity 7.4.7 → 7.4.15 (OQ-1) — c8bab96
  - [x] Remove the unused `Microsoft.SemanticKernel.Abstractions` 1.70.0 pin — add0489
  - [x] Licence position documented (OQ-2) — `docs/architecture/overview.md` → Licensing, identity
        memory — 0ffded2
  - [x] xunit.v3 plan split into `.agent/tickets/CHORE-XUNIT3-001/ticket.md` (OQ-3)
  - [x] OpenIddict residual recorded, fix split into `.agent/tickets/SEC-DEPS-004/ticket.md` (OQ-4)
  - [x] i18next 26 language-switching code path checked (AC-7); runtime check is AC-8, lead e2e
- [ ] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — `dotnet build` 0 errors; `dotnet test` 9 projects,
        565 passed / 0 failed; `pnpm lint` exit 0; `pnpm build` green; `pnpm --dir tests/e2e
        typecheck` exit 0; `dotnet format --verify-no-changes` 20 findings, all in the
        `origin/master` baseline (see Decisions)
  - [x] Security check clean (scan/audit shows no new findings) — pnpm audit mango-ui 2 moderate →
        0, e2e 0 → 0; NuGet vulnerable 0 → 0 (30 projects); deprecated: Duende gone, xunit Legacy
        left (CHORE-XUNIT3-001); vendor advisories: Duende 5 → 0, OpenIddict 5 documented residual
        (SEC-DEPS-004)
  - [x] ~~Zero compiler warnings (fix-warnings), if code changed~~ — skipped: no C# changed;
        warnings 107 → 107, the sorted unique warning lines identical to the baseline build
  - [x] Review fixes applied (2026-12-05 review triage): sign-out e2e spec
        `tests/e2e/tests/auth-logout.spec.ts`, AC-6 baseline wording and count (20), licence wording,
        OQ-2 matrix, frontend-spa minimatch wording — `pnpm --dir tests/e2e typecheck` exit 0
  - [x] Lead e2e for AC-10 — 2026-12-05 on `331840b`: `pnpm --dir tests/e2e test` 48 passed;
        `auth.setup.ts` and `auth-logout.spec.ts` passed on Duende 7.4.15
  - [x] Lead run of `language.spec.ts` for AC-8 (EN → VI → EN) — 2026-12-05 on `1d99d99`: 1 passed
- [ ] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — `docs/architecture/overview.md` (Licensing),
        `docs/PACKAGE_MANAGEMENT.md` (advisories and deprecations)
  - [x] Conventional commit created — see Links → Commits
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious —
        identity.md, frontend-spa.md, stack.md, index.md
  - [ ] Ship: spec `**Status:** shipped`, ticket `status: completed` — after lead review + e2e

## Links
- Branch: fix/SEC-DEPS-003-dependency-updates
- Commits: 55e706f (spec + ticket), 9421837 (mango-ui typescript-eslint), c8bab96 (Duende 7.4.15),
  add0489 (SemanticKernel pin), 0ffded2 (docs + memory), plus the ticket/AC evidence commit on top
- PRs:
- Files: Directory.Packages.props, src/UI/mango-ui/package.json, src/UI/mango-ui/pnpm-lock.yaml,
  src/UI/mango-ui/src/i18n.ts (read), src/UI/mango-ui/src/components/Navbar/LanguageSelector.tsx (read),
  src/Services/Identity.API/Extensions/IdentityServerExtensions.cs (read),
  src/Services/OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs (read),
  tests/e2e/tests/auth-logout.spec.ts, tests/e2e/tests/language.spec.ts, tests/e2e/README.md
- Docs: specs/dependency-updates-2026-12/, docs/architecture/overview.md (Licensing),
  docs/PACKAGE_MANAGEMENT.md (Checking for Advisories and Deprecations)
- Memory: .agent/memory/domains/identity.md, .agent/memory/domains/frontend-spa.md,
  .agent/memory/stack.md, .agent/memory/index.md
- Split tickets: .agent/tickets/CHORE-XUNIT3-001/ticket.md, .agent/tickets/SEC-DEPS-004/ticket.md

## Decisions
**minimatch: in-range typescript-eslint bump, not a pnpm override.** The backlog suggested
`pnpm.overrides` for `minimatch ≥ 11.0.8`. typescript-eslint 8.73.0 (2026-11-16) declares
`minimatch ^11.0.1`, so updating it inside `^8.72.2` resolves 11.0.10 and clears both advisories with
no forced cross-major resolution. The manifest floor moves to `^8.74.0` (what `pnpm update` writes),
which also keeps any future install off the vulnerable 8.72 line.

**Scoped `pnpm update typescript-eslint`, not a blanket refresh.** A blanket `pnpm update`
re-resolves everything in range and rewrites floors (frontend-spa.md); the scoped update changed
only `typescript-eslint` among direct dependencies (lockfile importer section diffed).

**react-i18next stays 16.6.6.** Its peer range `i18next >= 25.10.9` covers the installed 26.7.2;
react-i18next 18 requires i18next ≥ 27. i18next 26.0.0 removed `initImmediate`,
`interpolation.format`, `showSupportNotice` and `simplifyPluralSuffix`; `src/i18n.ts` sets none of
them, plurals already use `_one` / `_other`, and `changeLanguage` is unchanged. Runtime switching is
left to the lead's e2e (AC-8).

**OQ-1 → Duende 7.4.15, OQ-2 → document the keyless position, OQ-3 → split xunit.v3,
OQ-4 → OpenIddict residual + SEC-DEPS-004.** All adopted from the PO recommendation under the
user's blanket approval; analysis in `specs/dependency-updates-2026-12/open-questions.md`.

**Vendor advisories brought into scope.** The backlog relied on `dotnet list --vulnerable`
("no vulnerable NuGet packages"). Reading Duende's and OpenIddict's own advisory pages found ten
advisories missing from the GitHub global database (two critical). Duende's are fixed by the
planned bump; OpenIddict's need EF Core 11, so they became OQ-4 rather than silent scope creep.

**AC-6 format clause narrowed after Step 3.** `dotnet format --verify-no-changes` exits 2 on master
with 20 findings (13 CHARSET, 7 FINALNEWLINE) in files this branch does not touch (it changes no
`.cs` file). Fixing them is CI-GATE-001's step 2 and would touch 20 unrelated files (`AGENTS.md`:
keep changes minimal), so AC-6 now follows the warning-baseline pattern: no format finding that the
`origin/master` baseline lacks (20 today).
AC-6 amendment accepted by the lead (2026-12-05 review triage): the original clause could not pass on master without editing unrelated files.

**Sign-out e2e added (review finding, 2026-12-05).** No spec signed out, yet 7.4.15's GHSA-478v fix
changes how Duende's end-session endpoint checks `id_token_hint`. `tests/e2e/tests/auth-logout.spec.ts`
signs in on its own (empty context, so the saved `.auth/` sessions stay valid), and tells the
providers apart by their discovery document's `revocation_endpoint` (`/connect/revocation` is
Duende, `/connect/revoke` OpenIdentity.App). On Duende it asserts no logout prompt and a link back
to the SPA's post-logout URI; on OpenIddict it confirms that provider's prompt, which
OpenIdentity.App always shows by design, so the spec also passes when the suite runs against
OpenIddict.

**Other outdated packages stay.** Aspire 17, OpenTelemetry 1.21, Refit 17, FluentValidation 12.2,
Moq 4.21 etc. carry no advisory (`dotnet list --outdated`); upgrading them is not a security fix.

## Gotchas
**NuGet audit cannot see the identity vendors' advisories.** Duende and OpenIddict publish GitHub
repository advisories, often without a CVE, that never reached the global database (`GET
/advisories/<id>` → 404 for all ten), so `dotnet list package --vulnerable` said "no vulnerable
packages" for Duende 7.4.7 with two criticals open. Promoted to identity.md and
`docs/PACKAGE_MANAGEMENT.md`.

**Duende deprecates every superseded patch.** All 7.4.0–7.4.14 carry "CriticalBugs"; 7.4.15 will too
once 7.4.16 ships. Promoted to identity.md.

**OpenIddict 7.9+ has a net11.0 dependency group that requires EF Core 11**, and OpenIddict.Quartz
7.7+ needs Quartz 4 — the EF Core 10 hold now also holds OpenIddict. Promoted to stack.md.

**`pnpm update` dropped the `(supports-color@7.2.0)` peer suffixes** from many lockfile snapshot
keys. The versions are unchanged; it is lockfile churn, not an upgrade.

**Duende sign-out stops on Identity.API's signed-out page.** `AccountOptions.AutomaticRedirectAfterSignOut`
is `false`, so `LoggedOut.cshtml` renders no meta refresh even though its text says "Redirecting you
back … in a moment"; the user must click "Return to mango-spa". OpenIdentity.App instead always asks
"Do you want to end your session?" and then redirects. The sign-out spec follows each flow; the UX
mismatch is pre-existing and out of scope. Promoted to identity.md.

**The Facts lint flags backticked identifiers missing from `src/`, even when the memory says they
are absent on purpose** (e.g. an option this repo does not set). Name them without backticks or
allowlist them with a reason.

## Open Questions
See `specs/dependency-updates-2026-12/open-questions.md` (OQ-1 … OQ-4, all decided 2026-12-05).

## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-05
Delegated by the lead as one of six parallel tickets (worktree, branch
`fix/SEC-DEPS-003-dependency-updates`). Baseline build of `origin/master`: 107 warnings, 0 errors.
Scans: pnpm audit mango-ui 2 moderate (`minimatch`), e2e clean; NuGet vulnerable clean; deprecated
Duende 7.4.7 + xunit 2.9.3. Read NuGet registration data, Duende's and OpenIddict's advisory pages
and Duende's licensing docs; found ten vendor advisories missing from the global database. Wrote
the spec and OQ-1…OQ-4 (all decided under the user's blanket approval), then implemented:
typescript-eslint 8.74.0 (minimatch 11.0.10), Duende 7.4.15, SemanticKernel pin removed. Verified:
build 0 errors / 107 warnings (identical set), 565/565 tests, SPA lint + build, e2e typecheck, both
pnpm audits clean, NuGet vulnerable clean, deprecated down to xunit only. Filed CHORE-XUNIT3-001 and
SEC-DEPS-004. Status `awaiting_approval`: implementation done; waiting on lead review + e2e (AC-8,
AC-10).

Review triage (lead, same day): the independent review approved the branch with five findings, all
applied. Added `tests/e2e/tests/auth-logout.spec.ts` (no spec signed out, and 7.4.15 changes
end-session `id_token_hint` handling) plus its README row; tightened AC-10 (no prompt, back on the
SPA's post-logout URI, signed out); AC-6 now uses the `origin/master` format baseline (20 findings:
13 CHARSET, 7 FINALNEWLINE; I had miscounted 21) and the lead accepted the amendment; licence docs no
longer claim the key can never come from configuration; OQ-2's matrix has no Unknown rating;
frontend-spa.md says the floor keeps minimatch on 11.x and the lockfile pins 11.0.10. While writing
the spec found that Duende's sign-out stops on its signed-out page (no auto-redirect); recorded as a
gotcha and in identity.md.

Lead e2e (same day, AppHost from this worktree, Duende default, branch at `331840b`):
`pnpm --dir tests/e2e test` -> 48 passed (1.2m), exit 0. `auth.setup.ts` signed in the seed customer
and admin on Duende 7.4.15; `auth-logout.spec.ts` "signs out at the identity provider and returns to
the SPA signed out" passed (4.5s); the three Vietnamese specs passed (`coupons.spec.ts:254`,
`low-stock.spec.ts:172`, `low-stock.spec.ts:213`). AC-10 ticked. The suite only proved EN → VI, so
added `tests/e2e/tests/language.spec.ts` "switches the navbar from English to Vietnamese and back"
(signed out; Login button and selector label checked after each switch) plus its README row;
typecheck exit 0. AC-8 stays open for the lead's run of it.

Lead run of `language.spec.ts` (`1d99d99`) against a running stack: `1 passed` — EN → VI → EN
verified; AC-8 ticked. All ACs are met; the ticket waits on PR merge (then `completed` / spec `shipped`).
