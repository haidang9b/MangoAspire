---
id: PERF-API-001
kind: chore
status: completed
priority: normal
createdUtc: 2026-12-10T13:31:00Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-10T16:21:52Z
tags: [performance, ef-core, migrations, rabbitmq, outbox, openiddict, logging]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# PERF-API-001 — Backend performance fixes from the read-only audit

## Plan
*Approved by the lead in the delegation brief (2026-12-10); no user-facing change, so no spec.*

### Goal
Fix eight backend performance findings from a read-only audit: a DB transaction held across an
HTTP call, missing saga and coupon indexes, an extra SELECT per saga transition, a RabbitMQ
consumer with no prefetch and a per-message reflection scan, outbox pruning that loads rows to
delete them, OpenIddict tokens that are never pruned, and SQL logged at Information.

### Scope
- In: ShoppingCart's Checkout and ApplyCoupon slices; `Mango.Orchestrators` (saga indexes +
  migration, `SagaRepository.SaveAsync`); `RabbitMQEventBus.cs` and `EventBusOptions`;
  `OutboxProcessor`; Coupons.API (partial index + migration); OpenIdentity.App (Quartz pruning);
  `appsettings.json` Logging of the services that use EF Core; `TxBehavior`, `ValidationBehavior`,
  `IdentifiedBehavior` log levels.
