# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly in the existing test project of the service that owns or
consumes each type: ShoppingCart.API.Tests (checkout handler, validator, and the shared pipeline
behaviours run with the checkout command, the one command that still carries the card),
Orders.API.Tests (order, `CardLast4` rule, `TransactionBehavior`), Payments.API.Tests and
Mango.Orchestrators.Tests. Contract tests reflect over `CartCheckedOutEvent`, `CreatePaymentCommand`,
`ProcessPayment.Command` and `OrderHeader` so a card field cannot come back unnoticed. "Pre-change"
cases deserialise the old JSON shape with the event bus's own serializer options.

Lint/Build covers the EF model (`dotnet ef migrations has-pending-model-changes`) and the
card-field grep. The e2e column is the Playwright suite in `tests/e2e`, run against the live Aspire
stack. No automated test runs SQL against PostgreSQL rows that hold card data, and Mango.Web has no
UI test, so those ACs are Manual. The Integration column is empty for the same reason: the repo has
no database-backed integration tests.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |      x       |             |            |        |     |
| AC-2  |      x       |             |            |        |     |
| AC-3  |      x       |             |            |        |     |
| AC-4  |      x       |             |            |        |     |
| AC-5  |      x       |             |      x     |        |     |
| AC-6  |      x       |             |            |        |     |
| AC-7  |      x       |             |            |        |     |
| AC-8  |      x       |             |            |        |     |
| AC-9  |      x       |             |            |        |     |
| AC-10 |      x       |             |            |        |     |
| AC-11 |              |             |            |    x   |     |
| AC-12 |              |             |            |    x   |     |
| AC-13 |              |             |            |    x   |     |
| AC-14 |              |             |            |    x   |     |
| AC-15 |              |             |            |        |  x  |
| AC-16 |      x       |             |            |        |     |
| AC-17 |      x       |             |            |    x   |     |

## Scenarios
- Priority 1 (main flow): a cart checkout publishes a token and the last four, never the card
  (AC-1); the saga stores the token, not the card (AC-4); the order keeps the last four only (AC-5);
  the payment command carries the token (AC-7); the outbox row written for the checkout holds the
  token, not the card (AC-16); a cart checkout on the live stack reaches payment succeeded (AC-15).
- Priority 2 (functional / validation): empty card number or CVV fails checkout validation (AC-3);
  `1234` and `null` are valid `CardLast4` values, `123`, `12345`, `12a4` and a full card number are
  not (AC-6); `4111 1111 1111 1234` gives `1234` and `12-3` gives `null` (AC-2); the same card
  twice gets two different tokens (AC-1); the four pipeline behaviours log type names only (AC-8).
- Priority 3 (unhappy / edge): a `CartCheckedOutEvent` or `CreatePaymentCommand` in the old shape
  still deserialises and its card is dropped, from saga state and from the outbox payload alike
  (AC-4, AC-10, AC-16); a scrubbed pre-change saga reserves
  stock, then compensates at the payment step (AC-9); Payments declines a missing, empty or
  blank token even when payments are set to succeed (AC-10); an over-stock event in the new shape
  stops at stock reservation (AC-15).
- Priority 4 (UI / data / rare): Mango.Web blocks an empty card number or CVV and shows an error
  when the API rejects the checkout (AC-11, AC-12, manual); the data migrations against pre-change
  rows on PostgreSQL, including the outbox scrub and its second run (AC-13, AC-14, AC-17, manual).

## Risks
- **Data migrations checked on seeded rows only.** All four ran on a throwaway PostgreSQL from
  master-state databases with hand-written pre-change rows (AC-13, AC-14, AC-17), not on a copy of a
  real database. There is no automated database test for them (no Testcontainers harness yet).
- **Card data outside live rows.** Old row versions (until vacuum), WAL archives, backups and
  dead-lettered messages from before the deploy still hold card data. Removing them is an operator
  step (`docs/CHECKOUT_SAGA.md` → "Operator clean-up"), not something a test can cover here.
- **Mango.Web has no automated UI test.** AC-11 and AC-12 rely on a manual check; the e2e suite
  only renders Mango.Web's home page.
- **Log tests use a recording logger** that writes structured values the way a destructuring sink
  would. A sink configured differently is not tested, but the behaviours no longer pass the request
  object at all, so there is nothing to destructure.
- **Checkouts in flight at deploy** are cancelled, not paid (AC-9, AC-10): those shoppers must
  check out again.
