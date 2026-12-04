# Test plan

## Coverage strategy
Handlers and validators are unit-tested in `tests/Services/Coupons.API.Tests` against the EF Core
in-memory provider. The admin policy is tested through `IAuthorizationService`; that the right
endpoints carry it is tested by mapping the routes on a bare `WebApplication` and reading endpoint
metadata. ShoppingCart's handling of a null lookup is already covered by its own tests. The SPA has
no test runner, so its AC maps to lint/build plus a manual check.

| AC   | Unit (xUnit) | Integration | Lint/Build | Manual |
|------|--------------|-------------|------------|--------|
| AC-1 |      x       |             |            |        |
| AC-2 |      x       |             |            |        |
| AC-3 |      x       |             |            |        |
| AC-4 |      x       |             |            |        |
| AC-5 |      x       |             |            |        |
| AC-6 |      x       |             |            |        |
| AC-7 |      x       |             |            |   x    |
| AC-8 |              |             |     x      |   x    |
| AC-9 |      x       |             |            |        |

## Scenarios
- Priority 1: list returns active and inactive coupons; create saves an active upper-cased coupon;
  update changes amount and active flag; inactive coupon is invisible to the public lookup.
- Priority 2: validators refuse empty, over-long and malformed codes and non-positive amounts.
- Priority 3: duplicate code in another letter case; unknown id on update; anonymous, customer and
  scope-less callers refused; public lookup still anonymous.
- Priority 4: SPA create/edit modal, deactivate/reactivate buttons, navbar link, VI strings.

## Risks
- The end-to-end admin check (real token through the gateway) needs the Aspire stack and an admin
  login; it is manual.
- The unique index is created on existing data; the seeded codes are distinct, but a hand-edited
  database with duplicate codes would fail the migration.
