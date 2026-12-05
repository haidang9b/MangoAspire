---
id: SEC-PCI-001
kind: security
status: completed
priority: high
createdUtc: 2026-12-04T17:22:37Z
updatedUtc: 2026-12-05T03:45:09Z
completedUtc: 2026-12-05T02:58:57Z
tags: [pci, checkout, saga, orders, payments, logging, migrations]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# SEC-PCI-001 — Stop storing card number and CVV

## Plan
*Approved by the user before Step 2 starts.*

### Threat / goal
The checkout event `CartCheckedOutEvent` carries the full card number, CVV and expiry, and every
service after the cart stores or forwards them in clear text with no expiry
(backlog `docs/audits/2026-12-05-security-tech-debt-backlog.md`, item 2, P0 / High):

- **Orders:** `CreateOrder.cs` copies `CardNumber`, `CVV` and `ExpiryMonthYear` onto `OrderHeader`
  (`order_headers.card_number`, `cvv`, `expiry_month_year`).
- **Saga:** `CheckoutSagaOrchestrator.StartAsync` stores the whole event as
  `checkout_saga_states.context_data`, card included, and later copies the card into
  `CreatePaymentCommand`.
- **Payments:** `CreatePaymentCommand` / `ProcessPayment.Command` carry the card, although the
  payment is simulated and only checks the fields are non-empty.
