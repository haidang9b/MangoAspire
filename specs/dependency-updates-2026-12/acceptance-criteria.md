# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given the mango-ui lockfile, when `pnpm audit` runs in `src/UI/mango-ui`, then it reports no known vulnerabilities, with `minimatch` resolved to 11.0.8 or later through `typescript-eslint` and no `pnpm.overrides` entry
- [ ] AC-2: Given the `tests/e2e` lockfile, when `pnpm audit` runs in `tests/e2e`, then it reports no known vulnerabilities
- [ ] AC-3: Given the updated SPA dependencies, when `pnpm --dir src/UI/mango-ui lint` and `build` run, then both exit 0 and the `~` holds in `package.json` (`eslint-plugin-react-hooks`, `react`, `react-dom`, `@types/react`, `@types/react-dom`) are unchanged
- [ ] AC-4: Given `Directory.Packages.props`, when the solution restores and builds, then it has no `Microsoft.SemanticKernel.Abstractions` entry, no project references that package directly, and `ChatAgent.App` still resolves it transitively at the `Microsoft.SemanticKernel` version
- [ ] AC-5: Given the solution after the change, when `dotnet list MangoAspire.sln package --vulnerable --include-transitive` runs, then every project reports no vulnerable packages
- [ ] AC-6: Given the solution after the change, when `dotnet build MangoAspire.sln`, `dotnet test MangoAspire.sln` and `dotnet format --verify-no-changes MangoAspire.sln` run, then the build has 0 errors and no warning the 107-warning baseline lacks, every test passes, and format reports no changes
- [ ] AC-7: Given i18next 26 in the SPA, when its dependencies install and build, then `react-i18next` declares that i18next version inside its peer range and the SPA sets none of the options i18next 26.0.0 removed (`initImmediate`, `interpolation.format`, `showSupportNotice`, `simplifyPluralSuffix`)
- [ ] AC-8: Given the running SPA in English, when the user picks VI in the navbar language selector and then EN, then the labels switch to Vietnamese and back to English
- [ ] AC-9: Given `Directory.Packages.props`, when `Identity.API` restores, then `Duende.IdentityServer` and `Duende.IdentityServer.AspNetIdentity` resolve to 7.4.15 and `dotnet list MangoAspire.sln package --deprecated` no longer lists Duende (OQ-1)
- [ ] AC-10: Given the stack running with `IdentityType=Duende`, when the e2e seed users sign in through the SPA and sign out, then both succeed on Duende 7.4.15 (OQ-1)
- [ ] AC-11: Given the human docs, when a reader looks up the identity provider switch in `docs/architecture/overview.md`, then it states that no Duende licence key is configured, that Duende allows this only for development, testing and personal projects, and that a production deployment needs a key (Community Edition if eligible) or `IdentityType=OpenIddict` (OQ-2)
- [ ] AC-12: Given the xunit 2.9.3 Legacy deprecation, when this ticket is done, then `.agent/tickets/CHORE-XUNIT3-001/ticket.md` exists with `kind: chore`, `status: not_started` and a migration plan, and `Directory.Packages.props` still pins `xunit` 2.9.3 (OQ-3)
- [ ] AC-13: Given the OpenIddict 7.6.0 vendor advisories, when this ticket is done, then each one is recorded with its exposure and the EF Core 11 / Quartz 4 blocker in `.agent/memory/domains/identity.md`, and `.agent/tickets/SEC-DEPS-004/ticket.md` exists with `kind: security` and `status: not_started` (OQ-4)

## Non-functional
- [ ] Security: no new endpoint or unauthenticated surface, and no licence key, secret or `keys/*.json` committed
- Performance: not applicable (no runtime code change).
- Accessibility: not applicable (no UI change).

## Out of scope (reminder)
- Upgrading packages that carry no advisory (Aspire 17, OpenTelemetry, Refit, …).
- The EF Core 11 lift, OpenIddict 7.10.1 and Quartz 4 (SEC-DEPS-004).
- The xunit.v3 migration itself (CHORE-XUNIT3-001).
- Lifting the SPA's `~` version holds.
- The CI audit gate (CI-GATE-001) and choosing one identity provider (REFACTOR-IDP-001).
