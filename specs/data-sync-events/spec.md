# Generic data sync through integration events (replace Debezium CDC)

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-10

## Problem

Products.API owns the catalog: products and catalog types. Two services keep a local copy of it:

- **ShoppingCart.API** shows names and prices in the cart and prices the checkout from its copy.
- **ChatAgent.App** answers product questions and runs vector search from its copy.

Today the copies are filled by Debezium CDC (`docs/CDC.md`). A Debezium Server container reads
productdb's write-ahead log and publishes every row change of `products` and `catalog_types` to the
RabbitMQ stream `mango.cdc.stream`. Each consumer reads the stream from its own stored offset.

Debezium's only purpose in this project is to keep these copies in sync (owner, 2026-12-10). It no
longer fits that job well:

- **The outbox already solves what CDC was brought in for.** `docs/CDC.md` names dual writes as a
  reason for CDC. Since REL-OUTBOX-001 every service writes its events in the same transaction as its
  data, and every other cross-service message goes that way. Product sync is the only exception.
- **Consumers depend on Products' table layout.** `ProductCdcEvent` in both consumers maps physical
  column names and Debezium's base64 decimal encoding (`DebeziumNumericConverter`). Renaming a column
  in Products breaks both consumers with no compile-time error.
- **Infrastructure for very little data.** It takes all of this to copy two small tables to two
  services:
  - a Java container and a one-shot `cdc-topology` container;
  - a RabbitMQ definitions file and a connector config;
  - `wal_level=logical`, a replication slot, a publication and a replication role;
  - a `debezium_signal` table.

  The replication slot keeps write-ahead log on disk whenever Debezium is down.
- **It cannot be tested without a live connector.**

**The owner also wants the replacement to be generic** (2026-12-10). Syncing another object later must
not mean writing new Created, Updated and Deleted events, handlers and publishing code each time,
because that makes the code grow with every synced object.

## User & outcome

- **Shoppers and chat users:** no visible change. The cart and the chat keep current product data.
- **Admins:** product edits and stock changes still reach the cart and the chat within seconds. A
  "republish" action replaces Debezium's snapshot endpoint.
- **Developers:**
  - syncing a new object takes one data record, an interface on the source entity, a replica entity
    with a mapper, one registration line and migrations;
  - a first `dotnet run` on empty volumes fills every copy with no manual step;
  - two fewer containers;
  - sync covered by unit tests;
  - one messaging mechanism.

## Scope

### In
- **A generic sync framework in the shared projects:**
  - the `SyncEvent<TData>` contract;
  - an EF interceptor that bumps a per-row revision, turns deletes into soft deletes and publishes
    through the outbox in the same save;
  - a query filter for soft deletes;
  - a generic consumer handler that applies the revision rule and keeps tombstones;
  - a generic snapshot publisher, and a snapshot request from every consumer each time it starts
    consuming;
  - a source epoch in every event, so a recreated source database is picked up automatically.
- **Its first users:**
  - Products.API publishes products and catalog types;
  - ShoppingCart.API and ChatAgent.App consume them with ordinary queue subscriptions.
- **Soft deletes for synced entities**, so a snapshot also repairs a delete that a consumer missed
  (OQ-1, decided B).
- **ChatAgent:** a stock-only change no longer rewrites the product's vector search row.
- **Removal of Debezium and everything that exists only for it:**
  - containers, configs and the replication setup;
  - the stream consumer and the offset stores;
  - the CDC contracts and their tests;
  - the Debezium services in Docker Compose.
- **Clean upgrade of an existing dev environment:**
  - expand-only migrations, so older branches keep running on the shared dev volumes;
  - an idempotent step on every Products.API start drops the replication slot and the publications;
  - removing the old Debezium container is one documented command, run once before the first start.
- Docs and memory.

### Out
- The Postgres-backed integration-test harness (TEST-INT-001).
- Mango.Web, which reads Products.API over HTTP.
- Syncing any object other than products and catalog types. The framework makes later ones cheap,
  but each is its own ticket.
- Retrying a failed handler before dead-lettering. Queue consumers dead-letter on the first failure,
  as for every other event.
