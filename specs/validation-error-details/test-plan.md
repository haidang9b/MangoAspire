# Test plan

## Coverage strategy
Everything is server-side, so xUnit covers it. AC-1, AC-3 and AC-10 run the service's real pipeline and
validators behind the mapped route; validation stops the request before any database call.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |             |            |        |
| AC-7  |      x       |             |            |        |
| AC-8  |      x       |             |            |        |
| AC-9  |      x       |             |            |        |
| AC-10 |      x       |             |            |        |

## Scenarios
- Priority 1: two invalid fields on `POST /api/coupons`; the wrapped checkout body.
- Priority 2: one field breaking two rules; a business error; a success.
- Priority 3: a dead-lettered command with two invalid fields; a saga step's own failure; a message that
  repeats the submitted value.

## Where the tests go
- `tests/Mango.Infrastructure.Tests/`: `ValidationBehaviorTests` (AC-2, AC-9) and
  `ResultModelExtensionsTests` (AC-4, AC-5, AC-7, AC-8, AC-10).
- `tests/Services/Coupons.API.Tests/Routes/`: AC-1.
- `tests/Services/ShoppingCart.API.Tests/`: AC-3 and AC-10 (`Routes/`) and AC-6 (`CheckoutHandlerTests`).

## Risks
- The e2e suite needs the AppHost. It reads only `errorMessage`, which doesn't change.
