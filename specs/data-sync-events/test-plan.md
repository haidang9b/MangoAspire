# Test plan

## Coverage strategy
Backend logic is covered by xUnit + Moq + Shouldly in `tests/`:
- the framework, proved generic by a test-only entity and replica in `tests/Mango.Infrastructure.Tests`;
- the event-bus changes;
- Products.API's publishing and soft deletes;
- both consumers' mappers and wiring.

EF InMemory cannot run `ExecuteUpdate`, so the stock release (AC-3) is covered by the e2e suite and a
manual check, and is added to TEST-INT-001's follow-ups. Behaviour across services needs the AppHost:
the lead runs the Playwright suite in `tests/e2e` and the manual checks after the branch is reviewed.
No SPA change is planned.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |              |      x      |            |   x    |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |              |      x      |            |        |
| AC-7  |      x       |             |            |   x    |
| AC-8  |      x       |      x      |            |        |
| AC-9  |      x       |             |            |        |
| AC-10 |              |      x      |            |   x    |
| AC-11 |              |             |            |   x    |
| AC-12 |              |             |      x     |        |
| AC-13 |      x       |             |            |        |
| AC-14 |      x       |             |            |        |
| AC-15 |      x       |             |            |   x    |
| AC-16 |      x       |             |            |        |
| AC-17 |      x       |             |            |        |
| AC-18 |      x       |             |            |   x    |
| AC-19 |      x       |             |            |        |

"Integration" here means the Playwright e2e suite against a running AppHost
(`tests/e2e/tests/product-sync.spec.ts` plus the existing specs).

## Scenarios
- Priority 1 (main flow):
  - the framework round trip on a test-only entity: create, update, unchanged save, remove (AC-16);
  - product create, update and delete publish with no slice code (AC-1);
  - the cart follows a price change (AC-6);
  - every consumer requests a snapshot on start-up, and an empty one fills itself (AC-7).
- Priority 2 (functional):
  - a reservation publishes per product next to `StockReservedEvent`, including after a retry
    (AC-2);
  - a release publishes per product (AC-3);
  - the snapshot route republishes at current revisions, tombstones included (AC-8);
  - a stock-only change leaves the vector row alone (AC-9);
  - soft delete hides a product from every read and reservation (AC-14);
  - generic routing keys and the outbox round trip (AC-17).
- Priority 3 (unhappy, edge and permission):
  - stale, equal and missing revisions (AC-4);
  - tombstones, a delete for an unknown row, and re-insert (AC-5);
  - a failed save or failed reservation publishes nothing (AC-1, AC-2);
  - the snapshot request is retried while the source's queue is not bound (AC-7);
  - snapshot route 403 and 401, and the old route answers 404 (AC-8);
  - the request handler runs once when subscribed from two exchanges (AC-13);
  - a missed delete is repaired at the next start (AC-15);
  - a different epoch applies whatever the revision (AC-18);
  - a failed save's sync events are never committed by a later save on the same context (AC-19);
  - a reconnect after a broker restart sends a new snapshot request (AC-7).
- Priority 4 (rare):
  - upgrade of a volume that ran Debezium, and the cleanup again after an older branch ran
    (AC-11);
  - recreated productdb with surviving consumer copies (AC-18, manual);
  - no Debezium resources in the AppHost or Compose (AC-10);
  - no references to Debezium remain (AC-12, by `git grep`).

## Risks
- `ReleaseProductStock` has no unit test (EF InMemory cannot run `ExecuteUpdate`). Only e2e and a
  manual check cover it until TEST-INT-001 lands.
- The interceptor's interplay with `ReserveProductStock`'s retry loop and savepoints (design.md §3,
  §6) is unit-tested on InMemory, which has no real transactions or savepoints. Whether EF raises its
  failure hook for an exception thrown by another interceptor must be confirmed (§3). The e2e checkout
  suite is the real check.
- Branches share the dev volumes. Expand-only migrations keep older branches working (§9), but the
  lead's e2e queue should still run this branch last of the in-flight ones, then switch back to
  `master` once, to check that older code still starts on the expanded schema.
- The start-up snapshot request depends on the consumer's queues being bound first (design.md §4). A
  wrong "ready" signal shows up only when the stack starts, so AC-7's manual check must start
  ShoppingCart.API and ChatAgent.App with empty copies.
- Postgres's refusal to start with a logical slot and a lower `wal_level` is why this ticket keeps
  `wal_level=logical`. The follow-up must first check that `pg_replication_slots` is empty.
