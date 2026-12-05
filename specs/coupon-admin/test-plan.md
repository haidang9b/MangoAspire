# Test plan

## Coverage strategy
Handlers and validators are unit-tested in `tests/Services/Coupons.API.Tests` against the EF Core
in-memory provider. The admin policy is tested through `IAuthorizationService`; that the right
endpoints carry it is tested by mapping the routes on a bare `WebApplication` and reading endpoint
metadata. ShoppingCart's handling of a null lookup is already covered by its own tests. The SPA has
no unit-test runner, so its AC maps to lint/build plus the Playwright suite. "Integration" below is
`tests/e2e/tests/coupons.spec.ts`, run against the live AppHost (`pnpm --dir tests/e2e test`).

| AC   | Unit (xUnit) | Integration | Lint/Build | Manual |
|------|--------------|-------------|------------|--------|
| AC-1 |      x       |      x      |            |        |
| AC-2 |      x       |      x      |            |        |
| AC-3 |      x       |      x      |            |        |
| AC-4 |      x       |      x      |            |        |
| AC-5 |      x       |      x      |            |        |
| AC-6 |      x       |      x      |            |        |
| AC-7 |      x       |      x      |            |        |
| AC-8 |              |      x      |     x      |        |
| AC-9 |      x       |      x      |            |        |
| AC-10|      x       |      x      |            |        |

## Scenarios
- Priority 1: list returns active and inactive coupons; create saves an active upper-cased coupon;
  update changes amount and active flag; inactive coupon is invisible to the public lookup.
- Priority 2: validators refuse empty, over-long and malformed codes and non-positive amounts.
- Priority 3: duplicate code in another letter case; unknown id on update; anonymous, customer and
  scope-less callers refused; public lookup still anonymous. (Superseded 2026-12-05: the lookup now
  refuses anonymous callers, `specs/token-audience/` OQ-1.)
- Priority 4: SPA create/edit modal, deactivate/reactivate buttons, navbar link, VI strings.

## Risks
- The Playwright suite needs the Aspire stack running and changes local data: each run adds a few
  `E2E…` coupons (left inactive; coupons cannot be deleted) and empties the customer's cart.
- The home page's seeded product images point at a storage account that no longer resolves, so
  browser tests that must see a clean console open `/admin/coupons` directly.
- The unique index is created on existing data; the seeded codes are distinct, but a hand-edited
  database with duplicate codes would fail the migration.