- **Debug logs:** `TxBehavior` (shared, used by ShoppingCart's checkout command) and Orders'
  `TransactionBehavior` log `JsonSerializer.Serialize(request)`, which for the checkout command is
  the raw card number and CVV.
- **Dead-letter queues:** any failed message of the old shape is kept in full.

PCI DSS forbids keeping the CVV after authorisation (3.3.1.2) and requires the PAN to be unreadable
at rest (3.5.1). SEC-LOG-001 removed card data from spans and warning logs and scoped storage out.

### Scope
In:
- ShoppingCart's checkout slice becomes the only place the card exists: it creates an opaque
  simulated payment token and the card's last four digits, and publishes only those.
- `CartCheckedOutEvent`, `CreatePaymentCommand` and `ProcessPayment.Command`: card number, CVV and
  expiry replaced by `PaymentToken` + `CardLast4`.
- Orders: `OrderHeader` keeps only `CardLast4`; a migration backfills it, overwrites and drops the
  card columns.
- Saga: a data migration strips the card keys from existing `context_data` rows.
- Both transaction behaviours log the request type name only.
- `RabbitMQEventBus` dead-letter comment; the e2e helper that publishes the event by hand.
- Tests, docs and memory for the above.

Out:
- The HTTP checkout contract (`Mango.RestApis/Requests/CheckoutRequestDto.cs`), the SPA and
  Mango.Web: unchanged; the card still reaches ShoppingCart.API once, as it would reach a real
  provider's tokenisation endpoint.
- A real tokeniser / payment provider (the backlog's design step 1); Payments stays simulated.
- Purging dead-letter queues and vacuuming tables: manual operator follow-ups (below), not done
  by code.
- `LoggingBehavior` / `ValidationBehavior` `{@Command}`: SEC-LOG-001 showed a class command renders
  as its type name with Microsoft.Extensions.Logging, so they do not leak today.
- Dead DTOs `ShoppingCart.API/Dtos/CheckoutHeaderDto.cs` and
  `Mango.RestApis/Requests/CheckOutCartRequestDto.cs` (no references; carry no data) — left for
  CHORE-CLEANUP-001.

### Steps
1. **Events** — `src/Shared/Mango.Events/Orders/CartCheckedOutEvent.cs`, `OrderEvents.cs`
   (`CreatePaymentCommand`).
2. **ShoppingCart** — `Features/Carts/Checkout/CheckoutHandler.cs` (token + last 4),
   `CheckoutRequestValidator.cs`, `Features/Carts/GetCarts/GetCardResponse.cs` (unused card fields).
3. **Saga** — `Sagas/CheckoutSagaOrchestrator.cs` (forward token), data migration under
   `Data/Migrations`.
4. **Orders** — `Entities/OrderHeader.cs`, `Features/Orders/CreateOrder.cs`, schema + data
   migration under `Data/Migrations`, `Behaviours/TransactionBehavior.cs`.
5. **Payments** — `IntegrationHandlers/CreatePaymentCommandHandler.cs`, `Features/ProcessPayment.cs`.
6. **Shared** — `Mango.Infrastructure/Behaviors/TxBehavior.cs`, `EventBus.RabbitMQ/RabbitMQEventBus.cs`
   (comment only).
7. **e2e helper** — `tests/e2e/support/api.ts` `publishCartCheckedOut` sends the new shape.
8. **Tests** — update every construction of the changed types; add contract, checkout,
   CreateOrder and log tests.
9. **Docs / memory** — `docs/CHECKOUT_SAGA.md`, `.agent/memory/domains/checkout-saga.md`.

### Verification
`dotnet build MangoAspire.sln` (0 errors, per-project warnings not above the 108 baseline);
`dotnet test MangoAspire.sln`; `dotnet format --verify-no-changes MangoAspire.sln --include <files>`;
`dotnet ef migrations has-pending-model-changes` for Orders and the saga; a grep for
`CardNumber|CVV|ExpiryMonthYear` over Orders, the Orchestrator, Payments and `Mango.Events`
(migration history excepted).

### Risks and open questions
- **Old-shape messages:** a `CartCheckedOutEvent` without `PaymentToken` fails deserialisation
  (`required`), and a `CreatePaymentCommand` without one fails validation; both are dead-lettered.
  In-flight sagas whose stored context predates this change fail the same way when their next
  event arrives. Dev-only data; accepted. *(Superseded by review fix 1: such sagas and messages
  now end in a compensated `PaymentFailed`, see Decisions.)*
- **Physical purge:** the Orders migration overwrites the card columns before dropping them, so
  live rows hold no card data, but PostgreSQL keeps old row versions until (auto)vacuum, and WAL
  and backups keep history. Operator follow-up below.
- **Migration is one-way:** `Down` restores the columns empty; purged values cannot come back.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define the vulnerability/hardening goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user — the user asked for the ticket to be implemented directly
        with the design fixed in the request, without an approval pause (2026-12-05)
- [x] **Step 2 — Execute**
  - [x] Carry out the planned changes — all nine plan steps; files under `## Links`. Migrations:
        Orders `20261204172447_ReplaceCardDataWithLast4`, saga
        `20261204172536_ScrubCardDataFromContext` (scaffolded with `dotnet ef migrations add`,
        `Up` hand-written)
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — `dotnet test MangoAspire.sln`: 8 projects, 338 passed,
        0 failed (EventBus.RabbitMQ 3, Payments 11, Orchestrators 13, Coupons 43, Orders 11,
        Products 13, ShoppingCart 27, ChatAgent 217). Both log tests were red against the pre-fix
        behaviours (`TxBehavior` logged `"CardNumber":"4111111111111111","CVV":"737"`) and green
        after. `dotnet format --verify-no-changes MangoAspire.sln --include <33 changed .cs files>`:
        exit 0. `pnpm --dir tests/e2e typecheck`: exit 0. `dotnet ef migrations
        has-pending-model-changes` (Orders, saga): "No changes have been made to the model since
        the last migration." `sync-agent-harness.ps1 -Check`: "harness check: OK"
  - [x] Security check clean (scan/audit shows no new findings) — `grep -rniE
        "CardNumber|\bCVV\b|ExpiryMonthYear"` over `Orders.API`, `Mango.Orchestrators`,
        `Payments.API` and `Mango.Events`, excluding `Data/Migrations/`: no matches. Remaining
        backend hits are only the HTTP request DTOs, ShoppingCart's checkout handler/validator and
        two dead DTOs (see Scope). Reflection contract tests cover the three types
  - [x] Zero compiler warnings (fix-warnings), if code changed — `dotnet build MangoAspire.sln
        --no-incremental`: "108 Warning(s) 0 Error(s)", per project Identity.API 82, Mango.Web 16,
        Products.API.Tests 5, Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1,
        Orders.API.Tests 1 — identical to the master baseline; none in a touched file
  - [x] Review fixes re-verified (2026-12-05) — `dotnet build MangoAspire.sln --no-incremental`:
        "107 Warning(s) 0 Error(s)" (Mango.Web 16 → 15: CS0168 gone; all others as baseline).
        `dotnet test MangoAspire.sln`: 355 passed, 0 failed (EventBus.RabbitMQ 3, Payments 16,
        Orders 17, Orchestrators 17, Coupons 43, Products 13, ShoppingCart 29, ChatAgent 217).
        Red first: against the pre-fix code the 4 pre-token orchestrator tests failed with "missing
        required properties including: 'PaymentToken'", and the `LoggingBehavior` /
        `ValidationBehavior` tests failed with `@Command={"CheckoutRequestDto":{…` in the log.
        `dotnet format --verify-no-changes --include <13 changed .cs files>`: exit 0.
        `has-pending-model-changes` (Orders, saga): "No changes have been made to the model since
        the last migration." `pnpm --dir tests/e2e typecheck`: exit 0.
        `sync-agent-harness.ps1 -Check`: "harness check: OK"
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable — `docs/CHECKOUT_SAGA.md` "Payment Data" section;
        `docs/EVENT_BUS.md` describes no card fields, unchanged
  - [x] Conventional commit created — `641f08f`, `f889ab6`, plus the docs/ticket commit
        (see `## Links`); not pushed, no PR
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious —
        `.agent/memory/domains/checkout-saga.md` "Payment data (SEC-PCI-001)"
- [x] **Step 5 — PR #55: gitleaks review comments and merge with master**
  - [x] Six `generic-api-key` findings triaged: all the fake fixture
        `tok_0123456789abcdef0123456789abcdef`, not a secret (`7fcbe75`)
  - [x] Merged `origin/master` (`3f28b2b`: REL-OUTBOX-001, SEC-XSS-001, SEC-SPA-001, docs) with a
        merge commit (`fe2f4e8`); eight conflicts resolved, see Decisions → "Merge with master"
  - [x] Follow-ups: outbox payload tests (`d91fd97`), bounded no-token decline publish
        (`0b044b8`), stale outbox card-data notes (`94ecbb4`)
  - [x] Re-verified (evidence below); spec ACs re-checked: counts updated, AC-15 unticked until the
        e2e re-run, AC-16 added (outbox rows)
  - [x] ~~Run gitleaks locally~~ — skipped: not installed (no `gitleaks` on PATH, no `gh` either);
        CI is the proof. An offline emulation of the rule reproduced the bot's six findings exactly
        and reports 0 after the fix
  - Evidence (2026-12-05, merged branch):
    - `dotnet build MangoAspire.sln --no-incremental` → "107 Warning(s)", "0 Error(s)". Master
      `3f28b2b` built the same way: "108 Warning(s)", "0 Error(s)". Unique warnings per project are
      identical except Mango.Web 16 → 15 (this branch's removed CS0168 in `CartController.cs`).
    - `dotnet test MangoAspire.sln` → exit 0, 467 passed: Mango.Infrastructure 35, Coupons 43,
      EventBus.RabbitMQ 11, Payments 16, Products 74, Orders 20, Orchestrators 19, ShoppingCart 32,
      ChatAgent 217 (`Passed!  - Failed:     0, Passed:    32, … ShoppingCart.API.Tests.dll`).
      The first full run had one failure in a test this branch does not touch (see Gotchas).
    - `dotnet format MangoAspire.sln --verify-no-changes --include <the 37 .cs files changed against
      origin/master>` → `format-verify exit=0`.
    - `dotnet ef migrations has-pending-model-changes` (Orders, saga; `--project X
      --startup-project X`) → "No changes have been made to the model since the last migration." each.
    - `grep -rniE "CardNumber|\bCVV\b|ExpiryMonthYear"` over Orders.API, Mango.Orchestrators,
      Payments.API, Mango.Events and Mango.Infrastructure (`--include=*.cs`, migrations/bin/obj
      excluded) → no output, `grep exit=1`.
    - `scripts/sync-agent-harness.ps1 -Check` → "harness check: OK".
    - gitleaks emulation over `--no-merges --first-parent 641f08f^..HEAD` → "total FINDING: 0"
      (six entries reported as ignored by `.gitleaksignore`).
- [x] **Step 6 — PR #55 review (approved with findings) and merge with REL-SAGA-001**
  - [x] Outbox scrub migrations, ShoppingCart and saga (`a62a9d3`); Postgres before/after below
  - [x] Minor findings: gitleaks wording, log-test token, `docs/EVENT_BUS.md` (`a62a9d3`, `c18fddc`)
  - [x] Merged `origin/master` `bb6706f` (REL-SAGA-001) with a merge commit (`4104ba4`); pre-token
        step moved into `TransitionAsync`; Payments decline before the charge (`a2d3996`)
  - [x] Re-verified; spec: AC-13, AC-14 ticked, AC-17 added, AC-15 still open (e2e)
  - Evidence (2026-12-05, merged branch at `a2d3996` plus this ticket/spec commit):
    - `dotnet build MangoAspire.sln --no-incremental` → "107 Warning(s)", "0 Error(s)". Master
      `bb6706f` the same way: "108 Warning(s)". Unique warnings identical except Mango.Web's CS0168.
    - `dotnet test MangoAspire.sln` → exit 0, 530 passed: Payments 17, Mango.Infrastructure 35,
      Coupons 43, Orchestrators 80, Orders 20, ShoppingCart 33, Products 74, ChatAgent 217,
      EventBus.RabbitMQ 11.
    - `dotnet format MangoAspire.sln --verify-no-changes --include <43 .cs files changed against
      origin/master>` → `format-verify exit=0`.
    - `dotnet ef migrations has-pending-model-changes` (ShoppingCart, Orders, saga) → "No changes
      have been made to the model since the last migration." each.
    - Card-field grep (Orders.API, Mango.Orchestrators, Payments.API, Mango.Events,
      Mango.Infrastructure; migrations excluded) → no output, `grep exit=1`.
    - `scripts/sync-agent-harness.ps1 -Check` → "harness check: OK".
    - gitleaks emulation over `--no-merges --first-parent 641f08f^..HEAD` → "total FINDING: 0".
    - PostgreSQL (`pgvector/pgvector:pg18`, container `pci-scrub-check-a067cf68` on a random
      127.0.0.1 port, removed afterwards; no `mango-*` container or volume touched). Databases
      brought to master's schema with `dotnet ef migrations script` (this branch's migrations left
      out), seeded with pre-change rows, then `dotnet ef database update --connection …` (EF's
      runtime migrator):
      - `shoppingcartdb` → "Applying migration '20261205011543_ScrubCardDataFromOutbox'.";
        Pending (a1) and Failed (a2) `CartCheckedOutEvent` rows: `card_keys_top` t → f; the clean
        row (a3, `tok_test_0001`) and the NULL row (a4) keep their md5.
      - `sagaorchestratorsdb` (master `3f28b2b` schema) and `sagadb_at_bb6706f` (master `bb6706f`:
        `Init`, `AddSagaIdempotency`, `AddOutbox`) → "Applying migration
        '20261204172536_ScrubCardDataFromContext'." then "'20261205011549_ScrubCardDataFromOutbox'."
        — the out-of-order migration applies. Nested `CreateOrderCommand` (b1) `card_keys_event`
        t → f; `CreatePaymentCommand` Pending (b2) and Failed (b3) `card_keys_top` t → f; clean
        (b4), unrelated (b5) and NULL (b6) rows keep their md5. `checkout_saga_states` row 01
        `card_keys` t → f, `CartId`, `OrderTotal` 42.50 and one cart line kept.
      - `orderdb` (master schema) → "Applying migration '20261204172447_ReplaceCardDataWithLast4'.";
        `card_number` `4111 1111 1111 1111` / `12-3` / `5555-5555-5555-4444` → `card_last4`
        `1111` / NULL / `4444`; `information_schema.columns` lists only `card_last4`.
      - "rows with a PAN, CVV or expiry value: 0" in every database. Second run of each outbox
        scrub `UPDATE` (and of the context scrub) → "UPDATE 0", md5 unchanged.
      - Empty databases: all migrations of the three contexts apply in Id order ("Done.").
- [x] **Step 7 — PR #55 review round 3 (approved with findings; e2e passed on `2036e25`, 47 tests)**
  - [x] I-1: scrubs no longer fail on a `\u0000` escape (`58d9f21`)
  - [x] M-1 warning log, M-4 pre-token out-of-order theory (`e04cc30`); M-3 Payments log test
        (`07fe57c`); M-5 docs (`58d9f21`); M-2 noted under Decisions
  - [x] Out-of-scope findings listed under Open Questions → Follow-ups
  - [x] AC-15 left unticked: the lead re-runs e2e after this push
  - Evidence (2026-12-05, `07fe57c` plus this ticket/spec commit):
    - `dotnet build MangoAspire.sln --no-incremental` → "107 Warning(s)", "0 Error(s)"; unique
      warnings identical to round 2 (master `bb6706f` minus Mango.Web's CS0168).
    - `dotnet test MangoAspire.sln` → exit 0, 537 passed: Payments 21, Orchestrators 83, Coupons 43,
      Orders 20, ShoppingCart 33, Mango.Infrastructure 35, Products 74, ChatAgent 217,
      EventBus.RabbitMQ 11.
    - `dotnet format MangoAspire.sln --verify-no-changes --include <the 7 changed .cs files>` →
      `format-verify exit=0`.
    - `has-pending-model-changes` (ShoppingCart, Orders, saga) → "No changes have been made to the
      model since the last migration." each. Card-field grep → `grep exit=1`.
      `sync-agent-harness.ps1 -Check` → "harness check: OK". gitleaks emulation → "total FINDING: 0".
    - Red first: the committed scrub SQL on the seeded databases → "ERROR: unsupported Unicode escape
      sequence … DETAIL: \u0000 cannot be converted to text." (ShoppingCart outbox, saga outbox, saga
      context). `HandleAsync_When_PaymentTokenMissing_Then_DeclinesWithoutLoggingACharge` against the
      pre-`a2d3996` order → 3 failures ("should not contain an element satisfying the condition").
    - PostgreSQL (`pgvector/pgvector:pg18`, container `pci-nul-check-6ced5b0d` on a random 127.0.0.1
      port, removed afterwards; port 5435 and `mango-*` untouched). `shoppingcartdb` at master's
      schema, saga database at `bb6706f`'s, seeded; `dotnet ef database update --connection …` →
      "Applying migration '20261205011543_ScrubCardDataFromOutbox'." / "'20261204172536_ScrubCardDataFromContext'."
      + "'20261205011549_ScrubCardDataFromOutbox'.", "Done.":
      - c1 (Pending, card + NUL in FirstName) and c2 (Failed, card + NUL in Phone + typed
        `\\u0000` in LastName): card keys t → f, NUL → U+FFFD, c2's LastName still `x\\u0000y`.
        c3 (NUL, token, no card) md5 `06923be3…`, c4 (clean) `199a02d8…`, c5 (NULL) unchanged.
      - d1 (CreateOrderCommand, card + NUL nested in `Event`) and d2 (CreatePaymentCommand, card + NUL
        in Email): scrubbed. d3 (`"Event": null`) `e7e3365e…`, d4 (NUL, token, nested) `bcab6892…`,
        d5 (CancelOrderCommand, NUL + typed `\\u0000`) `38d20ab6…`, d6 (NULL) unchanged.
      - `checkout_saga_states`: e1 (card + NUL + typed `\\u0000`) scrubbed, LastName kept; e2 (NUL,
        token) `1fc56385…` and e3 (clean) `c62d8a19…` unchanged.
      - Second run of each of the three `UPDATE`s → "UPDATE 0", every md5 unchanged.
      - Round-2 seeds (no NUL) on fresh master-state databases with the new SQL → the same md5s as
        round 2 (a1 `5ef5797a…`, b1 `5daa77f7…`, b2 `fcad885a…`, b3 `2c8e15c3…`).

## Links
- Branch: `fix/SEC-PCI-001-stop-storing-card-data` (from `origin/master` at `194aba7`)
- Commits: `641f08f` fix(checkout): replace card data with a payment token (SEC-PCI-001);
  `f889ab6` fix(logging): log command type names, not request bodies (SEC-PCI-001);
  `1a931c3` docs(checkout-saga): document the payment token and purge steps (SEC-PCI-001);
  fix(checkout): address SEC-PCI-001 review findings (SEC-PCI-001); PR #55 round:
  `7fcbe75` test(checkout): quiet gitleaks on fake payment tokens; `fe2f4e8` merge of
  `origin/master`; `d91fd97` test(checkout): prove outbox rows hold no card data; `0b044b8`
  fix(payments): bound the no-token decline publish like the others; `94ecbb4` docs(outbox): drop
  the "events carry card data" notes; `701ea3e` ticket/spec. Review round 2: `a62a9d3`
  fix(checkout): scrub card data from pre-token outbox rows; `c18fddc` test(orders): low-entropy
  log-test token; `4104ba4` merge of `origin/master` (REL-SAGA-001); `a2d3996` fix(payments):
  decline a token-less payment before the simulated charge; `2036e25` ticket/spec. Review round 3:
  `58d9f21` fix(checkout): keep the card-data scrubs from failing on a NUL escape; `e04cc30`
  fix(checkout-saga): warn when a token-less saga compensates; test its guard; `07fe57c`
  test(payments): pin that a token-less payment is declined before the charge; then the ticket/spec
  commit
- PRs: PR #55 (squash-merged as `86567e7`)
- Files:
  - Events: `src/Shared/Mango.Events/Orders/CartCheckedOutEvent.cs`, `OrderEvents.cs`
  - ShoppingCart: `Features/Carts/Checkout/CheckoutHandler.cs`, `CheckoutRequestValidator.cs`,
    `Features/Carts/GetCarts/GetCardResponse.cs`
  - Saga: `Sagas/CheckoutSagaOrchestrator.cs`,
    `Data/Migrations/20261204172536_ScrubCardDataFromContext{,.Designer}.cs`,
    `Data/Migrations/20261205011549_ScrubCardDataFromOutbox{,.Designer}.cs`,
    `SagaDbContextModelSnapshot.cs`
  - Orders: `Entities/OrderHeader.cs`, `Features/Orders/CreateOrder.cs`,
    `Data/EntityTypeConfigurations/OrderHeaderEntityConfiguration.cs`,
    `Data/Migrations/20261204172447_ReplaceCardDataWithLast4{,.Designer}.cs`,
    `OrdersDbContextModelSnapshot.cs`, `Behaviours/TransactionBehavior.cs`
  - ShoppingCart outbox: `Data/Migrations/20261205011543_ScrubCardDataFromOutbox{,.Designer}.cs`
  - Payments: `Features/ProcessPayment.cs`, `IntegrationHandlers/CreatePaymentCommandHandler.cs`
  - Shared: `Mango.Infrastructure/Behaviors/TxBehavior.cs`, `EventBus.RabbitMQ/RabbitMQEventBus.cs`
  - Review fixes: `Mango.Infrastructure/Behaviors/LoggingBehavior.cs`, `ValidationBehavior.cs`;
    `src/UI/Mango.Web/Controllers/CartController.cs`, `Views/Cart/Checkout.cshtml`
  - Tests: ShoppingCart `Checkout/CheckoutHandlerTests.cs` (+4), new `CheckoutRequestValidatorTests.cs`,
    `CheckoutPipelineLoggingTests.cs` (was `CheckoutTxBehaviorLoggingTests.cs`); Orders
    `CreateOrderTests.cs`, four fixtures, new
    `Behaviours/TransactionBehaviorTests.cs`; Payments `ProcessPaymentTests.cs`, new
    `IntegrationHandlers/CreatePaymentCommandHandlerTests.cs`; Orchestrators
    `CheckoutSagaOrchestratorTests.cs`, new `Data/ScrubCardDataFromOutboxTests.cs` (and one in
    ShoppingCart.API.Tests); e2e helper `tests/e2e/support/api.ts`
- Docs: `docs/CHECKOUT_SAGA.md`; spec `specs/checkout-card-data/` (spec, acceptance criteria,
  test plan; written after implementation)
- Memory: `.agent/memory/domains/checkout-saga.md`

## Decisions
- **Card data stops at ShoppingCart's checkout handler.** The HTTP checkout contract is unchanged,
  so neither the SPA (`CheckoutPage.tsx`) nor Mango.Web changes.
- **Simulated token:** `tok_{Guid.NewGuid():N}`, random and never derived from the card number (a
  hash of a PAN is brute-forceable). It lives inside the checkout slice: no new service or
  abstraction. In a real system the browser sends the card to the provider and only the token
  reaches our API.
- **Event shape:** `CartCheckedOutEvent`, `CreatePaymentCommand` and `ProcessPayment.Command` drop
  `CardNumber`, `CVV`, `ExpiryMonthYear` and gain `PaymentToken` (required) and `CardLast4`
  (nullable). Payments validates `PaymentToken` NotEmpty instead of the card rules.
- **Orders:** `OrderHeader` keeps `CardLast4` (nullable, max length 4) only.
- **Saga:** `ContextData` stays the serialised event; once the event has no card fields neither
  does new state. Existing rows are scrubbed by a data migration.
- **Logs:** both transaction behaviours log the request type name only.
- **Dead-letter queues:** comment updated; purging is a manual operator step (below).

Choices made during implementation (picked without asking, per the lead's instruction):
- **Card checks move to checkout.** `CheckoutRequestValidator` now requires `CardNumber` and `CVV`
  (400 if missing). Reason: Payments' card rules had to go, and without a replacement an empty
  card would now pay successfully; before, it never reached a payment. Rejected: no card check
  anywhere (silent behaviour change); keeping it in Payments (it no longer sees the card).
- **`CardLast4` = last four digits, separators ignored, `null` below four digits**, in the handler
  and in the Orders backfill alike. Rejected: last four characters (a trailing space or dash
  yields non-digits, and a short input would be copied whole).
- **`GetCardResponse` card fields removed.** The handler never set them (always `null`), the SPA
  only declares them as optional type fields and never reads them, and Mango.Web binds the card
  from its own form; a missing JSON field deserialises to `null`, as before. Rejected: keeping
  dead card fields on an API contract.
- **Orders migration overwrites, then drops.** PostgreSQL's `DROP COLUMN` only hides a column; the
  `UPDATE` first nulls/blanks the card columns so no live row keeps the data. Rejected:
  `VACUUM FULL` inside the migration (cannot run in a transaction; `suppressTransaction` would
  split the migration and risk a half-applied state), so it is an operator follow-up.
- **Saga migration only removes keys.** It does not invent a `PaymentToken` for old rows. Rejected:
  injecting a random token so in-flight sagas could finish (fabricates payment data; dev-only;
  accepted as a risk instead).
- **Orders `TransactionBehavior`** also lost `({@Command})` on its "Begin transaction" line, so it
  logs the type name only. `LoggingBehavior` / `ValidationBehavior` are unchanged (SEC-LOG-001
  analysis; out of scope).
- **`HasMaxLength(4)`** via a new `OrderHeaderEntityConfiguration`, the repo's fluent-config pattern
  (`Data/EntityTypeConfigurations`), not a data annotation.
- **Test placement:** contract tests sit with the service that owns or consumes each type
  (ShoppingCart: `CartCheckedOutEvent`; Payments: `CreatePaymentCommand`, `ProcessPayment.Command`;
  Orders: `OrderHeader`). The shared `TxBehavior` is tested in ShoppingCart.API.Tests with the
  checkout command, the one that still carries the card. Rejected: new `Mango.Events.Tests` /
  `Mango.Infrastructure.Tests` projects.
- **e2e helper** `publishCartCheckedOut` sends the new shape; the old one would now be
  dead-lettered by the orchestrator (missing `PaymentToken`).

Review fixes (code review: "merge after fixes"; the lead chose to fix all five):
1. **Pre-change sagas compensate instead of stranding stock (Medium).**
   - (a) `CartCheckedOutEvent.PaymentToken` is now `string?` and not `required`, so pre-change
     `context_data` rows, queued `CartCheckedOutEvent`s and `CreateOrderCommand`s (nested event)
     all deserialise; their card keys are ignored and never re-stored. Rejected: a resolver
     modifier or a separate context DTO in the orchestrator — more orchestrator code (conflicts
     with REL-SAGA-001) and old `CartCheckedOutEvent` / `CreateOrderCommand` messages would still
     be dead-lettered, card included, with a `CreateOrderCommand` leaving its saga stuck at Started.
   - (b) `OnStockReservedAsync`: no token → `OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id,
     "Saga started before SEC-PCI-001: no payment token"))` and return; the existing compensation
     releases stock, cancels the order and saves `PaymentFailed`. Rejected: publishing an empty
     token and relying on Payments to decline (a round trip, and an old Payments instance would
     dead-letter it).
   - (c) Payments: `ProcessPayment.Command.PaymentToken` is `required string?`; the validator no
     longer checks it (other rules kept) and the handler declines a missing/blank token by
     publishing `PaymentFailedEvent("Payment declined: no payment token")`, as it already does for a
     declined card. Rejected: `DataVerificationException` (it would dead-letter like the validator).
   - Orchestrator diff: one `const` and a 6-line guard.
2. **`LoggingBehavior` / `ValidationBehavior`** log the type name only (`{CommandName}`), no
   `{@Command}`. Kept `GetGenericTypeName()` (already a type name, readable for generic commands)
   rather than switching to `typeof(TRequest).Name`. The response line `{@Response}` is unchanged.
   Tests: `CheckoutTxBehaviorLoggingTests` renamed `CheckoutPipelineLoggingTests` and extended; its
   recording logger now serialises object values as a destructuring sink would, which is what
   makes the old `{@Command}` lines fail.
3. **Operator clean-up documented** in `docs/CHECKOUT_SAGA.md` with queue names, `rabbitmqctl`
   commands and `VACUUM FULL` per database, ordered after deploy and backlog drain. Also corrected
   the Orders database name to `orderdb` (the ticket said `ordersdb`).
4. **`CardLast4` validated in `CreateOrder`:** `Matches("^[0-9]{4}$")` when not null. Used
   `[0-9]` instead of the suggested `\d`, because .NET's `\d` also matches non-ASCII digits and
   the producer emits ASCII digits only.
5. **Mango.Web:** `required` on the card number and CVV inputs in `Views/Cart/Checkout.cshtml`;
   `CartController.Checkout` sets `TempData["Error"]` (rendered by `_Layout.cshtml`) in its catch
   block, where Refit's exception for the 400 lands. `catch (Exception ex)` became
   `catch (Exception)`, which removes Mango.Web's CS0168 warning. `Views/Cart/Index.cshtml` untouched.

PR #55 gitleaks comments (decided without asking, per the lead):
- **Fixture, not a secret.** All six findings (`641f08f`: orchestrator tests `:7`, `ProcessPaymentTests`
  `:29`/`:58`, `CreateOrderTests` `:35`, `CreatePaymentCommandHandlerTests` `:27`; `0052dd1`:
  `CreateOrderTests` `:109`) match `tok_0123456789abcdef0123456789abcdef`, a made-up token in unit
  tests; Payments is simulated and nothing issues tokens. Nothing to rotate.
- **Fix: low-entropy fixtures plus fingerprints.** Tests now use `tok_test_0001` (Shannon entropy
  2.8 < the rule's 3.5), so later commits stay quiet (corrected in review round 2: the `test_`
  stopword cited here first belongs to another rule; entropy alone keeps it quiet);
  `.gitleaksignore` gets the six fingerprints the bot reported, which only cover the two commits
  already in history — the same pattern as the existing `curl-auth-user` entries. The PR scan is
  `--no-merges --first-parent <first PR commit>^..<head>`, so the merge commit is not scanned.
  Rejected: fingerprints alone (every new fixture line would be flagged again); a `gitleaks.toml`
  allowlist (the file is the generated default config, and a path or regex allowlist is wider than
  six known lines); disabling the rule.
- The fixture fix was committed before the merge, so the merged files already carry the new value.

Merge with master (`3f28b2b`, REL-OUTBOX-001 and others):
- **Conflicts.** `CheckoutHandler`: token and last 4, then the event, then master's cart removal +
  `outbox.Enqueue` in one save. Orchestrator tests: master's `IOutbox` mock; this branch's tests
  verify `EnqueueAsync(…, It.IsAny<CancellationToken>())`. Orders `TransactionBehaviorTests`
  (add/add): both tests, the log test on master's two-argument constructor. `CreateOrderTests`,
  `CheckoutHandlerTests`: both sides; token tests capture from the outbox mock and use master's
  `SeedCartAsync(userId, price, count)`. Docs and memory: both sections kept, master's first.
- **Pre-token compensation is now one save.** Master removed `OnStockReservedAsync`'s early
  `SaveAsync`, so a saga without a token saves only `PaymentFailed` (release + cancel enqueued
  first), not `StockReserved` then `PaymentFailed`. Test expectation updated; behaviour is better
  (atomic). AC-9 still holds.
- **Snapshots not hand-merged.** Saga: took master's, ran `dotnet ef migrations add
  ThrowawaySnapshotSync` → empty `Up`/`Down`, snapshot byte-identical to master's (this branch's
  snapshot change was the same entity rename master made); throwaway files deleted. Orders: the
  auto-merged snapshot was replaced with master's, regenerated the same way (the throwaway held
  exactly `ReplaceCardDataWithLast4`'s schema operations), and came out identical to the
  auto-merged one; throwaway files deleted.
- **Migration order: timestamps kept.** `ReplaceCardDataWithLast4` (`20261204172447`) and
  `ScrubCardDataFromContext` (`20261204172536`) sort before master's `MoveIntegrationEventLogToOutbox`
  (`20261204181508`) and saga `AddOutbox` (`20261204181504`). Empty database: Id order, each pair
  touches different tables (`order_headers` vs the event log → `outbox_messages`;
  `checkout_saga_states.context_data` vs a new `outbox_messages`). Database already at master: EF's
  migrator applies every unapplied migration sorted by Id, so ours run after master's; the
  `--idempotent` scripts guard each block by its own `MigrationId`. Database already at this
  branch: master's apply on top. Rejected: re-timestamping after master's — a database that already
  ran this branch (the AppHost Postgres volume is persistent) would see the renamed Ids as new and
  re-run them, and `ReplaceCardDataWithLast4` would fail on the dropped `card_number`. Scrub SQL
  untouched.
- **Semantic fixes beyond the conflict hunks.** Master's new `CancelOrderTests` case set
  `OrderHeader.CardNumber` (→ `CardLast4`, in the merge commit). Payments' no-token decline now
  publishes with master's 60 s bounded token like the other direct publishes (`0b044b8`; guard moved
  after the timeout, so the decline also waits the simulated 100 ms).
- **Outbox payload holds no card data.** Structural: the outbox serialises each message by runtime
  type (`OutboxMessage.Create`), and none of `CartCheckedOutEvent`, `CreateOrderCommand` (nests the
  event) or `CreatePaymentCommand` has a card property or extension-data bag; an old message's card
  keys are dropped at deserialisation. Proven by `HandleAsync_When_CheckoutSucceeds_Then_OutboxRowHoldsNoCardData`
  (real `DbContextOutbox`) and the pre-token orchestrator test (payload as `OutboxMessage.Create`
  writes it); red with `CardLast4` set to the raw card and with a `[JsonExtensionData]` bag.
- **Outbox rows from before the token: documented, not migrated.** *(Superseded in review round
  2: migrations added, see below.)* A database that ran master
  between REL-OUTBOX-001 and this change has card data in `outbox_messages.content`
  (`shoppingcartdb`, `sagaorchestratorsdb`). The relay deletes Published rows after 1 day and nulls
  Failed rows' `content` after 7 days, so the operator clean-up in `docs/CHECKOUT_SAGA.md` now waits
  for that (with a check query) and adds `VACUUM FULL outbox_messages`. Rejected: a new data
  migration in ShoppingCart and the saga (new scope, and the scrub SQL must stay as reviewed).
- **Stale notes fixed** (`94ecbb4`): `docs/EVENT_BUS.md` and three outbox comments said checkout
  events carry card data.
- **Logs re-checked.** Merged `TxBehavior` and Orders `TransactionBehavior` log type names only and
  keep master's `ChangeTracker.Clear()` per retry; `LoggingBehavior` / `ValidationBehavior` diff
  against master is exactly this branch's `{@Command}` removal.

Review round 2 (PR #55 approved with findings; the lead listed the fixes):
- **Outbox scrub migrations** (Important). The relay does not always clear pre-token rows: Failed
  rows keep `content` 7 days, Pending rows for unroutable messages are never pruned, and the saga's
  `CreateOrderCommand` nests the card under `Event`. Added data-only migrations with an empty
  `Down`: ShoppingCart `20261205011543_ScrubCardDataFromOutbox` (after `…181457_AddOutbox`) and saga
  `20261205011549_ScrubCardDataFromOutbox` (after `…181504_AddOutbox`; also `#- '{Event,…}'`, WHERE
  also on `content::jsonb -> 'Event'`). The SQL is the lead's. Idempotent because the WHERE only
  matches rows that still hold a key; NULL `content` excluded. Key casing checked:
  `OutboxMessage.Create` calls `JsonSerializer.Serialize(@event, eventType)` with no options, so
  keys are the PascalCase property names (`CardNumber`, `CVV`, `ExpiryMonthYear`, `Event`); pinned
  by `Create_When_CommandsSerialised_Then_KeysArePascalCaseAsTheScrubSqlExpects`. jsonb rewrites
  the text (keys reordered, spaces added); the relay's `OutboxMessage.Deserialize` reads it, shown by
  tests that use the exact text PostgreSQL wrote. A scrubbed Pending row is a token-less message:
  the saga compensates it (`CartCheckedOutEvent`), Orders accepts it (`CreateOrderCommand`,
  `CardLast4` null is valid) and Payments declines it (`CreatePaymentCommand`; the Payments
  pre-token test now runs that payload too). Model unchanged; snapshots untouched.
- **Docs**: `docs/CHECKOUT_SAGA.md` lists the four data migrations; the operator clean-up keeps the
  query as a check and `VACUUM FULL` as optional; `docs/EVENT_BUS.md` says the migrations strip
  card data from older rows.
- **Minor**: `.gitleaksignore` and this ticket no longer claim a `test_` stopword;
  `TransactionBehaviorTests` uses `tok_do-not-log-0001` (entropy 3.2; the old value, 4.4, was quiet
  only through the `log`/`not` stopwords). Emulation over the PR range: 0 findings beyond the six
  fingerprints.

Merge with master (`bb6706f`, REL-SAGA-001):
- **Pre-token step inside `TransitionAsync`.** Master's steps each call `TransitionAsync(expected,
  next, enqueueCommands)`, whose loop loads the saga, applies the status guard and replay check,
  enqueues, saves and retries on `xmin`. The pre-token decision depends on the loaded saga, so a new
  overload takes `chooseStep` (target status + commands, picked from the saga on every attempt);
  the old signature delegates to it, so master's other steps are unchanged. `OnStockReservedAsync`
  picks `StockReserved` + `CreatePaymentCommand`, or for a saga without a token `PaymentFailed` +
  the payment-failure compensation with the usual `ReleaseStock` / `CancelOrder` ids
  (`EnqueuePaymentCompensationAsync`, shared with `OnPaymentFailedAsync`). A replayed
  `StockReservedEvent` on a compensated pre-token saga finds `PaymentFailed` = its target: no-op.
  Rejected: reading the saga before calling `TransitionAsync` (tried first: an extra read outside
  the retry loop, which broke REL-SAGA-001's read-count tests); overriding the status in `apply`
  (works, but hides the real target from the guard's replay check); calling `OnPaymentFailedAsync`
  as before (its guard expects `StockReserved`, so from `OrderCreated` it would do nothing).
- **Tests.** Master's orchestrator suite kept whole, with its fixtures moved to the token shape
  (`CreateCheckedOutEvent`, `CreateSaga`; `SeedSagaAsync` gained `preToken`). This branch's tests
  adapted (`TryStartAsync` capture, step-id checks) plus three: replay no-op, re-enqueue on an `xmin`
  conflict, and two deliveries over InMemory with the real outbox and repository committing one
  compensation (`cancel.Reason` = the pre-token reason).
- **Snapshot and migrations.** Saga snapshot = master's; a throwaway migration on the merged model
  was empty (files deleted). `ScrubCardDataFromOutbox`'s Designer was refreshed from that throwaway
  so the newest migration carries the merged model (its Id kept). Order:
  `…172536_ScrubCardDataFromContext`, `…172753_AddSagaIdempotency`, `…181504_AddOutbox`,
  `20261205011549_ScrubCardDataFromOutbox`; on a database at `bb6706f` EF applies the first and the
  last (Postgres run above).
- **Payments ordering** (`a2d3996`). REL-SAGA-001 added a "Charging order … with idempotency key"
  log and the simulated delay before the publish timeout, so a token-less command was logged as
  charged before being declined. The timeout and the decline now come first. This replaces
  `0b044b8`'s note that the decline also waits the simulated 100 ms.
- **Docs and memory**: master's Idempotency section, then Payment Data; the state-guard table gains
  the pre-token row.

Review round 3 (PR #55 approved with findings at `2036e25`; the lead listed the fixes):
- **I-1: a `\u0000` escape no longer stops the scrubs.** System.Text.Json writes a NUL as `\u0000`,
  `jsonb` rejects it, and checkout fields reach the events unfiltered, so one checkout with a NUL in a
  name made `content::jsonb` / `context_data::jsonb` fail and the services crash-loop at startup.
  All three JSON scrubs (Ids kept) now (1) parse only rows whose text holds a card key — a LIKE on the
  quoted property name, which never occurs unescaped inside a JSON string — so rows without card
  keys are never cast or rewritten; (2) before the cast set escaped backslashes aside as `chr(1)`,
  turn each `\u0000` into U+FFFD (`chr(65533)`) and put the backslashes back; (3) compute the parsed
  document once in an `UPDATE … FROM (SELECT …)` so SET and WHERE share it. Chosen over the
  reviewer's `replace(content, '\u0000', …)` because that turns a typed backslash-u0000 (stored as
  `\\u0000`) into `\` + U+FFFD, an invalid escape: the cast fails again (shown on PostgreSQL). `E''`
  strings and `chr()` keep the SQL independent of `standard_conforming_strings` and keep raw control
  characters out of the C# source. `chr(1)` is safe as a placeholder because valid JSON text never
  holds a raw control character. Rejected: a per-row `DO` block catching SQLSTATE 22P05 — a caught
  row either keeps its card data (PCI) or needs the same rewrite anyway, and errors swallowed in a
  migration hide problems. Scrubbed NUL rows hold U+FFFD where the NUL was; the relay deserialises
  them like any other.
- **M-1:** the token-less step logs `Saga {SagaId}: no payment token (started before SEC-PCI-001);
  compensating` inside its enqueue, so once per transition attempt and never on a replay; saga id
  only.
- **M-2 (no change):** `chooseStep` deserialises `ContextData` before the status guard on every
  attempt, also for an event the guard then ignores. Cost: one JSON parse per message; a corrupt
  context would throw for a stale event too, where master's code ignored it first. Accepted: context
  is written once at start by the orchestrator itself.
- **M-3, M-4:** `HandleAsync_When_PaymentTokenMissing_Then_DeclinesWithoutLoggingACharge` (plus a
  positive counterpart) and `OnStockReservedAsync_When_PreTokenSagaEventIsOutOfOrder_Then_DoesNothing`.
- **M-5:** the operator clean-up says to re-run the migration's `UPDATE` when the check is not 0.

## Gotchas
- The shared scratchpad is used by parallel agents: the first baseline build log was overwritten
  by another worktree's build (its paths named `agent-a4a3a1878ba365821`). The baseline counts
  recorded on 2026-12-05 match the brief's master baseline, and the final non-incremental build
  of this branch matches them per project; logs now live in a private subfolder.
- `dotnet ef migrations add` on the saga produced an empty migration and corrected the snapshot's
  stale entity name (`Mango.SagaOrchestrators.Entities.CheckoutSagaState` →
  `Mango.Orchestrators.…`). The new migration uses namespace `Mango.Orchestrators.Data.Migrations`;
  `Init` keeps the old `Mango.SagaOrchestrators…` one. EF finds migrations by attribute, so both run.
- `dotnet-ef` 10.0.5 (global) works against EF Core 10.0.15 with a version warning only.
- The migration SQL was checked with `dotnet ef migrations script` but not run against PostgreSQL
  (no local server; Docker left alone for the parallel agents). The first AppHost start applies it.
  *(Round 2: run on a throwaway PostgreSQL, see Step 6.)*
- With the C# version this repo builds with, a Moq expression may omit `IEventBus.PublishAsync`'s
  optional `CancellationToken`: it compiles and then matches only `default`. Pass a token matcher
  explicitly (master's gotcha said it would not compile; it does).
- `EventBus.RabbitMQ.Tests.RabbitMQEventBusTests.OnMessageReceived_When_MessageHandled_Then_ReceiveSpanOmitsCardData`
  is flaky after master's REL-OUTBOX-001: its global `ActivityListener` also records spans from
  `RabbitMQEventBusPublishTests` running in parallel ("should have single item but had 2"). It
  failed once in the first full run and passed in six project runs and the next full run. Not
  touched here (master's tests); flagged to the lead. It failed once more in round 2 (2 of 4 full
  runs so far); master `bb6706f` does not change it. The final full run passed.
- `dotnet ef database update` on an empty database logs "Failed executing DbCommand" for its first
  `SELECT … FROM "__EFMigrationsHistory"`: EF probes the history table before creating it. Benign.
- Shouldly's string `ShouldContain` / `ShouldNotContain` ignore case unless `Case.Sensitive` is
  passed; the key-casing test passes it.
- The Bash tool halves doubled backslashes in heredocs (`\\` arrives as `\`). SQL and C# with
  backslashes were written with the file tools, or built with `chr(92)`.
- `git show origin/master:path` in Git Bash needs `MSYS_NO_PATHCONV=1`, or the path is mangled.

## Open Questions
- Follow-ups (from the round-3 review; not in this ticket):
  - `CheckoutRequestValidator` accepts control characters in names and phone. A raw NUL then fails
    the Orders insert (PostgreSQL text cannot hold it), so the saga stays in `Started`. Reject or
    strip control characters at checkout.
  - Master's `20261204181504_AddOutbox` Designer model (REL-OUTBOX-001) lacks REL-SAGA-001's saga
    idempotency fields. Harmless for applying migrations; the newest Designer
    (`ScrubCardDataFromOutbox`) and the snapshot carry the full model.
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Manual follow-ups (operator)
- Dead-letter purge and optional `VACUUM FULL`: the steps, in order ("after the new services are
  deployed and the old backlog has drained"), now live in `docs/CHECKOUT_SAGA.md` → "Operator
  clean-up" (review fix 3). Queues: `orders-domain.queue.dlx`, `orders.queue.dlx`,
  `payments.queue.dlx`; databases `orderdb` and `sagaorchestratorsdb`. Not done by this change.
- e2e after the master merges (lead, one branch at a time): AC-15 is unticked until it passes
  again on the merged code (now with REL-SAGA-001 too). Run `pnpm --dir tests/e2e test checkout-health.spec.ts
  coupons.spec.ts`. Check that a cart checkout reaches "payment succeeded", the over-stock case
  stops at stock reservation (it uses the updated `publishCartCheckedOut`), and that
  `orders-domain.queue.dlx` / `payments.queue.dlx` gain no new messages. Also confirm both
  services start, i.e. the two migrations apply. Manual Mango.Web check: submitting checkout
  without a card number or CVV is blocked by the browser (`required`).

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*
### 2026-12-05
- Branched from `origin/master` (`194aba7`) in an isolated worktree. The user asked for the ticket
  to be implemented directly with the design given in the request, so the plan was written and
  work proceeded without an approval pause.
- Baseline `dotnet build MangoAspire.sln`: 0 errors, 108 unique warnings (Identity.API 82,
  Mango.Web 16, Products.API.Tests 5, Products.API 2, ShoppingCart.API 1, ShoppingCart.API.Tests 1,
  Orders.API.Tests 1).
- Correction: that baseline log turned out to be another agent's (shared scratchpad, see
  Gotchas). Its counts equal the brief's master baseline, which is what the final build is
  compared against.
- Implemented all steps; the lead then asked (at the user's direction) to decide choices without
  asking and to not start the AppHost or run e2e — choices are under Decisions, e2e is a manual
  follow-up.
- Verified: build, full test suite, format on changed files, e2e typecheck, EF pending-model check,
  harness check (evidence under Step 3). Red/green shown for the two log tests by temporarily
  restoring the pre-fix behaviours.
- Committed in three commits; status `awaiting_approval`: PR review, the e2e run and the operator
  follow-ups are the user's call.
- Code review came back "merge after fixes" with five findings; the lead decided to fix all five
  on this branch. Implemented as recorded under Decisions → "Review fixes": pre-change sagas and
  messages now compensate (event token optional, orchestrator guard, Payments declines), the two
  remaining `{@Command}` log lines go, operator clean-up moved into `docs/CHECKOUT_SAGA.md`,
  `CardLast4` validated in `CreateOrder`, and Mango.Web checkout gives feedback. Memory
  (`checkout-saga.md`) corrected so it no longer implies scrubbed rows behave like new ones.
- Re-verified (Step 3, "Review fixes re-verified"); red-first shown for the pre-token and logging
  tests by temporarily restoring the pre-fix files. Committed as
  `fix(checkout): address SEC-PCI-001 review findings (SEC-PCI-001)`; not pushed. Status stays
  `awaiting_approval`.
- Spec `specs/checkout-card-data/` added after implementation: the change is user-facing, so
  implement-ticket Step 1 wanted one, and it had been missed. Written from the Plan, Decisions and
  evidence above; ACs ticked only with cited evidence. Re-ran for it: the four affected test
  projects (ShoppingCart 29, Orders 17, Payments 16, Orchestrators 17 passed, 0 failed),
  `has-pending-model-changes` for Orders and the saga ("No changes have been made to the model
  since the last migration.") and the card-field grep (no matches); AC-15 cites the lead's e2e run
  (`pnpm --dir tests/e2e test` -> "22 passed", empty database). Open, with the manual check
  written on each: AC-11/AC-12 (Mango.Web required fields and error message) and AC-13/AC-14 (data
  migrations on existing rows).
- PR #55 round (lead's brief): gitleaks flagged six fixture lines and the PR conflicted with
  master after REL-OUTBOX-001. `gitleaks` and `gh` are not installed; the bot's comments were read
  from the GitHub API, and a small offline emulation of `generic-api-key` (regex, entropy,
  allowlists, stopwords, `.gitleaksignore`) reproduced exactly the six findings before the fix and
  0 after. Committed the fixture/fingerprint fix first (`7fcbe75`), then merged `origin/master`
  (merge, no rebase) and resolved as recorded under Decisions; follow-ups `d91fd97`, `0b044b8`,
  `94ecbb4`. Evidence under Step 5. AC-15 unticked pending the e2e re-run; AC-16 added. Pushed to
  `origin/fix/SEC-PCI-001-stop-storing-card-data` without force. Status stays `awaiting_approval`.
- Review round 2 (PR #55 approved with findings) and a second master merge (REL-SAGA-001,
  `bb6706f`), both at the lead's request. Added the two outbox scrub migrations with tests and ran
  them, the context scrub and the Orders migration on a throwaway PostgreSQL from master-state
  databases (Step 6); fixed the minor findings; merged master and moved the pre-token step into
  `TransitionAsync`; Payments now declines before the simulated charge. Re-verified (Step 6).
  AC-13/AC-14 ticked with the Postgres evidence, AC-17 added; AC-15 waits for the lead's e2e run.
  Pushed without force. Status stays `awaiting_approval`.
- Review round 3 (approved with findings; the lead's e2e run on `2036e25`: 47 passed). Fixed I-1 in
  all three JSON scrubs and proved it on a throwaway PostgreSQL through `dotnet ef database update`
  (red with the committed SQL first); M-1, M-3, M-4, M-5 done, M-2 recorded; two follow-ups listed
  under Open Questions. Re-verified (Step 7). AC-15 left for the lead's e2e re-run. Pushed without
  force. Status stays `awaiting_approval`.
- 2026-12-05 (lead): PR #55 merged into master as `86567e7`. Status completed, spec
  `specs/checkout-card-data/` shipped. Still open: AC-11 and AC-12 (manual Mango.Web checks). The
  follow-ups under Open Questions and "Manual follow-ups (operator)" stand, and are also listed in
  the audit backlog's follow-ups section.
