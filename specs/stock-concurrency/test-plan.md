# Test plan

## Coverage strategy
- **Unit (xUnit + Moq + Shouldly):** `tests/Services/{Products,ShoppingCart,Orders}.API.Tests/`.
  - EF InMemory never changes `xmin` and ignores unique indexes, so the handler tests use a
    `SaveChangesInterceptor` (`ConflictingWriteInterceptor`, `ConcurrentCartCreationInterceptor`).
    It commits a competing write through a second context, then fails the save as PostgreSQL
    would.
  - Model tests build each service's model with the Npgsql provider through its design-time
    factory, with no connection. They check the `xmin` token and both indexes, and that the
    migrations match the model.
  - InMemory cannot run `ExecuteUpdateAsync`, so `ReleaseProductStock` has no unit test.
- **Integration:** the real-PostgreSQL scratch race harness recorded in the ticket's Session Log
  (2026-12-04, review re-run). It covers the real races, release contention and replay, the
  version round-trip, the cart migration merge and the concurrent first add-to-cart. It is not
  committed; TEST-INT-001 turns it into integration tests. It ran before the master merge
  (REL-OUTBOX-001). After the merges it was rebuilt and re-run against the merged code (outbox and
  in-transaction `IdentifiedBehavior` in the loop): the reserve races, release contention and
  replay, mixed load, multi-product releases, the two-product conflict (AC-22), the concurrent
  first add-to-cart and the migration order on a database at master. The version round-trip
  (AC-11 to AC-14) was not re-run; that code is unchanged by the merges.
- **E2E (Playwright, `tests/e2e`):** the lead ran `pnpm --dir tests/e2e test` against this branch on
  an isolated stack with an empty database -> 47 passed (before the master merge; to be re-run on
  the merged branch). Only the checkout specs touch this change: an uncontended reservation and a
  new cart under the unique index. No e2e spec races requests, edits a product or merges carts.
- **Lint/Build:** the SPA has no test runner. `pnpm --dir src/UI/mango-ui lint` and `build` pass
  (ticket Session Log, also after the master merge), which shows only that the `version` payload
  and SEC-XSS-001's error display type-check.
- **Manual:** the SPA's product form round-trip (AC-17).

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | E2E |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |      x       |      x      |            |        |     |
| AC-2  |              |      x      |            |        |     |
| AC-3  |      x       |      x      |            |        |     |
| AC-4  |      x       |      x      |            |        |     |
| AC-5  |      x       |             |            |        |     |
| AC-6  |      x       |             |            |        |  x  |
| AC-7  |              |      x      |            |        |     |
| AC-8  |      x       |      x      |            |        |     |
| AC-9  |              |      x      |            |        |     |
| AC-10 |              |      x      |            |        |     |
| AC-22 |              |      x      |            |        |     |
| AC-23 |              |      x      |            |        |     |
| AC-11 |              |      x      |            |        |     |
| AC-12 |      x       |      x      |            |        |     |
| AC-13 |      x       |      x      |            |        |     |
| AC-14 |      x       |      x      |            |        |     |
| AC-15 |      x       |             |            |        |     |
| AC-16 |      x       |             |            |        |     |
| AC-17 |              |             |     x      |   x    |     |
| AC-18 |      x       |      x      |            |        |     |
| AC-19 |      x       |      x      |            |        |     |
| AC-20 |              |      x      |            |        |     |
| AC-21 |      x       |             |            |        |     |

## Scenarios
- Priority 1 (main flow): two buyers for the last unit (AC-1); many buyers never oversell (AC-2);
  concurrent first add-to-cart leaves one cart (AC-18); an uncontended checkout still completes
  (AC-6).
- Priority 2 (functional): retry from fresh stock (AC-3); stale admin form refused, current form
  saved, no-version caller unchanged (AC-12 to AC-14); releases never lost and applied once
  (AC-7, AC-8); the migration merges duplicate carts (AC-20); both indexes exist (AC-19, AC-21).
- Priority 3 (unhappy / edge): retries exhausted publish the failure event and leave nothing
  pending (AC-4); a multi-product reservation whose second product conflicts decrements the first
  once (AC-22); concurrent first add-to-cart still succeeds with EF auto-savepoints off (AC-23); a transient save failure re-run decrements once (AC-5); delete or no-version
  update racing a reservation (AC-15, AC-16); mixed releases and reservations (AC-9);
  multi-product releases in opposite orders (AC-10); a unique violation on another constraint is
  rethrown, not swallowed (xUnit `HandleAsync_When_OtherUniqueConstraintViolated_Then_RethrowsDbUpdateException`).
- Priority 4 (UI / rare): the SPA sends `version` and, since the master merge, shows the API's
  stale-form message (AC-17); by-user queries use the new indexes (Non-functional, `EXPLAIN`).

## Risks
- The concurrency proof for release, the cart migration and the real races rests on scratch
  harnesses (2026-12-04, and rebuilt for the merged code on 2026-12-05), not on committed tests. A
  regression there would go unnoticed until TEST-INT-001 lands.
- Handler tests simulate PostgreSQL's conflict behaviour with interceptors. If EF or Npgsql changes
  how a 0-row `UPDATE` or a unique violation surfaces, the unit tests still pass.
- The cart merge was tested on hand-seeded duplicates only. Production data may hold shapes not
  seeded (for example, two duplicates with different coupons, where one coupon is dropped).
- The migration locks `cart_headers` and `cart_details` against writes for its transaction, so
  add-to-cart waits during the deploy.
- Under heavy mixed load, a few reservations exhaust their attempts with stock available and the
  order is cancelled (measured 2–3 of 20 before the merge, 2–6 of 20 on the merged code; one cold
  first run on a fresh container gave 14–16). Nothing is oversold or lost.
- `OrdersDbContextModelSnapshot.cs` will conflict with SEC-PCI-001's Orders migration at merge;
  `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse` catches a wrong
  merged snapshot.
