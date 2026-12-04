# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given saga rows in every status, when the checkout-health query runs, then it returns
  checked out / order created / stock reserved / payment succeeded counts, the in-progress count and
  the failure counts (stock reservation, payment, unknown) as the spec's status mapping says.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 11, Failed: 0. xUnit `HandleAsync_When_SagasInEveryOutcome_Then_CountsStepsReachedAndWhereFailuresStopped`,
    `HandleAsync_When_SagasInUnusedStatuses_Then_CountsThemAsInProgress`.
- [x] AC-2: Given no saga rows, when the checkout-health query runs, then every count is zero.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 11, Failed: 0. xUnit `HandleAsync_When_NoSagas_Then_ReturnsAllZeros`.
- [x] AC-3: Given a saga at `OrderCreated`, when `StockReservationFailedEvent` arrives, then the saga
  is saved with status `StockReservedFailed` and `CancelOrderCommand` is still published.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 11, Failed: 0. xUnit `OnStockFailedAsync_When_StockReservationFails_Then_SavesStockReservedFailedAndCancelsOrder`.
- [x] AC-4: Given a saga at `StockReserved`, when `PaymentFailedEvent` arrives, then the saga is
  saved with status `PaymentFailed` and both compensation commands are still published.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 11, Failed: 0. xUnit `OnPaymentFailedAsync_When_PaymentFails_Then_SavesPaymentFailedAndCompensates`.
- [x] AC-5: Given a caller with the `mango` scope and the admin role (any letter case), when it is
  checked against the admin policy, then it is allowed. Without the role, without the scope, or
  unauthenticated, it is denied.
  - Evidence: `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj` -> Passed: 11, Failed: 0. xUnit `AddAdminPolicy_When_AdminWithMangoScope_Then_Allows`,
    `AddAdminPolicy_When_ScopeSentAsSeparateClaims_Then_Allows`, `AddAdminPolicy_When_CustomerRole_Then_Denies`,
    `AddAdminPolicy_When_AdminWithoutMangoScope_Then_Denies`, `AddAdminPolicy_When_Anonymous_Then_Denies`.
- [x] AC-6: Given the gateway config, when a request hits `/api/checkout-health`, then it is routed
  to `mango-saga-orchestrators`, and the AppHost gives the gateway a reference to that service and
  gives the orchestrator the identity authority.
  - Evidence: `pnpm --dir tests/e2e test` -> "12 passed (21.9s)": "GET /api/checkout-health through the gateway ›
    rejects an anonymous caller with 401", "› forbids a customer with 403", "› returns the counts to an admin".
- [x] AC-7: Given an admin in the SPA, when they open `/admin/checkout-health` (linked from the
  navbar), then the page shows the step bars, the in-progress count and the failure breakdown, and
  a non-admin is sent home by `AdminRoute`.
  - Evidence: `pnpm --dir tests/e2e test` -> "12 passed (21.9s)": "the dashboard as an admin › shows the same counts as
    the API, with a tooltip per bar and no console errors", "the dashboard as a customer › is not linked, and
    opening it sends the customer home". The saga half: "a checkout through the cart completes and counts as
    payment succeeded", "a checkout for more than the stock stops at stock reservation".
- [x] AC-8: Every new user-facing string exists in both `locales/en` and `locales/vi`.
  - Evidence: `python` key-set check of both translation files against the `t()` keys in the page and
    navbar -> "keys used: 28; missing in en: []; missing in vi: []; en-only: []; vi-only: []".
    `pnpm --dir src/UI/mango-ui build` -> "built in 360ms".

## Non-functional
- [ ] Performance: the endpoint runs one grouped `COUNT` query over `checkout_saga_states`.
- [x] Security: no new unauthenticated surface; the endpoint requires the admin role server-side.
  - Evidence: `pnpm --dir tests/e2e test` -> "12 passed (21.9s)": "rejects an anonymous caller with 401", "forbids a customer
    with 403".
- [ ] Accessibility: every bar has a text label and number; colour is never the only signal.

## Out of scope (reminder)
- Date filters, stuck-checkout detection, backfilling old failures, drill-down, product-admin auth.
