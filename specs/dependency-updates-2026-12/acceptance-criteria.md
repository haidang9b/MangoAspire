# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given the mango-ui lockfile, when `pnpm audit` runs in `src/UI/mango-ui`, then it reports no known vulnerabilities, with `minimatch` resolved to 11.0.8 or later through `typescript-eslint` and no `pnpm.overrides` entry
  - Evidence: `pnpm audit` (in `src/UI/mango-ui`, 2026-12-05) -> "No known vulnerabilities found" (before: 2 moderate, GHSA-g3hv-75wg-m249 and GHSA-c859-jr93-m5j4). `pnpm why minimatch` -> `minimatch 11.0.10` under `@typescript-eslint/typescript-estree 8.74.0`, `minimatch 3.1.5` under eslint. `grep -n overrides package.json` -> no match.
- [x] AC-2: Given the `tests/e2e` lockfile, when `pnpm audit` runs in `tests/e2e`, then it reports no known vulnerabilities
  - Evidence: `pnpm audit` (in `tests/e2e`, before and after) -> "No known vulnerabilities found". `pnpm --dir tests/e2e typecheck` -> exit 0.
- [x] AC-3: Given the updated SPA dependencies, when `pnpm --dir src/UI/mango-ui lint` and `build` run, then both exit 0 and the `~` holds in `package.json` (`eslint-plugin-react-hooks`, `react`, `react-dom`, `@types/react`, `@types/react-dom`) are unchanged
  - Evidence: `pnpm --dir src/UI/mango-ui lint` -> exit 0, no findings. `pnpm --dir src/UI/mango-ui build` -> "✓ built" (main chunk `index-*.js` 306.66 kB, `components-*.js` 198.94 kB). `git diff origin/master -- src/UI/mango-ui/package.json` -> one line, `"typescript-eslint": "^8.72.2"` -> `"^8.74.0"`; the lockfile's importer section changes only that version.
- [x] AC-4: Given `Directory.Packages.props`, when the solution restores and builds, then it has no `Microsoft.SemanticKernel.Abstractions` entry, no project references that package directly, and `ChatAgent.App` still resolves it transitively at the `Microsoft.SemanticKernel` version
  - Evidence: `git grep -n "SemanticKernel.Abstractions" -- '*.props' '*.csproj' '*.targets'` -> exit 1 (no match). `src/Services/ChatAgent.App/obj/project.assets.json` -> `"Microsoft.SemanticKernel.Abstractions/1.78.0"` beside `"Microsoft.SemanticKernel/1.78.0"`. `dotnet build MangoAspire.sln` -> "0 Error(s)".
- [x] AC-5: Given the solution after the change, when `dotnet list MangoAspire.sln package --vulnerable --include-transitive` runs, then every project reports no vulnerable packages
  - Evidence: `dotnet list MangoAspire.sln package --vulnerable --include-transitive` -> 30 × "has no vulnerable packages given the current sources", no project with vulnerable packages (`docker-compose.dcproj` is skipped as non-PackageReference, as before).
