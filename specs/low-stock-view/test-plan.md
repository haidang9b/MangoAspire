# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly in `tests/Services/Products.API.Tests/`, using the EF Core
in-memory provider as the existing feature tests do. Tests insert their own rows, except the seed
test: `EnsureCreatedAsync` applies the `HasData` seed, so AC-1 is covered at unit level too. The
SPA has no unit test runner. Its ACs map to Lint/Build (`pnpm --dir src/UI/mango-ui lint` and
`build`) and to the Playwright suite against the running stack,
`tests/e2e/tests/low-stock.spec.ts` (`pnpm --dir tests/e2e test`; see `tests/e2e/README.md`).

| AC    | Unit (xUnit) | E2E (Playwright) | Lint/Build |
|-------|--------------|------------------|------------|
| AC-1  |      x       |        x         |            |
| AC-2  |      x       |                  |            |
| AC-3  |      x       |        x         |            |
| AC-4  |      x       |        x         |            |
| AC-5  |      x       |                  |            |
| AC-6  |      x       |                  |            |
| AC-7  |      x       |                  |            |
| AC-8  |      x       |                  |            |
| AC-9  |      x       |                  |            |
| AC-10 |      x       |        x         |            |
| AC-11 |      x       |                  |            |
| AC-12 |      x       |        x         |            |
| AC-13 |      x       |        x         |            |
| AC-14 |      x       |                  |            |
| AC-15 |              |        x         |            |
| AC-16 |              |        x         |     x      |
| AC-17 |              |        x         |     x      |
| AC-18 |              |        x         |            |
| AC-19 |              |        x         |            |
| AC-20 |              |        x         |     x      |
| AC-21 |              |        x         |     x      |
| AC-22 |              |                  |     x      |
| AC-23 |              |                  |     x      |
| AC-24 |      x       |        x         |            |

## Scenarios
- Priority 1 (main flow): read settings; update the threshold; stock levels flag products strictly
  below the threshold and sort low-first.
- Priority 2 (validation): each value type's accept and reject cases (AC-3 to AC-8); validator
  bounds (AC-11); threshold ≥ 0 (AC-10).
- Priority 3 (unhappy / edge): unknown key (AC-9); missing or unparsable threshold falls back to
  10 (AC-14); threshold 0 flags nothing; empty catalogue.
- Priority 4 (UI): chart in light and dark themes; 375 px width; Vietnamese labels; non-admin
  access.

## Risks
- The SPA's chart and settings page have no unit tests. Their ACs rest on lint, build and the
  Playwright suite, which needs the running stack (AppHost, gateway, identity provider, Postgres).
- AC-15 depends on the gateway route; a typo there shows up only at runtime, or in the e2e run.
- The e2e tests change the shared reorder threshold and restore it after each test. A run aborted
  mid-test can leave a different threshold behind; reset it on `/admin/settings`.
- `/api/settings` depends on the identity provider being reachable from `Products.API`
  (`ServiceUrls__IdentityApp`): if that variable is missing, every call there returns 401. The
  e2e auth tests (AC-24) catch that.
