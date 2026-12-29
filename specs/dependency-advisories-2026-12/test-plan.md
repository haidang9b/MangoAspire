# Test plan

## Coverage strategy
No behaviour changes, so there is no new xUnit test: the scan is the failing check (23 of 31 projects
today) that must turn green. The existing suites prove nothing broke, and e2e proves sign-in on both
identity providers.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |              |             |     x      |        |
| AC-2  |              |             |     x      |        |
| AC-3  |      x       |             |     x      |        |
| AC-4  |              |             |     x      |        |
| AC-5  |              |      x      |            |        |
| AC-6  |              |      x      |            |        |
| AC-7  |              |             |     x      |        |
| AC-8  |              |             |            |   x    |

## Scenarios
- Priority 1 (main flow): the scan is clean; sign-in, cart, checkout and admin pages pass e2e on Duende.
- Priority 2 (functional): sign-in and sign-out on OpenIddict; every service starts and migrates its
  database on EF Core 10.0.16.
- Priority 3 (unhappy / permission): the existing e2e and xUnit tests for rejected tokens and roles.
- Priority 4 (UI / rare): none.

## Risks
- Two `cart-toast.spec.ts` tests already fail on `master` (CART-TOAST-001's open point), so AC-5
  compares with `master` instead of asking for zero failures.
- The two e2e runs share one set of dev volumes and ports, so they run one after the other.
- Advisories keep coming. A new one published before the merge is handled here only if it is the same
  kind of patch bump.