- [x] AC-6: Given the solution after the change, when `dotnet build MangoAspire.sln`, `dotnet test MangoAspire.sln` and `dotnet format --verify-no-changes MangoAspire.sln` run, then the build has 0 errors and no warning the 107-warning baseline lacks, every test passes, and `dotnet format --verify-no-changes` reports no finding that the origin/master baseline lacks (20 today)
  - Evidence: `dotnet build MangoAspire.sln` -> "107 Warning(s)", "0 Error(s)"; the sorted unique warning lines diffed against the baseline build of `origin/master` with `comm` -> 0 new, 0 gone. `dotnet test MangoAspire.sln` -> 9 test projects, Passed: 565, Failed: 0. `dotnet format --verify-no-changes MangoAspire.sln` -> exit 2 on 20 findings (13 CHARSET, 7 FINALNEWLINE), the same 20 the reviewer measured on `origin/master`; `git diff --name-only origin/master` lists no `.cs` file (see the ticket's Decisions for the AC amendment).
- [x] AC-7: Given i18next 26 in the SPA, when its dependencies install and build, then `react-i18next` declares that i18next version inside its peer range and the SPA sets none of the options i18next 26.0.0 removed (`initImmediate`, `interpolation.format`, `showSupportNotice`, `simplifyPluralSuffix`)
  - Evidence: `pnpm ls i18next react-i18next` -> `i18next 26.7.2`, `react-i18next 16.6.6`; `pnpm view react-i18next@16.6.6 peerDependencies` -> `i18next: '>= 25.10.9'`; `pnpm install --frozen-lockfile` -> no peer-dependency warning. `grep -rn -E "initImmediate|showSupportNotice|simplifyPluralSuffix|compatibilityJSON|interpolation\.format" src` -> exit 1 (no match); `src/i18n.ts` sets only `resources`, `lng`, `fallbackLng` and `interpolation.escapeValue`. `pnpm --dir src/UI/mango-ui build` (runs `tsc -b`) -> exit 0.
- [x] AC-8: Given the running SPA in English, when the user picks VI in the navbar language selector and then EN, then the labels switch to Vietnamese and back to English
  - Evidence: lead run 2026-12-05 of `1d99d99`'s `tests/e2e/tests/language.spec.ts` against a running stack (AppHost from the REL-PAY-001 worktree; the runtime SPA is identical, since this branch changes only dev tooling): `pnpm --dir tests/e2e exec playwright test tests/language.spec.ts --no-deps` -> `✓ language selector › switches the navbar from English to Vietnamese and back (1.3s)`, `1 passed`. Earlier: `tests/e2e/tests/language.spec.ts` "switches the navbar from English to Vietnamese and back" (added after the first e2e run, which proved EN→VI only). Lead e2e 2026-12-05 on `331840b` (`pnpm --dir tests/e2e test` -> 48 passed) already passed the EN→VI half: `low-stock.spec.ts` "shows Vietnamese labels after switching the language" and "the rule is shown in Vietnamese when Vietnamese is selected", `coupons.spec.ts` "says a code is taken in Vietnamese when the page is in Vietnamese". `pnpm --dir tests/e2e typecheck` -> exit 0. Static path checked: `LanguageSelector` calls `i18n.changeLanguage(lng)`, and `useTranslation` re-renders on `languageChanged`.
- [x] AC-9: Given `Directory.Packages.props`, when `Identity.API` restores, then `Duende.IdentityServer` and `Duende.IdentityServer.AspNetIdentity` resolve to 7.4.15 and `dotnet list MangoAspire.sln package --deprecated` no longer lists Duende (OQ-1)
  - Evidence: `src/Services/Identity.API/obj/project.assets.json` -> `"Duende.IdentityServer/7.4.15"`, `"Duende.IdentityServer.AspNetIdentity/7.4.15"`, `"Duende.IdentityServer.Storage/7.4.15"`. `dotnet list MangoAspire.sln package --deprecated` -> only `xunit 2.9.3 Legacy` in the 9 test projects; `Identity.API` no longer listed (before: `Duende.IdentityServer 7.4.7 CriticalBugs`).
- [x] AC-10: Given the stack running with `IdentityType=Duende`, when the e2e seed users sign in through the SPA and sign out, then both succeed on Duende 7.4.15: sign-out shows no "Would you like to logout?" prompt, the browser ends back on the SPA's post-logout URI, and the SPA is signed out (OQ-1)
  - Evidence: lead e2e 2026-12-05 on `331840b`: `pnpm --dir tests/e2e test` -> 48 passed; `auth.setup.ts` and `auth-logout.spec.ts` › 'signs out at the identity provider and returns to the SPA signed out' passed on Duende 7.4.15.
- [x] AC-11: Given the human docs, when a reader looks up the identity provider switch in `docs/architecture/overview.md`, then it states that no Duende licence key is configured, that Duende allows this only for development, testing and personal projects, and that a production deployment needs a key (Community Edition if eligible) or `IdentityType=OpenIddict` (OQ-2)
  - Evidence: `grep -n "### Licensing" docs/architecture/overview.md` -> line 48, under "Identity Provider Switch"; its bullets state no key is configured, the development/testing/personal allowance, and the production need for a key (Community Edition) or `IdentityType=OpenIddict`.
- [x] AC-12: Given the xunit 2.9.3 Legacy deprecation, when this ticket is done, then `.agent/tickets/CHORE-XUNIT3-001/ticket.md` exists with `kind: chore`, `status: not_started` and a migration plan, and `Directory.Packages.props` still pins `xunit` 2.9.3 (OQ-3)
  - Evidence: `grep -n "^kind\|^status" .agent/tickets/CHORE-XUNIT3-001/ticket.md` -> `kind: chore` (line 3), `status: not_started` (line 4); its Plan holds sizing, steps and verification. `grep -n 'Include="xunit"' Directory.Packages.props` -> line 75, `Version="2.9.3"`.
- [x] AC-13: Given the OpenIddict 7.6.0 vendor advisories, when this ticket is done, then each one is recorded with its exposure and the EF Core 11 / Quartz 4 blocker in `.agent/memory/domains/identity.md`, and `.agent/tickets/SEC-DEPS-004/ticket.md` exists with `kind: security` and `status: not_started` (OQ-4)
  - Evidence: `grep -n "OpenIddict 7.6.0: accepted residual" .agent/memory/domains/identity.md` -> line 81, followed by all five advisory ids with their exposure and the EF Core 11 / Quartz 4 dependency. `grep -n "^kind\|^status" .agent/tickets/SEC-DEPS-004/ticket.md` -> `kind: security` (line 3), `status: not_started` (line 4).

## Non-functional
- [x] Security: no new endpoint or unauthenticated surface, and no licence key, secret or `keys/*.json` committed
  - Evidence: `git diff --name-only origin/master` -> package pins, the SPA manifest and lockfile, docs, memory, specs and tickets only; no `.cs` file, no `keys/*.json`, `tempkey.jwk` or `Duende_License.key`.
- Performance: not applicable (no runtime code change).
- Accessibility: not applicable (no UI change).

## Out of scope (reminder)
- Upgrading packages that carry no advisory (Aspire 17, OpenTelemetry, Refit, …).
- The EF Core 11 lift, OpenIddict 7.10.1 and Quartz 4 (SEC-DEPS-004).
- The xunit.v3 migration itself (CHORE-XUNIT3-001).
- Lifting the SPA's `~` version holds.
- The CI audit gate (CI-GATE-001) and choosing one identity provider (REFACTOR-IDP-001).
