# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly in `tests/Services/Products.API.Tests/`, using the EF Core
in-memory provider as the existing feature tests do. The in-memory provider does not apply
`HasData` seeds, so tests insert their own rows; AC-1 (the seeded row) is verified against the
generated migration and a running app. The SPA has no test runner, so its ACs map to Lint/Build
(`pnpm --dir src/UI/mango-ui lint` and `build`) or Manual.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |              |             |            |   x    |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |             |            |        |
| AC-7  |      x       |             |            |        |
| AC-8  |      x       |             |            |        |
| AC-9  |      x       |             |            |        |
| AC-10 |      x       |             |            |        |
| AC-11 |      x       |             |            |        |
| AC-12 |      x       |             |            |        |
| AC-13 |      x       |             |            |        |
| AC-14 |      x       |             |            |        |
| AC-15 |              |             |            |   x    |
| AC-16 |              |             |     x      |   x    |
| AC-17 |              |             |     x      |   x    |
| AC-18 |              |             |            |   x    |
| AC-19 |              |             |            |   x    |
| AC-20 |              |             |     x      |   x    |
| AC-21 |              |             |     x      |   x    |
| AC-22 |              |             |     x      |        |
| AC-23 |              |             |     x      |        |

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
- The SPA's chart and settings page have no automated tests; their ACs rest on lint, build and a
  manual pass in the running app (AppHost + gateway + Postgres).
- AC-15 depends on the gateway route; a typo there shows up only at runtime.
- `PUT /api/settings` inherits `Products.API`'s lack of authentication (see spec Constraints).
