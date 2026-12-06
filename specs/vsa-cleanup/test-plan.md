# Test plan

## Coverage strategy
Removals and renames are proven by grep and git commands (Lint/Build column) plus a full build.
Behaviour that moved is pinned by xUnit + Moq + Shouldly tests in the existing `tests/Services/*`
projects: one registration test per bus service (subscriptions identical to master), validator
tests for the two new validators, and Orders' existing behaviour tests retargeted at `TxBehavior`.
The identity pages and Mango.Web have no test project and no browser runner here, so their
rendering is covered by the lead's e2e run (Manual column) and by greps over the views.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |              |             |      x     |        |
| AC-2  |              |             |      x     |        |
| AC-3  |              |             |      x     |        |
| AC-4  |              |             |      x     |        |
| AC-5  |              |             |      x     |   x    |
| AC-6  |              |             |            |   x    |
| AC-7  |              |             |      x     |        |
| AC-8  |      x       |             |            |   x    |
| AC-9  |      x       |             |            |   x    |
| AC-10 |      x       |             |            |   x    |
| AC-11 |      x       |             |      x     |        |
| AC-12 |      x       |             |            |        |
| AC-13 |              |             |      x     |        |
| AC-14 |              |             |      x     |        |
| AC-15 |              |             |      x     |        |
| AC-16 |              |             |      x     |   x    |
| AC-17 |              |             |            |   x    |

## Scenarios
- Priority 1 (main flow / required fields):
  - `IntegrationEventsExtensionsTests` in each of the seven test projects:
    `AddIntegrationEvents_When_Registered_Then_SubscribesTheSameEventsAsBefore` asserts the exact
    `RabbitMQInfo.EventTypes` (and `StreamSubscriptionInfo.EventTypes` for ChatAgent and
    ShoppingCart) and the keyed `IIntegrationEventHandler` registrations.
  - Lead e2e: the existing suite signs in under Duende and OpenIddict and checks out end to end
    (proves the moved subscriptions on a real broker); `identity-pages.spec.ts` opens the login and
    register pages signed out, checks their fields and that no request to the provider's origin
    failed. Typechecked here with `pnpm --dir tests/e2e typecheck`.
- Priority 2 (functional / validation):
  - `DeleteProduct.Command.Validator`: empty id fails, real id passes.
  - `RemoveCoupon.Validator`: empty or null `UserId` fails, a user id passes; the handler clears the
    coupon of `request.UserId`'s cart and throws `DataVerificationException` when that user has none.
  - Orders `PipelineRegistrationTests` expects `TxBehavior`; Orders `TxBehaviorTests` (moved from
    `TransactionBehaviorTests`): no request body in the log, a retried attempt saves one outbox row.
- Priority 3 (unhappy / edge / permission):
  - Existing `CancelOrder`, `CompleteOrder`, `ProcessPayment` and `ReserveProductStock` tests run
    unchanged (AC-11 behaviour); greps confirm the verdict comments.
  - Lead e2e: delete a product as admin; apply and remove a coupon.
- Priority 4 (UI / rare):
  - Mango.Web: `mango-web.spec.ts` (lead e2e, AC-17) signs in as admin, loads home, product list
    and the create form without page, console or script errors, and checks that the empty create
    form is stopped in the browser.
  - SRI hashes: computed from the jsDelivr file and compared byte for byte with unpkg's copy;
    re-checked for every CDN script in Mango.Web's views, which found the wrong Bootstrap bundle
    hash (AC-16).

## Risks
- No browser test covers Mango.Web, so a jquery-validation 1.22 regression would only show in the
  lead's manual check.
- The registration tests prove the subscription lists, not delivery; delivery rests on the e2e run.
- Identity.API and OpenIdentity.App have no test project; their exception-type change is checked by
  build and grep only.
