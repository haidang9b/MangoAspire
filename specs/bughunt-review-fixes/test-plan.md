# Test plan

## Coverage strategy
Backend logic is covered by xUnit + Moq + Shouldly tests in the existing test projects, each written
red first. Identity.API and Mango.Web have no test project (TEST-INT-001), so their ACs are covered
by a build plus a manual check. The SPA has no test runner, so its ACs map to
`pnpm --dir src/UI/mango-ui lint` and `build` plus a manual check. Configuration-only ACs are
checked by reading the changed file.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |              |             |     x      |   x    |
| AC-4  |              |             |     x      |   x    |
| AC-5  |              |             |     x      |   x    |
| AC-6  |              |             |     x      |   x    |
| AC-7  |              |             |     x      |   x    |
| AC-8  |              |             |     x      |   x    |
| AC-9  |      x       |             |            |        |
| AC-10 |      x       |             |            |        |
| AC-11 |      x       |             |            |        |
| AC-12 |      x       |             |            |        |
| AC-13 |      x       |             |            |        |
| AC-14 |      x       |             |            |        |
| AC-15 |      x       |             |            |        |
| AC-16 |      x       |             |            |        |
| AC-17 |      x       |             |            |        |
| AC-18 |              |             |     x      |        |
| AC-19 |      x       |             |            |        |
| AC-20 |      x       |             |            |        |
| AC-21 |      x       |             |            |        |
| AC-22 |      x       |             |            |        |
| AC-23 |      x       |             |            |        |
| AC-24 |      x       |             |            |        |
| AC-25 |              |             |     x      |   x    |
| AC-26 |              |             |     x      |   x    |
| AC-27 |              |             |     x      |   x    |
| AC-28 |              |             |     x      |   x    |
| AC-29 |              |             |     x      |   x    |
| AC-30 |              |             |     x      |   x    |
| AC-31 |              |             |     x      |        |
| AC-32 |              |             |     x      |   x    |
| AC-33 |              |             |     x      |   x    |
| AC-34 |      x       |             |            |        |
| AC-35 |      x       |             |            |        |
| AC-36 |      x       |             |            |        |
| AC-37 |      x       |             |            |        |
| AC-38 |              |             |     x      |   x    |
| AC-39 |              |             |     x      |   x    |
| AC-40 |      x       |             |            |        |
| AC-41 |              |             |     x      |   x    |
| AC-42 |      x       |             |            |        |
| AC-43 |      x       |             |            |        |

## Scenarios
- Priority 1 (security): C1 role claims with and without membership; D1 a write tool over the cap
  through the real kernel path; lockout after 5 failures; 429 from the login limiter.
- Priority 2 (money and checkout): A2 transient handler failure then success, and a poison message;
  A1 broker down at first connect; E1 stale cart on the checkout page; F6 control characters.
- Priority 3 (unhappy / edge): pagination at `int.MaxValue` and above 100 rows; http authority in
  Development and Production; 500 body in Production and Development; GUID digits in grounding;
  a blocked question followed by a short allowed one; content changing mid-embedding; Unicode Tag
  characters; Duende registration with blank names.
- Priority 4 (UI): pickup default east and west of UTC; Back after sign-in; Mango.Web expired token,
  refused checkout, antiforgery on every form, `&` in descriptions, product edit with `Version`.

## Risks
- Identity.API and Mango.Web changes have no automated test; the manual checks above stand in.
- Lockout and the login rate limiter need a running provider to see end to end.
- The A1 and A2 tests use mocks of RabbitMQ.Client; a real broker outage is checked by hand.
