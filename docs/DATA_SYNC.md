# Data sync through integration events

## Overview

A service that needs a read copy of another service's data (ShoppingCart and ChatAgent copy products,
ChatAgent copies catalog types) receives it as ordinary integration events. A generic framework in
`src/Shared/Mango.Infrastructure/Sync/` makes any EF entity syncable without a type-specific event,
handler or publishing code. It replaced Debezium change data capture (REFACTOR-CDC-001).

```mermaid
flowchart LR
    subgraph Source["Source service (Products.API)"]
        SAVE["SaveChanges"] --> INT["SyncInterceptor<br/>revision++, soft delete"]
        INT --> OB[("outbox_messages")]
    end
    OB -->|OutboxRelay| EX["catalog.events"]
    EX --> Q["consumer queue"]
    subgraph Consumer["Consumer service"]
        Q --> H["SyncEventHandler<br/>epoch + revision rule"]
        H --> M["ISyncMapper"] --> R[("replica table")]
    end
    REQ["SyncSnapshotRequester<br/>on every consuming start"] -->|SyncSnapshotRequestedEvent| SRC["snapshot handler"]
    SRC --> OB
```

The change and its event commit in one save (the outbox, see [EVENT_BUS.md](EVENT_BUS.md)), so nothing is
lost between the write and the publish.

## Syncing a new object

| Side | Per synced object |
|---|---|
| Contract (`Mango.Events`) | one data record implementing `ISyncData`, for example `ProductData` |
| Source service | the entity implements `ISyncSource<TData>`; a migration adds `revision` and `is_deleted` |
| Consumer service | a replica entity implementing `ISyncReplica<TKey>`, an `ISyncMapper`, one `AddSync<...>()` line, and a migration |
| A new consumer *service* (once per service) | add its exchange to the source's `AddSyncSource(...)` list |

