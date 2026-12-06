# Test plan

## Coverage strategy
No runtime code changes, so no new xUnit tests: the change is package pins, a lockfile, docs and
tickets. The existing suite (`dotnet test MangoAspire.sln`) is the regression net for the backend;
the dependency scanners, lint and build cover the SPA (no frontend test runner exists). The lead's
Playwright run against the AppHost covers sign-in on Duende 7.4.15 (`auth.setup.ts`), sign-out on
it (`auth-logout.spec.ts`, added by this ticket: 7.4.15's GHSA-478v-p4g7-f7g4 fix changes how the
end-session endpoint checks `id_token_hint`, and no earlier spec signed out) and EN↔VI switching
on i18next 26. Document and ticket ACs are checked by reading the files plus
`scripts/sync-agent-harness.ps1 -Check`.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |              |             |     x      |        |
| AC-2  |              |             |     x      |        |
| AC-3  |              |             |     x      |        |
| AC-4  |              |             |     x      |        |
| AC-5  |              |             |     x      |        |
| AC-6  |      x       |             |     x      |        |
| AC-7  |              |             |     x      |        |
| AC-8  |              |             |            |   x    |
| AC-9  |              |             |     x      |        |
| AC-10 |              |             |            |   x    |
| AC-11 |              |             |            |   x    |
| AC-12 |              |             |            |   x    |
| AC-13 |              |             |            |   x    |

"Lint/Build" here also covers the scanners: `pnpm audit`, `dotnet list package --vulnerable`,
`--deprecated` and `pnpm ls` / `pnpm why`. "Manual" for AC-8 and AC-10 is the lead's e2e run.

## Scenarios
- Priority 1 (main flow):
  - `pnpm audit` in `src/UI/mango-ui` and `tests/e2e` → no known vulnerabilities (AC-1, AC-2).
  - `pnpm why minimatch` → 11.x under `@typescript-eslint/typescript-estree`, 3.1.5 under eslint (AC-1).
  - `dotnet list … --vulnerable --include-transitive` and `--deprecated` (AC-5, AC-9).
  - Duende sign-in: `tests/e2e/tests/auth.setup.ts` signs in the seed customer and admin (AC-10,
    lead e2e).
  - Duende sign-out: `tests/e2e/tests/auth-logout.spec.ts` "signs out at the identity provider and
    returns to the SPA signed out" — its own empty browser context, no "Would you like to logout?"
    prompt, the signed-out page links to the SPA's post-logout URI, back on the SPA with the Login
    button, and a new sign-in asks for credentials (AC-10, lead e2e).
- Priority 2 (functional):
  - Build and full test run against the 107-warning baseline; format check against the
    `origin/master` baseline of 20 findings (AC-6).
  - `pnpm --dir src/UI/mango-ui lint` and `build`; `pnpm --dir tests/e2e typecheck` (AC-3).
  - `ChatAgent.App` restore resolves `Microsoft.SemanticKernel.Abstractions` 1.78.0 (AC-4).
- Priority 3 (edge):
  - i18next 26: `pnpm ls` shows no unmet peer for `react-i18next`; grep for the removed options (AC-7).
  - EN↔VI switching: `tests/e2e/tests/language.spec.ts` ("switches the navbar from English to
    Vietnamese and back", added by this ticket: signed out, EN → VI → EN on the navbar's Login button
    and the selector's label); `low-stock.spec.ts` ("shows Vietnamese labels after switching the
    language") and `coupons.spec.ts` (Vietnamese duplicate-code message) cover EN → VI on admin
    pages (AC-8, lead e2e).
- Priority 4 (docs and tickets): read `docs/architecture/overview.md`, the two new tickets and
  `.agent/memory/domains/identity.md` (AC-11, AC-12, AC-13).

## Risks
- Vendor advisories outside the GitHub global database are invisible to every scanner used here;
  they were found by reading the vendors' advisory pages, which no command repeats automatically.
- Duende 7.4.15 behaviour is covered only by e2e; `Identity.API` has no unit tests.
- OpenIddict keeps two medium advisories until SEC-DEPS-004 (documented residual).
