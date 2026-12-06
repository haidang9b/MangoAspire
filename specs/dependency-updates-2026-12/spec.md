# Dependency updates since SEC-DEPS-002 (December 2026)

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-05

## Problem

Security finding, severity **Medium** in the backlog (P1), raised to **High** by this ticket's scan.
Source: `docs/audits/2026-12-05-security-tech-debt-backlog.md` §12 (SEC-DEPS-003). Dependabot
already moved `i18next` to 26 (#44) and `cross-spawn` to 7.1.2 (#61). Scans on 2026-12-05 show
what remains:

- **SPA (dev only).** `pnpm audit` in `src/UI/mango-ui` reports two moderate `minimatch` 10.2.6
  advisories through `typescript-eslint`: GHSA-g3hv-75wg-m249 (the accepted residual in
  `.agent/memory/domains/frontend-spa.md`) and GHSA-c859-jr93-m5j4 (new, fixed in 11.0.8).
  `typescript-eslint` 8.73.0 and later declare `minimatch ^11.0.1`, so the residual's recheck
  condition ("when typescript-eslint widens the range") is met. `tests/e2e` is clean.
- **Duende IdentityServer 7.4.7** (`Identity.API`) is deprecated on NuGet ("CriticalBugs"). Duende's
  own repository advisories list five that affect 7.4.7: GHSA-qqfr-626g-64rp and
  GHSA-mv65-jhg4-3qh6 (critical), GHSA-mxv6-xwqj-ww2p (high), GHSA-478v-p4g7-f7g4 and
  GHSA-4xw7-58r7-8h6h (medium). None of them is in the GitHub global advisory database, so
  `dotnet list package --vulnerable` reports the solution clean. No Duende licence key is
  configured.
- **OpenIddict 7.6.0** (`OpenIdentity.App`) has five repository advisories of the same kind
  (GHSA-9g9r-8cxh-q5wq high; GHSA-46m5-h4wg-43f6, GHSA-7rcv-637m-gmc3, GHSA-cxgj-hwwh-855g,
  GHSA-925x-4h4v-2792 medium), also invisible to NuGet audit. The first fixed version, 7.10.1, needs
  EF Core 11 and Quartz 4.
- **Housekeeping.** `Microsoft.SemanticKernel.Abstractions` 1.70.0 is pinned in
  `Directory.Packages.props` but referenced by no project. `xunit` 2.9.3 is deprecated as "Legacy"
  in favour of xunit.v3 (9 test projects).
- **i18next 26** is a major upgrade that landed through Dependabot with no recorded check of
  language switching.

## User & outcome

- **Developers and the security lead:** the dependency scans are clean or every remaining finding
  is a documented residual with a reason, and the default dev identity provider carries no known
  advisory.
- **Shoppers (EN/VI):** nothing visible changes. Signing in and out, and switching between English
  and Vietnamese, keep working.

## Scope

### In
- Clear the two `minimatch` advisories in the SPA lockfile and retire the accepted residual.
- Remove the unused `Microsoft.SemanticKernel.Abstractions` pin.
- Check the i18next 26 language-switching code path (react-i18next compatibility, removed options,
  the navbar language selector); the runtime check is the lead's e2e run.
- Re-run the NuGet and pnpm scans and handle anything new.
- Duende: move `Duende.IdentityServer` and `Duende.IdentityServer.AspNetIdentity` to 7.4.15, the
  latest 7.4.x patch and the only one not deprecated (OQ-1).
- Duende licence: document that no key is configured, which uses that covers, and what a production
  deployment needs, in `docs/architecture/overview.md` and the identity memory (OQ-2).
- xunit.v3: plan it in a split chore ticket, `CHORE-XUNIT3-001`, `status: not_started` (OQ-3).
- OpenIddict: record the five advisories as a residual with their exposure, and split the fix into
  `SEC-DEPS-004` (EF Core 11 lift, then OpenIddict 7.10.1 and Quartz 4), `status: not_started` (OQ-4).

### Out
- Every other outdated package (Aspire 17, OpenTelemetry 1.21, Refit 17, FluentValidation 12.2,
  Moq 4.21, …): none carries an advisory.
- Lifting the EF Core 10 hold, Duende 8, Quartz 4 (follow-up `SEC-DEPS-004`).
- The CI audit gate (CI-GATE-001) and the identity-provider decision (REFACTOR-IDP-001).
- Migrating the tests to xunit.v3 (follow-up `CHORE-XUNIT3-001`).
- Lifting the deliberate `~` holds in `src/UI/mango-ui/package.json`.

## Constraints & assumptions

- **Technical impact.** No feature slice, handler, validator, DTO, route, `DbContext`, migration,
  integration event or frontend component changes. Files: `Directory.Packages.props` (Duende and
  SemanticKernel lines only), `src/UI/mango-ui/package.json` and `pnpm-lock.yaml`
  (`typescript-eslint` only), docs and memory.
- Versions live only in `Directory.Packages.props`; pnpm, never npm (`AGENTS.md`).
- The `~` holds in `frontend-spa.md` stay: `eslint-plugin-react-hooks ~7.0.1`, `react`,
  `react-dom`, `@types/react`, `@types/react-dom ~19.2.x`. A blanket `pnpm update` would re-resolve
  everything in range, so only `typescript-eslint` is updated.
- Hotspot files are shared with parallel tickets: change only the needed lines, with no reordering
  or reformatting.
- **Edge cases.** Auth under both providers: Duende is what `dotnet run` (launchSettings `https`
  profile) and `scripts/run-app.ps1` start by default, so the lead's e2e exercises it; OpenIddict
  is unchanged. i18n: EN/VI resources are bundled inline (`src/i18n.ts`), there is no language
  detector, and plurals use the v4 `_one` / `_other` suffixes.
- Duende 7.4.15 targets the same frameworks as 7.4.7 (net8.0, net9.0, net10.0); its only
  dependency change is `Microsoft.AspNetCore.Authentication.OpenIdConnect` ≥ 10.0.13.
- A v7 Duende licence key can only be set through `options.LicenseKey` or a `Duende_License.key`
  file; configuration keys arrive in v8 (Duende licensing docs).
- Assumption: the repository runs for development, testing and learning only, with no production
  deployment of `Identity.API` (repo owner to confirm; see OQ-2).

## Open questions
- [x] OQ-1: Should Duende IdentityServer move to the latest 7.4.x patch now, while REFACTOR-IDP-001 has not decided whether Duende stays? — owner: security lead (repo owner)
- [x] OQ-2: With no Duende licence key configured, what licence position does the repository take? — owner: repo owner (licensee)
- [x] OQ-3: Should the xunit.v3 migration happen in this ticket or in its own ticket? — owner: PO (repo owner)
- [x] OQ-4: How do we handle the OpenIddict 7.6.0 advisories, whose fix needs EF Core 11 and Quartz 4? — owner: security lead (repo owner)

All four were decided on 2026-12-05 by the user (repo owner, acting PO) in the Claude Code lead
session ("auto approved, auto choice"), adopting each PO recommendation; see
[open-questions.md](open-questions.md). Scope above reflects the decisions; their ACs are AC-9 to
AC-13.

## Related
- Ticket: `.agent/tickets/SEC-DEPS-003/ticket.md`
- Precedent: `.agent/tickets/SEC-DEPS-001/ticket.md`, `.agent/tickets/SEC-DEPS-002/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