- Paging snapshots for large tables (design.md §4).
- The contract step, follow-up REFACTOR-CDC-002: drop `debezium_signal`, the consumers' LSN and timestamp
  columns and `cdc_stream_offsets`; remove the start-up slot cleanup and `wal_level=logical`. This ticket
  only expands the schema so older branches keep running on the shared dev volumes (design.md §9).
- More than one source service (design.md §4).
- Making the event exchanges durable (design.md §4).
- Deleting the leftover stream and exchange from existing RabbitMQ volumes automatically. This is a
  documented manual step.
- The backend performance fixes in PERF-API-001, done on another branch.

## Approaches

### How the copies are delivered (decided: A)
Common to all three: Products.API publishes its own events through the outbox, each event carries
full state and a revision, an admin action republishes, and Debezium is removed.

- **A. Ordinary events on queues (chosen).** Consumers subscribe with `AddSubscription`, like every
  other event. A consumer rebuilds its copy by requesting a snapshot.
- **B. The same events on the replayable stream.** This keeps replay, but also keeps the stream
  plumbing, `cdc-topology` and `definitions.json`. A snapshot is still needed past the 30-day
  retention.
- **C. Thin "changed" events, consumers fetch from Products.API.** Cart and chat updates would fail
  whenever Products.API is down.

### How generic the sync is (decided: A)
- **A. A generic framework that publishes automatically (chosen).** Entities implement
  `ISyncSource<TData>`, and an EF interceptor publishes on every save. Write slices contain no sync
  code, and no EF write path can forget to publish. Trade-off: publishing is implicit, and bulk
  `ExecuteUpdate` paths need one explicit call.
- **B. The same framework, with slices publishing explicitly.** This is visible, but costs one line
  per write path, and a forgotten path silently drops updates.
- **C. Schemaless: one event carrying the entity as JSON.** This needs the least code per object,
  but consumers would depend on the source entity's shape again, which is the coupling this ticket
  removes.

Also ruled out: Debezium's outbox event router (it would duplicate the outbox relay), and live HTTP
calls instead of copies (ChatAgent needs a local copy for vector search).

**Decisions:** both A, chosen by the owner on 2026-12-10.

## Design

The technical blueprint is in [design.md](design.md): the framework's contracts, source side,
snapshots and consumer side, its first users, removals, the upgrade path, tests, risks, the calls
made by the designer and what is left to the builder.

## Constraints & assumptions

- **Repo rules:** Vertical Slice Architecture, `DbContext` in handlers, no cross-slice calls, no
  repository layer. The framework is shared infrastructure in the existing shared projects; no new
  project.
- **Shared event contracts** live in `src/Shared/Mango.Events`. The generic event lives in
  `src/EventBus`.
- **The event bus publishes with `mandatory: true`.** When no queue is bound for an event yet, the
  outbox retries it. An event can still be missed by one consumer when another consumer's queue was
  already bound:
  - a consumer that has never started;
  - the rebinding window after a broker restart, because the exchanges are not durable.

  A dead-lettered update is also missed. The snapshot requested on every consumer start covers all
  three cases (design.md §4).
- **The catalog is small** (dozens of products), so a full snapshot is cheap.
- **EF InMemory cannot run `ExecuteUpdate`,** so `ReleaseProductStock` still has no unit test.
- **Upgrade:** an existing dev volume that ran Debezium must upgrade without manual SQL.
- **No user-facing behaviour change** except the admin snapshot route.

## Open questions

Every choice not made by the owner is recorded in design.md → Calls made in this design.

- [x] OQ-1: How should a consumer recover a product delete it missed, given that Products.API hard-deletes rows and a snapshot carries only products that still exist? — owner: Dang Phan

## Related
- Ticket: `.agent/tickets/REFACTOR-CDC-001/ticket.md`
- Current design: [docs/DATA_SYNC.md](../../docs/DATA_SYNC.md), [docs/EVENT_BUS.md](../../docs/EVENT_BUS.md)
- Outbox: `.agent/tickets/REL-OUTBOX-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
