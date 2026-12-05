# Checkout card data: a payment token instead of the card

**Status:** in-review
**Owner:** Dang Phan
**Last updated:** 2026-12-05

> Written after implementation from the ticket's Plan, Decisions and verification evidence; the acceptance criteria record the behaviour as built.

## Problem
A checkout's card number, CVV and expiry travelled in `CartCheckedOutEvent` from ShoppingCart.API
to every service after the cart. Each one stored or forwarded them in clear text, with no expiry
(backlog [item 2, P0 / High](../../docs/audits/2026-12-05-security-tech-debt-backlog.md)):

- **Orders.API** copied them onto every order (`order_headers.card_number`, `cvv`,
  `expiry_month_year`).
- **Mango.Orchestrators** stored the whole event, card included, as the saga's `context_data`, and
  copied the card into `CreatePaymentCommand`.
- **Payments.API** received the card, although its payment is simulated and only checked that the
  fields were not empty.
- **Logs:** the transaction behaviours wrote the serialised request at debug level, and the logging
  and validation behaviours passed it as a structured `{@Command}` value, which a destructuring sink
  writes out in full. For the checkout command that is the raw card number and CVV.
- **Dead-letter queues** keep a failed message in full, card included.

PCI DSS forbids keeping the CVV after authorisation (requirement 3.3.1.2) and requires a stored PAN
to be unreadable (3.5.1). SEC-LOG-001 removed card data from spans and warning logs but left
storage out of scope; this change closes it.

## User & outcome
- **Shoppers** check out as before. The card is typed in once, and ShoppingCart.API swaps it for a
  payment token and the last four digits; no service stores, forwards or logs the card number, CVV
  or expiry. Mango.Web's checkout form now requires the card number and CVV, and says so when an
  order could not be placed instead of silently showing the form again.
- **Operators** (anyone with database, broker or log access) find no card data in new rows:
  orders keep only the last four digits, saga state and `outbox_messages` rows keep the token and
  the last four, and logs name commands instead of dumping them. Checkouts already in flight at deploy end in a
  compensated `PaymentFailed` (stock released, order cancelled) rather than a dead letter or
  stranded stock. The one-time clean-up is documented in
  [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md) → "Operator clean-up".

## Scope
### In
- ShoppingCart's checkout slice is the only place the card exists. It creates an opaque simulated
  payment token and the card's last four digits, and publishes only those. Its validator requires
  the card number and CVV, since Payments no longer sees them.
- `CartCheckedOutEvent`, `CreatePaymentCommand` and `ProcessPayment.Command`: card number, CVV and
  expiry replaced by `PaymentToken` and `CardLast4`.
- Orders: `OrderHeader` keeps only `CardLast4` (validated as four digits). A migration backfills
  it, overwrites the card columns and drops them.
