# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly in a new `tests/Services/Mango.Orchestrators.Tests`
project (the orchestrator had none). The query handler runs against the EF Core in-memory provider,
the same way `Orders.API.Tests` does. The admin policy is checked through a real
`IAuthorizationService` built from the same registration the service uses. The SPA has no unit
test runner; its ACs map to Lint/Build and to the Playwright suite in `tests/e2e` (the
Integration column), which runs against the live stack.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |              |      x      |      x     |        |
| AC-7  |              |      x      |      x     |        |
| AC-8  |              |             |      x     |        |

## Scenarios
- Priority 1 (main flow): one saga per status, counts match the mapping; empty table gives zeros.
- Priority 2 (functional): stock failure saves `StockReservedFailed`; payment failure saves
  `PaymentFailed`; compensation commands unchanged.
- Priority 3 (permission): admin + scope allowed; `admin` lower-case allowed; customer denied; no
  scope denied; anonymous denied.
- Priority 4 (UI): bars scale to the checked-out total; zero checkouts shows an empty state; both
  themes readable.

## Risks
- AC-6 and AC-7 need the whole Aspire stack running (`pnpm --dir tests/e2e test`). The e2e
  suite changes the seed customer's data; see `tests/e2e/README.md`.