- Out (lead's brief): any change or migration in Products.API or ChatAgent.App beyond
  `appsettings.json`; ShoppingCart's Entities/Migrations/IntegrationHandlers/Cdc;
  `RabbitMqStreamConsumer.cs`; `LoggingBehavior.cs` (SEC-LOG-002); `processed_messages` index and
  retention; saga retention; the products `pg_trgm` index; ChatAgent costs; the Payments provider
  call; the Azure OpenAI double resilience handler. No AppHost, no `tests/e2e` (the lead runs e2e).

### Steps
1. Checkout / ApplyCoupon: plain `IRequest<ResultModel<bool>>`, so `TxBehavior` opens no
   transaction around the Coupons.API call (validators kept).
2. Saga indexes `(status_id, updated_date)` and a plain `(cart_id)` lookup + migration.
3. `SagaRepository.SaveAsync`: `FindAsync` instead of a query, so a tracked saga costs no SELECT.
4. `EventBus:PrefetchCount` (default 20, validated) applied with `BasicQosAsync` before consuming;
   routing-key → type map built once.
5. Outbox pruning with `ExecuteDelete`/`ExecuteUpdate`, only if coverage can be kept honestly.
6. Coupons partial index `(coupon_id) WHERE released_at IS NULL` + migration.
7. OpenIddict Quartz pruning (in-memory store).
8. EF command logging at Warning in each EF service's `appsettings.json`; per-command behaviour
   lines to Debug.

### Verification
`dotnet build MangoAspire.sln` (no new warnings vs the origin/master baseline), `dotnet test
MangoAspire.sln`, `dotnet format --verify-no-changes MangoAspire.sln`,
`scripts/sync-agent-harness.ps1 -Check`. Query plans cannot be checked here (no database).

### Risks and open questions
- Checkout without `TxBehavior`: EF's own `SaveChanges` transaction keeps the cart delete and the
  outbox row atomic; the relay is woken by `OutboxInterceptor` after a transaction-less save.
- New indexes are created with plain `CREATE INDEX` (a short write lock on small tables).

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define goal and scope
  - [x] Write the plan above
  - [x] Plan approved by the user — the lead's delegation brief
- [x] **Step 2 — Execute**
  - [x] 1. Checkout / ApplyCoupon skip TxBehavior
  - [x] 2. Saga indexes + migration
  - [x] 3. SaveAsync without the extra SELECT
  - [x] 4. RabbitMQ prefetch + routing-key map
  - [x] ~~5. Outbox pruning with ExecuteDelete/ExecuteUpdate~~ — skipped: EF InMemory cannot run them and coverage cannot be kept honestly (D5); TEST-INT-001 follow-up
  - [x] 6. Coupon redemption partial index + migration
  - [x] 7. OpenIddict Quartz pruning
  - [x] 8. Log volume
- [x] **Step 3 — Verification**
  - [x] Affected build/lint/tests passing — `dotnet test MangoAspire.sln`: 10 projects, 1086
    passed, 0 failed; `sync-agent-harness.ps1 -Check`: OK. `dotnet format --verify-no-changes`
    exits 2 on 17 pre-existing CHARSET/FINALNEWLINE errors, none in a file this branch changed
  - [x] Zero compiler warnings (fix-warnings), if code changed — no new ones: 154 unique warnings,
    the same set as the `origin/master` baseline (0 errors)
  - [x] e2e run on this branch (the lead, 2026-12-10, worktree at `4632863`)
    - Evidence: Duende (Identity.API running): `pnpm --dir tests/e2e test` -> 81 passed (2.6m), 0 failed.
    - Evidence: OpenIddict (`dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj -- --IdentityType OpenIddict`,
      OpenIdentity.App running, so the Quartz wiring started cleanly): `pnpm --dir tests/e2e test` -> 81 passed (2.9m), 0 failed.
    - Evidence: RabbitMQ dead-letter queue counts unchanged before and after both runs (carts 10,
      chatagent 10, orders 1, others 0, all pre-existing): nothing new dead-lettered.
  - [x] Manual `EXPLAIN` on Postgres (the lead, pg18, `set enable_seqscan=off` since the tables are
    tiny)
    - Evidence: `TryStartAsync` shape -> BitmapOr of `ix_checkout_saga_states_source_event_id` and
      `ix_checkout_saga_states_cart_id_lookup`.
    - Evidence: `FindStuckAsync` shape -> Bitmap Index Scan on `ix_checkout_saga_states_status_id_updated_date`.
    - Evidence: `GetCheckoutHealth` group-by -> Index Only Scan on `ix_checkout_saga_states_status_id_updated_date`.
    - Evidence: RedeemCoupon live-use count -> Index Only Scan on `ix_coupon_redemptions_coupon_id` (partial).
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`, if applicable
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/`, if non-obvious

## Links
- Branch: `perf/PERF-API-001-backend`
- Commits: `fb6a0a2` (1, Checkout/ApplyCoupon), `4c2df2d` (2, saga indexes), `4eeda07` (3,
  SaveAsync), `7fea5a1` (4, prefetch + routing map), `c925fee` (6, coupon index), `9077728` (7,
  OpenIddict pruning), `13e7200` (8, log volume), `a943075` (AC-8 test name kept), `1f7450b`
  (docs, memory, ticket close-out)
- PRs: #81 (squash merge `9a5be62`)
- Files: `src/Services/ShoppingCart.API/Features/Carts/{ApplyCoupon.cs,Checkout/CheckoutDto.cs}`,
  `src/Services/Mango.Orchestrators/{Data/SagaDbContext.cs,Repositories/SagaRepository.cs}`,
  `src/EventBus.RabbitMQ/{EventBusOptions.cs,RabbitMQEventBus.cs}`,
  `src/Services/Coupons.API/Data/EntityTypeConfigurations/CouponRedemptionConfiguration.cs`,
  `src/Services/OpenIdentity.App/Extensions/WebApplicationBuilderExtensions.cs`,
  `src/Shared/Mango.Infrastructure/Behaviors/{TxBehavior,ValidationBehavior,IdentifiedBehavior}.cs`,
  nine `src/Services/*/appsettings.json`; migrations `20261210133723_AddSagaLookupIndexes`
  (orchestrator) and `20261210134552_AddLiveRedemptionIndex` (Coupons)
- Docs: `docs/EVENT_BUS.md`, `docs/CHECKOUT_SAGA.md`, `docs/infrastructure/database-schema.md`
- Memory: `.agent/memory/architecture.md`, `.agent/memory/domains/checkout-saga.md`,
  `.agent/memory/domains/identity.md`, `.agent/memory/domains/observability.md`,
  `.agent/memory/index.md`

## Decisions
- **D1 — Checkout and ApplyCoupon are plain `IRequest<ResultModel<bool>>` (finding 1).** Verified
  before changing: each handler calls `SaveChangesAsync` once, takes no savepoint and is not an
  `IIdentifiedCommand`; its reads take no locks at Read Committed, so the transaction gave no
  isolation, only an idle connection during the Coupons.API call (up to the resilience handler's
  ~30 s). EF wraps the single save in its own transaction, so the cart delete and the outbox row stay
  atomic, and `OutboxInterceptor` wakes the relay after a transaction-less save. A double-submitted
  checkout still fails on the second cart delete (0 rows → `DbUpdateConcurrencyException`), as
  before. Side benefit: a transient database error is retried per statement by the execution
  strategy instead of re-running the whole handler, Coupons.API call included. The only pin found
  was `CheckoutPipelineLoggingTests`' TxBehavior case (it asserted TxBehavior logged something);
  it now asserts that TxBehavior logs nothing. Its name stays
  `HandleAsync_When_TxBehaviorRunsCheckoutCommand_Then_LogsNoCardData`: shipped
  `specs/checkout-card-data` AC-8 cites it as evidence (`-Check` flagged the rename), and logging
  nothing still proves it. No new interface: two request types do not justify
  one.
- **D2 — Saga indexes (finding 2): a plain `ix_checkout_saga_states_cart_id_lookup (cart_id)` and
  `ix_checkout_saga_states_status_id_updated_date (status_id, updated_date)`; migration
  `20261210133723_AddSagaLookupIndexes`.** `TryStartAsync`'s
  `source_event_id = … OR (cart_id = … AND status_id NOT IN …)` can now be a BitmapOr of the unique
  `source_event_id` index and the cart lookup (the partial unique index needs
  `source_event_id IS NOT NULL`, which the query does not imply). `(status_id, updated_date)` serves
  `FindStuckAsync` (status IN …, updated_date < cut-off, ordered by updated_date) and lets the
  checkout-health GROUP BY status read the index. A plain `(cart_id)` rather than
  `(cart_id, status_id)`: the `NOT IN` cannot be an index condition, so the extra column would buy
  nothing. No retention or deletion (product decision). Plain `CREATE INDEX` like every earlier
  migration; query plans were not checked (no database here).
- **D3 — `SagaRepository.SaveAsync` uses `FindAsync` (finding 3).** The orchestrator always passes
  the instance `GetAsync` tracked; `FindAsync` returns it from the change tracker with no query. The
  old re-query did not refresh a tracked entity either (identity resolution keeps its values and its
  `xmin` original value), so the concurrency check, the tracker clear and the
  `DbUpdateConcurrencyException` on a lost race are unchanged; an untracked copy still gets one read,
  and a missing saga still throws `InvalidOperationException`. The one observable difference: a row
  deleted under a tracked saga is now a lost race (0 rows updated) instead of "Saga not found";
  sagas are never deleted, and the orchestrator's reload then throws "Saga not found" anyway.
  `SaveAsync_When_TrackedSagaRowWasDeleted_Then_ThrowsConcurrencyExceptionAndClearsTracker` (renamed
  in review from `…_SagaIsAlreadyTracked_Then_DoesNotReadItAgain`) failed against the old code and
  passes now.
- **D4 — `EventBus:PrefetchCount` (finding 4): `ushort`, default 20, `[Range(1, ushort.MaxValue)]`,
  validated at start-up like the other `EventBus` keys.** It lives on `EventBusOptions` (bound from
  `EventBus`), not next to `StreamConsumerOptions.PrefetchCount`, because another branch deletes the
  stream consumer. 0 is refused: for `basic.qos` it means "no limit", the very problem. Applied with
  `BasicQosAsync(0, n, global: false)` after the bindings and right before `basic.consume`, so a
  set-up retry on a new channel sets it again; a failure there goes through the same transient /
  configuration classification as the declares. Handlers still run one at a time
  (`ConsumerDispatchConcurrency` is the client default of 1; nothing overrides it), so 20 only bounds
  the client-side buffer. The routing-key → type map is built once in the constructor from
  `RabbitMQInfo` (complete by then: `AddSubscription` runs before the provider is built), first
  registration wins as in the old scan. `StreamSubscriptionInfo.cs`'s remark that classic queues
  leave the prefetch unset is now stale but was left alone: that file goes with the stream consumer
  on the other branch. `RabbitMqStreamConsumer.cs` untouched.
- **D5 — Outbox pruning left as is (finding 5); TEST-INT-001 follow-up.** `ExecuteDeleteAsync` /
  `ExecuteUpdateAsync` throw on EF InMemory, the only provider the unit tests may use
  (`.claude/rules/backend-testing.md`), so the two `PruneAsync` tests would have to go: the
  published-row filter and the payload redaction would be left untested. The ways to keep them are
  all ruled out: a provider check that keeps the old path for InMemory (the lead excluded it: the
  tests would cover code production never runs), SQLite (a new test provider and package, against
  the rule), or testing only the extracted predicates (the redaction would then be written twice,
  as `RedactContent()` and as SQL setters for `content` and `concurrency_stamp`). The cost being
  fixed is small: one pass per `PruneInterval` (1 h) loading at most 500 rows per batch. Do it
  under TEST-INT-001, with a real-Postgres test of both statements (batching by `id IN (SELECT …
  LIMIT 500)`, and a fresh `concurrency_stamp` per redacted row so a relay's claim still conflicts).
- **D6 — Coupons partial index `ix_coupon_redemptions_coupon_id (coupon_id) WHERE released_at IS
  NULL` (finding 6); migration `20261210134552_AddLiveRedemptionIndex`.** It serves the total count
  (`MaxUses`), which grows with the coupon's popularity; EF drops `@userId IS NULL OR …` for a null
  parameter, so that SQL is `coupon_id = @id AND released_at IS NULL`, implied by the index
  predicate (index-only when the visibility map allows). The per-shopper count keeps the existing
  `(coupon_id, user_id)` index: it touches one shopper's rows. Not `(coupon_id, user_id) WHERE …`:
  same property set as the existing unnamed index, so it would need the named-index workaround
  (D2 gotcha) for little gain. Query plans not checked (no database). Also added a
  `HasPendingModelChanges` test for Coupons, which had none.
- **D7 — OpenIddict pruning through Quartz, as OpenIddict documents it (finding 7):**
  `AddQuartz(UseSimpleTypeLoader, UseInMemoryStore)`, `AddQuartzHostedService(WaitForJobsToComplete
  = true)` and `UseQuartz()` on `AddCore`. Defaults kept: an hourly job prunes tokens and
  authorizations that are no longer valid once they are older than 14 days (the minimum lifespan,
  equal to the refresh tokens' 14-day lifetime), retried twice on failure. The in-memory store is
  enough: the only job is OpenIddict's, rebuilt at every start; several instances may prune at once
  (set-based deletes). No package change (both were referenced but unused). Duende (`Identity.API`)
  untouched.
- **D8 — Log volume (finding 8).** `"Microsoft.EntityFrameworkCore.Database.Command": "Warning"` in
  the `appsettings.json` of the nine services that use EF Core (ChatAgent.App, Coupons.API,
  Identity.API, Mango.Orchestrators, OpenIdentity.App, Orders.API, Payments.API, Products.API,
  ShoppingCart.API; the brief allows the appsettings edit in the out-of-scope services). Gateway,
  Mango.Web and the AppHost run no EF Core and were left alone. The `appsettings.Development.json`
  files set only `Default` and `Microsoft.AspNetCore`, so the base value applies in Development too
  and they need no edit. A failed command still logs (EF writes it at Error); slow queries keep
  `PerformanceInterceptor`'s own category. Every per-command line of `TxBehavior`,
  `ValidationBehavior` and `IdentifiedBehavior` moved to Debug, except `IdentifiedBehavior`'s
  "already processed" line (a skipped duplicate), which stays at Information at the review's request:
  duplicates are rare and that line is what shows at-least-once delivery when diagnosing it.
  `LoggingBehavior` untouched (SEC-LOG-002).
- **D9 — `.agent/state/current.json` left untouched.** It is a derived cache ("the tickets win"),
  and setting then clearing `activeTicketId` on each of the lead's parallel branches would only
  produce merge conflicts; the ticket's `status` is the record.

## Gotchas
- A second index on a column that already has an unnamed one must be a *named* index in EF, and
  EFCore.NamingConventions still rewrites a named index's database name to the default
  (`ix_checkout_saga_states_cart_id1`) unless `HasDatabaseName` sets it explicitly.
- `dotnet ef migrations remove` connects to the database (to check whether the migration was
  applied); without one, delete the two files and `git checkout` the snapshot instead.
## Open Questions

## Follow-ups
- `RabbitMQEventBus.HandleDeadLetterMessageAsync` has no try/catch: if the dead-letter publish or its
  ack throws while the channel stays open, the message is never acked and, with the new prefetch of
  20, holds a window slot until the channel is recycled. Pre-existing, low probability; found in the
  PERF-API-001 review, not changed here.
- Outbox pruning with `ExecuteDelete`/`ExecuteUpdate` under TEST-INT-001 (D5).
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-10
- Ticket created from the lead's brief; branch `perf/PERF-API-001-backend` off `origin/master`
  (`4cb7b1c`).
- Baseline build of `origin/master`: 154 unique warnings, 0 errors. One commit per finding (5
  skipped, D5). After all commits: same 154 warnings, 1086 tests passing, harness check OK.
- `dotnet format --verify-no-changes MangoAspire.sln` fails on master already: 17 CHARSET /
  FINALNEWLINE errors in untouched files (Identity.API view models, OpenIdentity.App models and
  `Program.cs`, ChatAgent.App, Products.API `CatalogTypeDto`, Mango.Web, Mango.Core
  `OpenIdConnectOptions`). Every file this branch changed passes `--include` verification. Not
  fixed here (unrelated files).
- Not verified here (no database, no AppHost): query plans for the new indexes, and the e2e run
  (the lead runs it).
- Review (approved, no Critical/Warning) asked for four small changes: AC-8 evidence note in
  `specs/checkout-card-data`, a clearer saga test name, the duplicate-skip line back at Information,
  and the dead-letter follow-up above. Status back to `in_progress`: the lead completes the ticket
  after e2e and the `EXPLAIN` checks.
- Lead checks passed (worktree at `4632863`): e2e 81/81 under both Duende and OpenIddict, no new
  dead letters, and every new index used as planned (Step 3 evidence). Status `awaiting_approval`:
  only the PR and merge remain (the lead opens the PR).

### 2026-12-29
- #81 merged on 2026-12-10 as `9a5be62`. Ticket completed. The dead-letter follow-up is still in the code: `HandleDeadLetterMessageAsync` has no
  try/catch. This ticket is the only place it is recorded.