Settings are the second synced object after products, and a small worked example of the checklist: Products.API's
`Setting` implements `ISyncSource<SettingData>`, `SettingData(Key, Value, ValueType)` (in
`src/Shared/Mango.Events/Settings/`) has `SyncKey => Key`, and ChatAgent.App holds the `StoreSetting` replica
(`store_settings`, text key) with `StoreSettingSyncMapper`. ChatAgent.App reads the `chat.enabled` row to decide
whether chat is on (see [CHAT_AGENT_RAG.md](CHAT_AGENT_RAG.md#the-chat-switch)).

Checklist:

1. **Data record** in `src/Shared/Mango.Events/<Area>/`: a record implementing `ISyncData` (`SyncKey` is the id as text).
   Consumers depend on this record, never on the source entity.
2. **Source entity**: implement `ISyncSource<TData>` (`Revision`, `IsDeleted`, `ToSyncData()`). Call
   `modelBuilder.ApplySyncSourceConfiguration()` in the context's `OnModelCreating` (once per context).
3. **Source migration**: add `revision bigint NOT NULL DEFAULT 0` and `is_deleted boolean NOT NULL DEFAULT false`.
4. **Replica entity** in the consumer: implement `ISyncReplica<TKey>` with `ValueGeneratedNever()` on the key.
   Add a migration for `source_epoch` and `source_revision`.
5. **Mapper**: implement `ISyncMapper<TData, TReplica>` (copy fields; side effects go here).
6. **Register** in `AddIntegrationEvents()`:

```csharp
builder.AddRabbitMQEventBus(ResourceNames.EventBus)
    .AddSync<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>(fromExchange: "catalog.events");
```

7. **Read filters** stay the consumer's choice (ChatAgent hides tombstones with a global filter; ShoppingCart does not).
8. **Tests**: a mapper test, and the consumer's `IntegrationEventsExtensionsTests`.

A new consumer service also adds its exchange to the source: `AddSyncSource<ProductDbContext>("carts.events", "chatagent.events", ...)`.

## Contracts

All in `Mango.Events` / `EventBus`:

```csharp
public record SyncEvent<TData>(Guid Epoch, long Revision, bool IsDeleted, TData Data) : IntegrationEvent
    where TData : class, ISyncData;

public interface ISyncData { string SyncKey { get; } }

public record SyncSnapshotRequestedEvent(string RequestedBy, IReadOnlyList<string> DataTypes) : IntegrationEvent;
```

- Every event carries the **full current state**, never a partial change, so applying the newest revision
  already includes every older change. A delete carries the last known data with `IsDeleted = true`.
- Generic events get distinct routing keys built from their type arguments, for example `SyncEvent.ProductData`.
- `ISyncSource<TData>`: `long Revision`, `bool IsDeleted`, `TData ToSyncData()`. The framework maintains the
  first two; never set them by hand.
- `ISyncReplica<TKey>` (`TKey : IParsable<TKey>`): `Id`, `Guid? SourceEpoch`, `long? SourceRevision`, `bool IsDeleted`.
- `ISyncMapper<TData, TReplica>.ApplyAsync(data, replica, isNew, ct)`. The handler has already set `IsDeleted`
  from the event, so a mapper can tell a tombstone (ChatAgent removes it from the vector index). It must not save;
  the handler saves once, and a throwing mapper saves nothing.
- `AddSync<TData, TReplica, TKey, TMapper, TDbContext>(fromExchange)` has five type parameters;
  `TReplica : new()`.

## Revision and epoch

**Revision.** One `bigint` per row, incremented by `SyncInterceptor` (registered between `PerformanceInterceptor`
and `OutboxInterceptor`):

- added: revision 1;
- modified with at least one changed property: revision + 1 (a `Modified` entry with no change publishes nothing);
- deleted: converted to a soft delete (`IsDeleted = true`, revision + 1), published as a tombstone.

Only changes to the root entity's own columns are seen: a change only inside an owned or complex property does
not bump the revision.

**Epoch.** Revisions restart at 0 if a source database is recreated. Each source database therefore holds one
`uuid` in the single-row `sync_epoch` table (`DEFAULT gen_random_uuid()`, created by migration). Every event carries it.

**Consumer rule** (`SyncEventHandler`), for each event:

1. Look the replica up with `IgnoreQueryFilters()`, so a tombstone is found too.
2. If the replica's `SourceEpoch` differs from the event's (or is null), apply whatever the revision and adopt the new epoch.
   Within the same epoch, apply only if `event.Revision > replica.SourceRevision` (or the replica has no revision).
   An equal revision is stale, so a redelivery or snapshot changes nothing.
3. Create the replica when missing, including for a delete (a tombstone), so a late older upsert cannot resurrect it.
4. Set `IsDeleted`, call the mapper, set epoch and revision, save once.

Handling is safe only while a consumer processes one message at a time (the RabbitMQ.Client default).

**Migration rule.** A migration that changes the data of a synced entity must also increment `revision` on every row it
changes. Otherwise a snapshot carries the same revision and consumers skip it. EF may also scaffold empty
`UpdateData` operations for `HasData`-seeded sync entities (invalid SQL); delete them by hand.

**Writes that bypass change tracking** (`ExecuteUpdateAsync`, raw SQL) are invisible to the interceptor. They must bump
`revision` in the same statement, read the row back (`AsNoTracking`) and call `ISyncOutbox.EnqueueCurrent`, then save
(Products' `ReleaseProductStock`). A retry loop that catches a conflict thrown by a later interceptor and saves again on
the same context must call `dbContext.DiscardPendingSyncEvents()` first (Products' `ReserveProductStock`). EF Core raises
`ThrowingConcurrencyException`, not `SaveChangesFailed`, on a concurrency conflict; the interceptor handles both, and
discards the outbox rows of a failed save.

## Soft deletes

`ApplySyncSourceConfiguration()` maps `revision` and `is_deleted`, and adds a **named** global query filter
`SyncSoftDelete` that hides deleted rows, so an entity keeps its own *named* filter beside it (an unnamed filter beside `SyncSoftDelete` fails at model build). Reads and `ExecuteUpdateAsync`
skip deleted rows with no change to the queries. A deleted product disappears from lists, by-id reads, stock levels and
reservations; there is no undelete. Snapshots read past the filter and send deleted rows as tombstones.

## Snapshots

Data seeded by `HasData` never produces an event, and a consumer can miss events (broker restart, dead letter). Snapshots
repair that.

- `ISyncSnapshotPublisher<TDbContext>` finds every root `ISyncSource<>` entity type in the EF model (no registry), reads
  each with `IgnoreQueryFilters()` and `AsNoTracking()`, enqueues one `SyncEvent` per row at its **current** revision
  (revisions are not incremented), saves once and returns the count.
- **Admin route.** `POST /api/products/snapshots`: no body, policy `AdminOnly`, 200 with `ResultModel<int>`
  (the number of events); 401 anonymous, 403 for a non-admin.
- **Automatic request.** Each consumer's `SyncSnapshotRequester` publishes a `SyncSnapshotRequestedEvent` every time it
  starts consuming (a process start or a broker reconnect), listing the data types it consumes. It retries with backoff
  from 1 s doubling to 30 s until it succeeds or the host stops. Start order is irrelevant. The source's handler snapshots
  the requested types it owns and ignores the rest.

## Failure handling

- A handler exception dead-letters that message, like every other event. The next consuming start, or an admin snapshot,
  repairs the copy.
- A failed save on the source commits neither the change nor its event.
- A request that finds no bound source queue (`UnroutableEventException`) or a lost connection is retried with backoff.
- An old-epoch message delayed in a queue past a database recreation applies once; the next snapshot corrects it.

## Limitations

- **One source service per consumer exchange.** A request is published to the consumer's own exchange, so with two
  sources the retry cannot guarantee both got it. Several sources would need per-source routing in the event bus.
- One source per data type. TPH-derived, owned and complex-property sources are not supported (the filter is applied only
  on root types).
- A snapshot sends one event per row: fine for menu-sized tables, not for large ones.

## Revisions went backwards (restored dump, or writes made by an older branch)

A restored database dump brings its old `sync_epoch` back, and an older branch writes rows without bumping revisions, so
consumers that already hold higher revisions skip the source's events as stale. A recreated, empty database gets a new
epoch automatically; a restored one does not. Give the source a new epoch by hand:

```sql
-- on productdb
UPDATE sync_epoch SET epoch = gen_random_uuid();
```

Then restart Products.API (the epoch is cached per process) and call `POST /api/products/snapshots`; consumers adopt the
new epoch and apply every row.

## Upgrading a dev machine

Dev databases and RabbitMQ volumes are shared by every worktree, so migrations only add; nothing an older branch maps is
dropped (REFACTOR-CDC-002 contracts it later).

1. Remove the old container, which Aspire no longer manages and which would recreate its slot:

```powershell
docker ps -aq --filter "name=debezium-" | ForEach-Object { docker rm -f $_ }   # nothing to do if none match
docker volume rm debezium-data   # optional
```

2. Optionally delete the `mango.cdc.stream` queue and `mango-cdc-exchange` exchange in the RabbitMQ management UI.
3. Start the AppHost. On every start, Products.API (`DebeziumCleanupService`, Npgsql only) drops the replication slot
   `mango_debezium_slot` and the publications `dbz_publication` and `debezium_publication`, logs what it dropped, and never
   blocks start-up. `wal_level=logical` stays in the AppHost until REFACTOR-CDC-002, because PostgreSQL will not start
   with an existing logical slot and a lower level.
4. Copies filled by Debezium keep their rows; the snapshot on the first consuming start aligns them.

After **switching back to an older branch**, call that branch's `POST /api/products/cdc-snapshots`: products soft-deleted
here look live to older code, and its Debezium restarts without a slot.

## How to run / test

```powershell
dotnet test tests/Mango.Infrastructure.Tests/Mango.Infrastructure.Tests.csproj
dotnet test MangoAspire.sln
pnpm --dir tests/e2e test -- product-sync.spec.ts   # needs the AppHost running
```

Manual checks: empty a consumer's product table and restart it (it refills); restart RabbitMQ while the services run
(each consumer sends a new request once it reconnects); trigger a snapshot:

```bash
curl -X POST "$GATEWAY/api/products/snapshots" -H "Authorization: Bearer $ADMIN_TOKEN"
```