- Saga: a data migration strips the card keys from existing `context_data` rows.
- Outbox: data migrations in ShoppingCart.API and Mango.Orchestrators strip the card keys from
  `outbox_messages` rows written before the token (including `CreateOrderCommand`'s nested event).
- Checkouts started before the change: the orchestrator compensates a saga with no token at the
  payment step, and Payments declines a `CreatePaymentCommand` with no token.
- `LoggingBehavior`, `ValidationBehavior`, `TxBehavior` and Orders' `TransactionBehavior` log the
  command type name only.
- Mango.Web checkout: `required` on the card number and CVV inputs, and an error message when the
  API rejects the checkout.
- The e2e helper `publishCartCheckedOut` sends the new event shape; docs and memory.

### Out
- The HTTP checkout contract (`CheckoutRequestDto`) and the SPA: unchanged. The card still reaches
  ShoppingCart.API once, as it would reach a real provider's tokenisation endpoint.
- A real tokeniser or payment provider; Payments.API stays simulated.
- Purging dead-letter queues, `VACUUM FULL` and expiring backups: manual operator steps, not code.
- The `{@Response}` value on `LoggingBehavior`'s "handled" line (responses carry no card data).
- The unused DTOs `CheckoutHeaderDto` (ShoppingCart.API) and `CheckOutCartRequestDto`
  (Mango.RestApis): left for CHORE-CLEANUP-001.

## Constraints & assumptions
- **PCI DSS** 3.3.1.2 (no CVV after authorisation) and 3.5.1 (PAN unreadable at rest) drive the
  change; the target is that no service past ShoppingCart.API ever holds the card.
- **Token:** `tok_` plus 32 hex characters from a random GUID. It is never derived from the card
  number, because a hash of a PAN can be brute-forced. In production the browser would send the
  card to the provider and only the token would reach our API.
- **`CardLast4`:** the last four ASCII digits of the card number, spaces and dashes ignored; `null`
  when there are fewer than four. The checkout handler and the Orders backfill use the same rule.
  Orders accepts only `^[0-9]{4}$` or `null` (`[0-9]`, because .NET's `\d` also matches non-ASCII
  digits).
- **Compatibility:** `CartCheckedOutEvent.PaymentToken` is optional, so messages and saga rows
  written before the change still deserialise; their card keys are ignored and never stored again.
  A saga or payment command without a token ends in `PaymentFailed` through the normal
  compensation, with the reason `Saga started before SEC-PCI-001: no payment token` (orchestrator)
  or `Payment declined: no payment token` (Payments). The saga migration does not invent tokens.
- **Migrations are one-way.** Orders `ReplaceCardDataWithLast4` overwrites the card columns before
  dropping them, because PostgreSQL's `DROP COLUMN` only hides a column; its `Down` restores the
  columns empty. Saga `ScrubCardDataFromContext` removes the `CardNumber`, `CVV` and
  `ExpiryMonthYear` keys and has no `Down`. PostgreSQL keeps old row versions until (auto)vacuum,
  and WAL and backups keep history, so the physical purge is an operator step.
- **Technical impact, per service:**

  | Service | Change |
  |---|---|
  | ShoppingCart.API | `Features/Carts/Checkout`: `CheckoutHandler` makes the token and last four; `CheckoutRequestValidator` requires `CardNumber` and `CVV`. `GetCardResponse` loses its unused card fields. Migration `ScrubCardDataFromOutbox`. |
  | Mango.Events | `CartCheckedOutEvent`, `CreatePaymentCommand`: card fields replaced by `PaymentToken`, `CardLast4`. |
  | Mango.Orchestrators | Forwards the token; a saga without one goes `OrderCreated` → `PaymentFailed` with the compensation, as one guarded `TransitionAsync` step; migrations `ScrubCardDataFromContext`, `ScrubCardDataFromOutbox`. |
  | Orders.API | `OrderHeader.CardLast4` (max length 4, `OrderHeaderEntityConfiguration`); `CreateOrder` validator; migration `ReplaceCardDataWithLast4`; `TransactionBehavior` logs the type name only. |
  | Payments.API | `ProcessPayment.Command` takes the token; the handler declines a missing token with `PaymentFailedEvent`. |
  | Mango.Infrastructure | `LoggingBehavior`, `ValidationBehavior`, `TxBehavior` log the type name only. |
  | Mango.Web | `Views/Cart/Checkout.cshtml` marks card number and CVV `required`; `CartController.Checkout` sets `TempData["Error"]` when the API call fails. |

  No new endpoint, route, table, package or integration event.

## Open questions
- [ ] When does the operator run the clean-up in [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md)
  → "Operator clean-up": purge `orders-domain.queue.dlx`, `orders.queue.dlx` and
  `payments.queue.dlx` after the new services are deployed and the old backlog has drained, run
  the outbox check query, and optionally `VACUUM FULL` `order_headers` (`orderdb`),
  `checkout_saga_states` and `outbox_messages` (`sagaorchestratorsdb`, `shoppingcartdb`)? Code does
  not do it. — owner: operator of each environment
- [ ] Database backups and WAL archives taken before the deploy still hold card data. Under which
  retention policy are they expired? — owner: operator of each environment
- [ ] The data migrations ran on a throwaway PostgreSQL with seeded pre-change rows (AC-13, AC-14,
  AC-17), not on a copy of a real database. Does anyone run them on such a copy before a
  production deploy? — owner: Dang Phan
- [ ] The edge still accepts card fields: `CheckoutRequestDto`, the SPA and Mango.Web send the card
  number, CVV and expiry to ShoppingCart.API, which tokenises them. When does a real payment
  provider tokenise in the browser instead (backlog design step 1)? — owner: Dang Phan

## Related
- Ticket: `.agent/tickets/SEC-PCI-001/ticket.md` (PR #55)
- Saga: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md) → "Payment Data", "Operator clean-up"
- Backlog: [docs/audits/2026-12-05-security-tech-debt-backlog.md](../../docs/audits/2026-12-05-security-tech-debt-backlog.md), item 2
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
