# Design: generic data sync through integration events

Companion to [spec.md](spec.md). This is the blueprint a builder plans from. Line references are to
`origin/master` at `4cb7b1c`.

The design has two layers:
- **A generic sync framework** (§1–§5). It is written once in the shared projects and makes any EF
  entity syncable without type-specific events, handlers or publishing code.
- **Its first two users** (§6–§7): products and catalog types, moving from Debezium to the framework.

What adding a new synced object costs once the framework exists (the owner's goal, 2026-12-10):

| Side | Per synced object |
|---|---|
| Contract (`Mango.Events`) | one data record, e.g. `ProductData` |
| Source service | the entity implements `ISyncSource<TData>` (two properties plus `ToSyncData()`), and a migration adds `revision` and `is_deleted` |
| Consumer service | a replica entity implementing `ISyncReplica<TKey>`, a mapper, one `AddSync<…>()` line, and a migration |
| A new consumer *service* (once per service, not per object) | its exchange is added to the source's `AddSyncSource(...)` list (§4) |

No new event type, integration handler, slice code or snapshot code.

**Limitation: one source service per consumer exchange.** This ticket has exactly one source
(Products.API). §4 explains why several sources would need per-source routing in the event bus.

## 1. Contracts

**Generic event**, in `src/EventBus/Events/` next to `IntegrationEvent`:

```csharp
public record SyncEvent<TData>(Guid Epoch, long Revision, bool IsDeleted, TData Data) : IntegrationEvent
    where TData : class, ISyncData;

public interface ISyncData { string SyncKey { get; } }   // the entity id as text, used in logs and lookups
```

**Snapshot request**, also generic:

```csharp
// Sent by a consumer on start-up. DataTypes are the sync names it consumes from the source.
public record SyncSnapshotRequestedEvent(string RequestedBy, IReadOnlyList<string> DataTypes) : IntegrationEvent;
```

**Per-object data records** live in `src/Shared/Mango.Events/<Area>/`. The first two:

```csharp
public record ProductData(Guid Id, string Name, decimal Price, string Description, string CategoryName,
    string ImageUrl, int? CatalogTypeId, int AvailableStock) : ISyncData { public string SyncKey => Id.ToString(); }

public record CatalogTypeData(int Id, string Type) : ISyncData { public string SyncKey => Id.ToString(); }
```

**Every event carries the full current state, never a partial change.** Consumers order messages by
one revision number per row. With partial events that loses data: if revision 5 renames a product
and revision 6 changes only its stock, and 6 arrives first, the consumer stores revision 6 and then
skips 5 as stale, so the rename is lost. With full state, applying 6 already includes the rename.

A delete event carries the last known data with `IsDeleted = true`.

**The source epoch.** Revisions count per row inside one source database, so they restart at 0 when
that database is recreated or restored on its own. Seed rows then come back with the same ids at
revision 0, and consumers that kept their copies would skip them. That really happens on this dev
volume: single databases have been recreated by hand (`paymentdb`, `stack.md`).

So every source database holds one **epoch**, a random `uuid` generated *by the database* when the
framework's migration creates the single-row table `sync_epoch` (`DEFAULT gen_random_uuid()`). A
recreated (empty) database gets a new one; a restored dump brings its old epoch back, so it needs a manual reset (`docs/DATA_SYNC.md`, "Revisions went backwards"). Every event carries it, and the consumer rule (§5) treats a new
epoch as "start again".

**The data record is the contract, not the entity.** Consumers never depend on the source's entity or
table shape, which is the coupling this ticket removes. That is why the schemaless option (a JSON
copy of the entity) was rejected.

## 2. Event-bus changes

- **Routing keys for generic events.** `EventRoutingKey.For`
  (`src/EventBus.RabbitMQ/EventRoutingKey.cs`) returns `eventType.Name`. For every closed generic
  type that would be ``SyncEvent`1``, so all synced objects would share one key. Give closed generic
  types a key built from their type arguments, for example `SyncEvent.ProductData` (the builder picks
  the exact format, which must be stable). Add a test that `ProductData` and `CatalogTypeData` get
  different keys, and that non-generic events keep their current key.
- **The outbox stores closed generic types.** `OutboxMessage` records
  `"{FullName}, {AssemblyName}"` and rebuilds it with `Type.GetType`
  (`src/Shared/Mango.Infrastructure/Outbox/OutboxMessage.cs:93,125`). A closed generic's `FullName`
  embeds its arguments' assembly-qualified names, so this should round-trip. The builder confirms it
  with a test, and checks that the `event_type` column is long enough.
- **Subscriptions.** `AddSync` (§5) registers `SyncEvent<TData>` like any other subscription. The
  dispatcher resolves one keyed handler per event type (`GetRequiredKeyedService`,
  `RabbitMQEventBus.cs:663`). Fix the misleading comment at
  `RabbitMqDependencyInjectionExtensions.cs:73-75`, which says all handlers run.
- **Remove the stream support:** `AddStreamSubscription`, `RabbitMqStreamConsumer`,
  `StreamSubscriptionInfo`, the stream options and their validation, `ICdcOffsetStore`, and their
  tests. Nothing uses them after this change. Precedent: REFACTOR-VSA-001 deleted the unused Service
  Bus implementation.
- **Merge note:** PERF-API-001 (pushed, in review) edits `RabbitMQEventBus.cs` (prefetch, routing
  map) and `EventBusOptions`. Whichever merges second resolves the conflict.

## 3. Source side (`src/Shared/Mango.Infrastructure/Sync/`)

### `ISyncSource<TData>`

```csharp
public interface ISyncSource<TData> where TData : class, ISyncData
{
    long Revision { get; set; }   // incremented by the framework, never by hand
    bool IsDeleted { get; set; }  // soft delete, set by the framework on Remove()
    TData ToSyncData();
}
```

### The sync interceptor

An EF `SaveChangesInterceptor`, the same pattern as `OutboxInterceptor`. When a save starts, for each
tracked entry whose entity implements `ISyncSource<TData>`:

1. **Deleted** → converted to a soft delete: the state becomes `Modified` and `IsDeleted = true`.
2. **Added** → `Revision = 1`.
3. **Modified with at least one changed property** → `Revision++`. A `Modified` entry with no real
   change publishes nothing.
4. For each entry from steps 1–3, a `SyncEvent<TData>(Epoch, Revision, IsDeleted, entity.ToSyncData())`
   is added to the same context's outbox, so the change and its event commit in one save. The epoch
   is read once per process from `sync_epoch` and cached.

Constraints the builder must handle:
- **Detect changes before reading entry states.** `ChangeTracker.DetectChanges()` must run first,
  and the revision bumps and outbox rows the interceptor adds must be part of the same save.
- **Write the outbox row exactly as `DbContextOutbox.Enqueue` does**, so the relay, the trace
  context (BUG-TRACE-001) and the signal behave identically. Reuse that code rather than copying it.
- **`xmin` stays the concurrency token.** On `DbUpdateConcurrencyException` nothing commits, the
  event included.
- **A failed save must discard the outbox entries the interceptor added for it.** The interceptor
  remembers which outbox entries it added in that save, and on failure detaches them
  (`SaveChangesFailed` / `SaveChangesFailedAsync`, the same hooks `OutboxInterceptor` uses).
  Otherwise they stay tracked as `Added`, and the next save on the same context commits them.
  - That next save would be `ReserveProductStock`'s retry, which would publish twice, or its
    give-up path `FailAsync`, which would publish events for a failed reservation.
  - The builder confirms EF raises the failure hook for each failure path that matters: a real
    `DbUpdateConcurrencyException` from the database, and an exception from a later interceptor's
    `SavingChanges`. The existing test double `ConflictingWriteInterceptor`
    (`tests/Services/Products.API.Tests/Data/ConflictingWriteInterceptor.cs`) throws from
    `SavingChangesAsync`.
  - If one path doesn't raise the hook, `ReserveProductStock`'s conflict handling also discards the
    pending sync entries explicitly, through a framework helper.
  - Either way, a unit test proves that a retried reservation publishes once per product and a
    failed one publishes nothing.
- **Event ids are new GUIDs.** A replayed command runs once anyway thanks to `IdentifiedBehavior`.

**Paths that bypass change tracking** (`ExecuteUpdateAsync`, raw SQL) are not seen by the
interceptor. They must bump `revision` in the same statement and then call one explicit helper,
for example `ISyncOutbox.EnqueueCurrentAsync(entity)` after reading the row back. Today the only such
path is `ReleaseProductStock` (§6).

### Soft deletes and the query filter

`modelBuilder.ApplySyncSourceConfiguration()`, called from each source `DbContext` like
`ApplyOutboxConfiguration()`, maps the `sync_epoch` table (one row, `epoch uuid NOT NULL DEFAULT
gen_random_uuid()`, inserted by the migration) and does three things for every entity type
implementing `ISyncSource<>`:
- maps `revision bigint NOT NULL DEFAULT 0` and `is_deleted boolean NOT NULL DEFAULT false`;
- adds a global query filter that hides deleted rows. EF Core 10 supports named filters, so an
  entity can keep its own filter beside this one;
- registers the type for snapshots.

Every existing read, and `ExecuteUpdateAsync`, then skips deleted rows without changing those
queries. Only snapshots read past the filter.

### Registration

`services.AddSyncSource<TDbContext>()`: the interceptor, the snapshot publisher (§4), and the
handler for snapshot requests.

### Rule for future migrations

A migration that changes the data of a synced entity must also increment `revision` on every row it
changes. Otherwise a snapshot carries the same revision and consumers skip it. Record this rule in
the docs and in memory.

**Why not reuse `xmin`:** it is a transaction id, not a per-row counter, and it cannot be compared
reliably across vacuum freeze and transaction-id wraparound. **Why not a database trigger:** the value
must be known before the save, to write it into the outbox row in the same save.

## 4. Snapshots

- **Generic snapshot publisher** (Mango.Infrastructure). For each registered sync type of a
  `DbContext`, or a subset named by sync name, it reads every row with `IgnoreQueryFilters()` and
  `AsNoTracking()` and enqueues a `SyncEvent<TData>` at the current revision. Deleted rows go out as
  tombstones. Revisions are not incremented. It saves once and returns the number of events.
- **Admin endpoint**, per source service, through a thin slice that calls the publisher. For
  Products.API: `POST /api/products/snapshots`, policy `AdminOnly`, no body, returns 200 with
  `ResultModel<int>`. It replaces `POST /api/products/cdc-snapshots` (`Routes/CdcEndpoints.cs`,
  `Features/Cdc/RequestIncrementalSnapshot.cs`), which is deleted.
- **Automatic request each time a consumer starts consuming.** That covers both a process start and
  a reconnect after a broker restart. A broker restart doesn't restart the services: the client
  reconnects in place and `StartConsumingAsync` runs only once (`RabbitMQEventBus.cs:285-338`). The
  signal already exists: `IEventBusConsumerStatus.ConsumingSince` resets when the channel shuts down
  and starts a new period when consuming resumes (`RabbitMQEventBus.cs:254-283, 400-404`).
  - Each consumer service runs one hosted service. Every time a new consuming period starts (its
    queues are bound), it publishes one `SyncSnapshotRequestedEvent` listing the data types it
    consumes.
  - It uses `IEventBus.PublishAsync`, because it runs in a hosted service rather than a handler and
    pairs with no database write.
  - On failure it retries with backoff until it succeeds or the host stops. A failure is an
    `UnroutableEventException` because the source has not bound its queue yet, or a lost connection.
- **The source subscribes to the requests** from each consumer's exchange (`AddSyncSource` takes the
  exchange names; Products.API takes `carts.events` and `chatagent.events`). Its handler snapshots the
  requested types it owns and ignores the rest.

**Why every start, not only when the copy is empty.** Three gaps:

- **New or wiped copies.** Data seeded by `HasData` migrations never produces an event, so a new or
  wiped copy has nothing to rebuild from.
- **Broker restarts.** The event exchanges are not durable: `ExchangeDeclareAsync` is called without
  `durable: true` (`RabbitMQEventBus.cs:157` and `:429`). A broker restart deletes the exchanges'
  bindings, and services rebind one by one as they reconnect. Events published in between reach
  only the consumers already bound, and `mandatory` does not trip because one queue took them.
- **Dead-lettered updates.** A copy that already holds data would never notice what it missed.

A snapshot on every start repairs all three at the next restart, including missed deletes, because
deleted rows are kept as tombstones. It costs one event per row. Making the exchanges durable was
rejected: redeclaring an existing exchange with a different `durable` flag fails with
`406 PRECONDITION_FAILED` on existing broker volumes.

Constraints the builder must handle:
- **The request must go out only after the consumer's own queues are bound**, or the reply can miss
  them. `ConsumingSince` is the intended signal; the builder confirms it is set only after the
  bindings exist.
- **One source only (limitation).** `IEventBus.PublishAsync` publishes only to the service's own
  exchange, under a routing key derived from the type (`RabbitMQEventBus.cs:48, 157-166`). So a
  request lands on the consumer's exchange, and every source bound there receives it. `mandatory`
  is satisfied as soon as any one source is bound.
  - With a second source, the retry no longer guarantees that every source got the request.
  - Each source must also list every consumer's exchange in `AddSyncSource(...)`.
  - Supporting several sources needs per-source routing, which is an event-bus API change, so it is
    left out and documented in `docs/DATA_SYNC.md`.
- **The request handler runs once per message**, whichever exchange it came from (one keyed handler,
  §2). Add a regression test.
- **The AppHost gets no new `WaitFor`.** The retry makes start order irrelevant.
- **Size.** A snapshot is fine for menu-sized tables. For a large table, the publisher would need to
  page and save in batches. That is noted, not built.

## 5. Consumer side (`src/Shared/Mango.Infrastructure/Sync/`)

```csharp
public interface ISyncReplica<TKey> where TKey : IParsable<TKey>
{
    TKey Id { get; set; }                // keys must be ValueGeneratedNever()
    Guid? SourceEpoch { get; set; }      // null: filled before epochs existed
    long? SourceRevision { get; set; }   // null: filled before revisions existed, so the next event applies
    bool IsDeleted { get; set; }
}

public interface ISyncMapper<TData, TReplica>
    where TData : class, ISyncData
{
    // Copy the data's fields onto the replica. isNew is true for a row the consumer did not hold.
    // Side effects such as ChatAgent's vector indexing go here; the framework saves afterwards.
    Task ApplyAsync(TData data, TReplica replica, bool isNew, CancellationToken cancellationToken);
}
```

**Registration.** One line per synced object, in the service's `AddIntegrationEvents()`:

```csharp
builder.AddRabbitMQEventBus(ResourceNames.EventBus)
    .AddSync<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>(fromExchange: "catalog.events");
```

This registers the generic handler for `SyncEvent<ProductData>` and adds the type to the start-up
snapshot request (§4).

**The generic handler.** For each `SyncEvent<TData>` it:
1. Finds the replica by key with `IgnoreQueryFilters()`, so a tombstone is found too.
2. **Ordering rule:**
   - If the replica's `SourceEpoch` differs from the event's, or is null, the event applies whatever
     its revision, and the replica adopts the new epoch. The source was recreated, so its revisions
     started again.
   - Within the same epoch, the event applies only if `event.Revision > replica.SourceRevision`, or
     the replica has no revision yet. An equal revision is stale, so a redelivery or a snapshot
     changes nothing.
   - Known edge: an old-epoch message delayed in a queue that arrives after the new epoch was adopted
     applies once, because the epoch differs. The next snapshot (the next consuming start, or an
     admin call) corrects it. A database recreated while messages are still queued is rare enough to
     accept this.
3. Creates the replica if it is missing, **including for a delete**. A tombstone is created from the
   delete's full state. Outbox retries can deliver an older upsert after a delete, and without the
   tombstone it would bring the row back.
4. Sets `IsDeleted` from the event, calls the mapper (so a mapper can tell a tombstone), then sets
   `SourceEpoch` and `SourceRevision` and saves once. A throwing mapper saves nothing.

**Constraints:**
- **One message at a time.** The read → check → write rule is safe only while each consumer handles
  one message at a time, which is RabbitMQ.Client's default dispatch concurrency. PERF-API-001's
  prefetch keeps dispatch serial. Raising the concurrency later would need a conditional
  `UPDATE … WHERE source_revision < @r`.
- **Read filters stay each consumer's choice.** ChatAgent keeps its global query filter on
  tombstones. ShoppingCart deliberately has none, because a cart keeps showing a product it already
  holds; `UpsertCart` refuses tombstoned products.
- **Placement:** the framework lives in the existing shared projects. If `AddSync` needs EF types
  that `EventBus.RabbitMQ` must not reference, the extension lives in Mango.Infrastructure. No new
  project.

> **Changed during implementation (§5).** `AddSync` has five type parameters,
> `<TData, TReplica, TKey, TMapper, TDbContext>`, with `TKey : IParsable<TKey>` and `TReplica : new()`
> (the handler creates replicas and sets their `Id`). `IsDeleted` is set from the event *before* the
> mapper runs, not after, because ChatAgent's mapper removes a tombstone from the vector index.
> Replica keys must be `ValueGeneratedNever()`. The acceptance criteria are unchanged.

## 6. First user: Products.API (source)

- **`Product`** and **`CatalogType`** implement `ISyncSource<ProductData>` / `ISyncSource<CatalogTypeData>`.
  `ProductDbContext` calls `ApplySyncSourceConfiguration()`, and `AddSyncSource<ProductDbContext>("carts.events",
  "chatagent.events")` is registered.
- **No slice changes for create, update or delete.** `CreateProduct`, `UpdateProduct` and
  `DeleteProduct` stay as they are: the interceptor bumps the revision and publishes, and turns
  `DeleteProduct`'s `Remove()` into a soft delete.
- **`ReserveProductStock`** needs no sync code of its own. Its stock save is a tracked change, so
  each reserved product publishes once per successful attempt.
  - The failed-save discard (§3) is what keeps a retried attempt from publishing twice, and keeps
    `FailAsync` from committing a failed attempt's events.
  - Its comment at `ReserveProductStock.cs:123-126` ("before any event is enqueued: a conflicting
    attempt then has no outbox row to undo") stops being true and must be rewritten to describe this.
- **`ReleaseProductStock`** adds `revision + 1` to its `ExecuteUpdateAsync`, reads the product back
  inside the same transaction (`AsNoTracking`; the row lock taken by the update keeps it stable),
  calls the explicit helper (§3), and saves once.
  - **A soft-deleted product** is filtered out of the `ExecuteUpdateAsync` too, so it updates 0 rows
    and is logged as "Products not found for release" (`ReleaseProductStock.cs:53-60, 67-70`): its
    stock isn't given back and nothing is published. That is the same as a hard-deleted product
    today.
- **Soft deletes, visible effects (OQ-1, decided B):**
  - a deleted product disappears from the product list, product by id, stock levels and the
    low-stock view;
  - a reservation treats it as not found, and updating or deleting it again answers "Product not
    found";
  - the builder confirms each of the roughly eight `Products` queries goes through the filter,
    including `FindAsync`;
  - there is no unique index on product name, so creating a new product with the same name isn't
    blocked;
  - there is no undelete.
- **Catalog types** have no write endpoint. They change only through `HasData` migrations, so in
  practice they are published only by snapshots.
- **The admin snapshot route** is described in §4.

## 7. First consumers: ShoppingCart.API and ChatAgent.App

### ShoppingCart.API
- `Product` implements `ISyncReplica<Guid>`, adding `SourceEpoch` and `SourceRevision`. A
  `ProductSyncMapper` copies the fields; the cart keeps no stock.
- Wiring: `.AddSync<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>("catalog.events")`.
- Delete `Cdc/`, `IntegrationHandlers/ProductCdcEventHandler.cs`, `CdcOffsetStore`, the
  `ICdcOffsetStore` registration and any `EventBus:Stream` settings.
- **Expand only (§9).** The migration adds `source_epoch` and `source_revision`. `SourceLsn`,
  `SourceTimestamp` and the `CdcStreamOffset` entity and table stay mapped but unused, marked
  `[Obsolete]` with a pointer to the follow-up, so the shared dev database keeps working for
  `master`-based branches. The follow-up drops them.

### ChatAgent.App
- `Product` implements `ISyncReplica<Guid>`, and `ProductCategory` implements `ISyncReplica<int>`.
- Their mappers keep today's work:
  - `ProductSyncMapper` builds the searchable text and calls `VectorIndexer.UpsertAsync`;
  - `CatalogTypeSyncMapper` does what `CatalogTypeCdcEventHandler` does.
- **`VectorIndexer.UpsertAsync`** (`src/Services/ChatAgent.App/Services/VectorIndexer.cs:53-57`)
  returns without touching the row when both the content and the metadata are unchanged. A stock-only
  change then no longer rewrites `vector_documents`. Stock is not in the indexed text or the metadata
  (`IntegrationHandlers/ProductCdcEventHandler.cs:117-128`).
- Delete `Cdc/` (including `DebeziumNumericConverter` and `CdcIntegrationEvent`), both CDC handlers,
  the offset-store registration and the stream settings. Update the AppHost comment above
  `agentApp`.
- **Expand only (§9),** as in ShoppingCart: add `source_epoch` and `source_revision` to both
  replicas. The LSN and timestamp columns and the `CdcStreamOffset` table stay mapped but unused
  (`[Obsolete]`) until the follow-up.

## 8. Infrastructure removal

- **AppHost:**
  - remove the `debezium` and `cdc-topology` containers;
  - delete `init-configs/products/application.properties`, `init-configs/rabbitmq/definitions.json`
    and `init-scripts/productdb/init-debezium.sql`;
  - remove the `init-scripts/productdb` bind mount from Postgres.
- **Keep `wal_level=logical` in this ticket.** PostgreSQL refuses to start while a logical
  replication slot exists and `wal_level` is below `logical` (`FATAL: logical replication slot …
  exists, but wal_level < logical`, raised when slots are restored at start-up; confirm on the `pg18`
  image).
  - If this change removed the setting, a volume that has not yet run the cleanup migration (§9) could
    never start.
  - A follow-up ticket removes the setting once the slot is gone everywhere.
- **Docker Compose:** remove the `cdc-topology` and `debezium` services from `docker-compose.yml`,
  and the mounts of the deleted files from `docker-compose.override.yml`. Fix nothing else there: its
  Postgres is `pg16` without `wal_level=logical`, so CDC probably never worked in Compose.

## 9. Upgrading an existing dev environment: expand now, contract later

Every worktree shares the Postgres and RabbitMQ volumes (`mango-postgres-data`,
`mango-rabbitmq-data`), and `master`-based branches keep running on them while this one is in
review. So this ticket only **expands** the schema. Nothing an older branch maps is dropped, and a
revert leaves a database that older code still runs on. A follow-up ticket (REFACTOR-CDC-002)
**contracts** it once this branch is merged and no older branch needs Debezium.

**This ticket:**

1. **Before the first run, remove the old `debezium` container** (one documented `docker rm -f`).
   - Its lifetime is persistent, so once it leaves the AppHost model Aspire stops managing it and it
     keeps running.
   - Its connector logs in as the superuser and auto-creates its publication, so it would recreate
     the slot and the publication.
   - The docs also list deleting the `debezium-data` volume, and optionally the `mango.cdc.stream`
     queue and the `mango-cdc-exchange` exchange.
2. **Migrations only add things:**
   - Products.API: `revision`, `is_deleted` and `sync_epoch`;
   - the consumers: `source_epoch` and `source_revision`.

   `debezium_signal`, the consumers' LSN and timestamp columns, and `cdc_stream_offsets` stay.
3. **The slot and publication cleanup runs on every Products.API start**, after migrations, rather
   than once as a migration. An older branch's Debezium may have recreated them since the last run,
   and a one-time migration would never drop them again.
   - It is idempotent: it drops the publications `dbz_publication` (Debezium's default, since
     `application.properties` sets no name) and `debezium_publication` (from the init script), both
     `IF EXISTS`.
   - It drops the slot `mango_debezium_slot` if it exists, first terminating any connection that
     holds it (`pg_terminate_backend` on the slot's `active_pid`).
   - It logs what it dropped. Without it, Postgres keeps write-ahead log for an abandoned slot for
     ever.
4. **Copies already filled by Debezium** keep their rows, with no epoch or revision. The snapshot
   requested on the first consuming start aligns them, with no manual step.

**Known effect of switching back to an older branch:**
- Products soft-deleted by this branch look live to older code, which has no filter.
- The older branch's Debezium starts with no slot, so its copies can miss changes made in between.

Both are dev-environment only. The docs say to call the old `POST /api/products/cdc-snapshots` after
switching back.

**The follow-up (REFACTOR-CDC-002), not this ticket:**
- drop `debezium_signal`, the consumers' LSN and timestamp columns and `cdc_stream_offsets`, with
  their `[Obsolete]` mappings;
- remove the start-up cleanup step;
- remove `wal_level=logical`, after checking that `pg_replication_slots` is empty;
- decide whether to drop the roles the init script created (`debezium_user` and `replication_group`,
  the latter granted to `postgres`).

## 10. Tests

- **Framework** (`tests/Mango.Infrastructure.Tests`, EF InMemory). A test-only synced entity and
  replica prove the framework is generic, with no product types involved:
  - **Interceptor:** an add publishes revision 1; a change bumps the revision and publishes; a
    `Modified` entry with no real change publishes nothing; `Remove()` becomes a soft delete and
    publishes a tombstone; a failed save commits neither the change nor the event.
  - **Query filter:** a deleted row is hidden; `IgnoreQueryFilters()` sees it.
  - **Snapshot publisher:** one event per row at the current revision, tombstones included, revisions
    unchanged.
  - **Failed save:** a save that fails after the interceptor ran commits nothing, and the outbox
    entries it added are gone from the change tracker, so the next save on the same context doesn't
    publish them.
  - **Consumer handler:**
    - a lower or equal revision is skipped, a higher one is applied, and a replica with no revision
      applies the event;
    - an event from a different epoch applies whatever its revision, and the replica adopts the new
      epoch;
    - a delete tombstones the row, including a delete for an unknown row, and a later non-deleted
      event clears the tombstone;
    - the mapper is called with the right `isNew`.
  - **Start-up request:** one request each time a consuming period starts, after the queues are
    bound, including after a simulated reconnect; retried on `UnroutableEventException`.
  - **Epoch:** the migration creates `sync_epoch` with one generated value, and every event carries
    it.
- **EventBus:**
  - generic routing keys are distinct and stable, and non-generic keys are unchanged;
  - a closed `SyncEvent<T>` round-trips through `OutboxMessage`;
  - the snapshot-request handler runs once when subscribed from two exchanges.
- **Products.API:**
  - create, update and delete publish through the interceptor with no slice code;
  - Reserve publishes once per product with the final values after a retry, and nothing when it fails.
    It is tested with the existing `ConflictingWriteInterceptor` and with a real concurrency-token
    conflict, if InMemory supports one;
  - a release for a soft-deleted product updates nothing and publishes nothing;
  - soft delete hides the product from the list, by id, stock levels and reservations; updating or
    deleting it again answers "not found";
  - the snapshot route's authorization (`RouteAuthorizationTests`).
  - `ReleaseProductStock` can't run on InMemory (`ExecuteUpdate`). Cover it with e2e and a manual
    check, and add it to TEST-INT-001's follow-ups.
- **Consumers:**
  - each mapper copies the right fields;
  - ChatAgent's product mapper indexes;
  - `VectorIndexer` leaves the row untouched when nothing changed;
  - `IntegrationEventsExtensionsTests` updated.
  - Most of these tests don't exist yet: ShoppingCart's handler, ChatAgent's catalog-type handler and
    `VectorIndexer` have none today.
- **e2e:** a new `tests/e2e/tests/product-sync.spec.ts`:
  - an admin changes the price of a product a shopper has in their cart, and the cart shows the new
    price within 15 s;
  - the snapshot route answers 200 for an admin, 403 for a customer and 401 when anonymous;
  - then the whole suite passes. The lead runs e2e, one branch at a time.
- **Manual:**
  - empty a consumer's product table and restart it: the copy refills;
  - repair of a missed delete: set a deleted product back to live in one consumer, with a lower
    revision, and restart it: the row is a tombstone again;
  - upgrade of a volume that ran Debezium: after a Products.API start, `pg_replication_slots` is
    empty and both publications are gone;
  - recreated source: drop and recreate productdb, keep the consumers' databases, and restart. The
    consumers adopt the new epoch and their copies match the reseeded catalog;
  - broker restart: restart the RabbitMQ container while the services keep running. Each consumer
    sends a new snapshot request once it reconnects;
  - a failed checkout releases stock, and the copies follow.

## 11. Docs and memory

**Docs:**
- Replace `docs/CDC.md` with `docs/DATA_SYNC.md`, covering:
  - how to sync a new object: a short checklist built on the table at the top;
  - the contracts, the revision rule and the migration rule;
  - soft deletes;
  - snapshots and the start-up request;
  - failure handling;
  - upgrade steps.
- Update the docs that mention CDC or Debezium: `docs/ARCHITECTURE.md`,
  `docs/architecture/overview.md`, `docs/api/endpoints.md`, `docs/CHAT_AGENT_RAG.md`,
  `docs/EVENT_BUS.md`, `docs/infrastructure/database-schema.md`, `docs/OBSERVABILITY.md` and
  `README.md`.

**Memory:** `.agent/memory/architecture.md` (the framework is shared infrastructure), `stack.md`
(drop Debezium), and a domain note on data sync covering the revision and migration rules, the
interceptor's blind spot for `ExecuteUpdate` and the start-up request.

## 12. Risks

- **The interceptor is implicit.** A save publishes without a visible line of code. Mitigations: the
  docs checklist, the interceptor's tests, and one place to read the rule (`ISyncSource`).
- **`ExecuteUpdate` and raw SQL bypass the interceptor.** A new bulk path that forgets the explicit
  helper publishes nothing, and its rows' revisions don't move. Mitigation: the docs rule and the
  memory note. The next consumer start does not repair it, because the revision is unchanged. Only a
  revision bump plus a snapshot does.
- **A handler failure dead-letters the update.** Queue consumers dead-letter on the first failure,
  where the stream consumer retried in process. The next consumer start, or an admin snapshot,
  repairs it. This matches every other event in the system.
- **A data migration without a revision bump is skipped.** Mitigation: the documented rule (§3).
- **Event volume:** one event per product on every reservation and release. That is the same as CDC
  publishes today.
- **Merge conflicts** with PERF-API-001 in `RabbitMQEventBus.cs`, `EventBusOptions` and the services'
  `appsettings.json`.
- **Shared dev volumes.** This branch runs on the same Postgres and RabbitMQ volumes as older
  branches. Expand-only migrations keep older code working (§9). What remains:
  - products soft-deleted here look live to older code;
  - an older branch's Debezium restarts without its slot.

  Both affect the dev environment only and are documented.
- **An old-epoch message after a database recreation** applies once and is corrected by the next
  snapshot (§5).
- **One source per consumer exchange** (§4). A second source service needs an event-bus change first.

## 13. Calls made in this design

These were made by the designer, not the owner, and can be overruled.

- **Full-state events with one revision per row** (§1).
- **A generic `SyncEvent<TData>` with typed data records**, not a schemaless JSON event (§1).
- **An application-maintained `revision` column bumped by the interceptor** (§3), instead of `xmin`
  or a trigger.
- **The interceptor turns `Remove()` into a soft delete for every synced entity** (§3). This
  generalises OQ-1's decision to all sources.
- **A snapshot request each time a consumer starts consuming**, including after a broker reconnect
  (§4).
- **A source epoch in every event** (§1, §5), so a recreated source database is picked up without a
  manual step.
- **Discard a failed save's sync outbox entries** (§3).
- **Expand now, contract later** (§9). This ticket only adds columns and tables, and cleans up the
  slot and publications on every Products.API start. REFACTOR-CDC-002 drops the old columns, the
  tables and `wal_level=logical`. Removing the old container is one documented command.
- **One source service only**, documented as a limitation (§4).
- **A delete for an unknown row writes a tombstone** (§5).
- **Remove the stream support from EventBus.RabbitMQ** (§2).
- **Fold the `VectorIndexer` fix into this ticket** (§7).
- **Docker Compose in scope**, limited to removing the Debezium services and mounts (§8).
- **The snapshot route** `POST /api/products/snapshots`, returning 200 with a count.

Decided by the owner:
- replace Debezium;
- approach A (queues);
- soft deletes (OQ-1 = B);
- a generic framework that publishes automatically (approach A for the framework).

## 14. Left to the builder

- Exact type, file and method names, apart from the contracts in §1 and §3 and the route.
- The routing-key format for generic events (§2).
- Confirming that `ConsumingSince` is set only after the bindings exist (§4).
- How the failed-save discard hooks into EF, and whether `ReserveProductStock` also needs the
  explicit helper (§3).
- Where `AddSync` lives (§5).
- The SQL of the start-up cleanup step (§9).
- Log messages and levels.
- The order of commits. Suggested order:
  1. contracts and event-bus changes;
  2. the framework with its test-only entity;
  3. Products.API;
  4. consumers;
  5. removals;
  6. docs.
