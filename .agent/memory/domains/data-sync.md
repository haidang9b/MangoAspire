# Data sync (outbox-based replication between services)

Replaced Debezium CDC in REFACTOR-CDC-001. Docs: `docs/DATA_SYNC.md`; design: `specs/data-sync-events/design.md`.
Code: `src/Shared/Mango.Infrastructure/Sync/`. Users: Products.API (source), ShoppingCart.API and ChatAgent.App (replicas).

## Invariants

- Source entity implements `ISyncSource<TData>`; `SyncInterceptor` (registered between `PerformanceInterceptor` and
  `OutboxInterceptor`) bumps `revision`, turns `Remove()` into a soft delete and enqueues a full-state
  `SyncEvent<TData>(Epoch, Revision, IsDeleted, Data)` in the same save. Never set `Revision`/`IsDeleted` by hand.
- Consumer: `AddSync<TData, TReplica, TKey, TMapper, TDbContext>(fromExchange)` (five type params). The handler sets
  `IsDeleted` from the event BEFORE calling the mapper, then epoch and revision, then saves once. Replica keys must be
  `ValueGeneratedNever()`. Replica lookups use `IgnoreQueryFilters()`.
- Ordering: different/null epoch applies and is adopted; same epoch applies only if `Revision` is strictly higher.
- Epoch = one `uuid` in `sync_epoch` per source DB (a recreated DB gets a new one; a restored dump keeps its old one, so reset it by hand: see docs/DATA_SYNC.md "Revisions went backwards").
- The sync-type registry is the EF model: the snapshot publisher enumerates root `ISyncSource<>` entity types.
- Every consuming start (process start or broker reconnect) sends `SyncSnapshotRequestedEvent`
  (`SyncSnapshotRequester`, backoff 1 s doubling to 30 s). Admin `POST /api/products/snapshots` does the same on demand.

- Settings are the second synced object (`Setting` -> `SettingData` -> ChatAgent `store_settings`); see `domains/chat-agent.md`.

## Gotchas

- **Migration rule:** a migration that changes synced data must bump `revision` on the rows it changes, or snapshots are skipped.
- **`ExecuteUpdate`/raw SQL bypass the interceptor:** bump `revision` in the statement, read the row back, call
  `ISyncOutbox`'s `EnqueueCurrent` (Products' `ReleaseProductStock`).
- **Retry loops** that catch a conflict thrown by a later interceptor and save again on the same context must call
  `dbContext.DiscardPendingSyncEvents()` (Products' `ReserveProductStock`).
- EF Core raises `ThrowingConcurrencyException`, not `SaveChangesFailed`, on a concurrency conflict; the interceptor handles both.
- EF may scaffold empty `UpdateData` operations for `HasData`-seeded sync entities (invalid SQL): delete them by hand.
- Unsupported: TPH-derived, owned or complex-property sources (filters only on root types; owned/complex-only changes
  do not bump the revision). One source service per consumer exchange and per data type.
- The soft-delete filter is named `SyncSoftDelete`, so an entity can keep its own filter.
- A handler failure dead-letters the message; repair is the next consuming start or an admin snapshot.

## Upgrade state

- Migrations only add (expand); REFACTOR-CDC-002 drops `debezium_signal`, the consumers' LSN/timestamp columns,
  `cdc_stream_offsets`, the start-up cleanup and `wal_level=logical` (PostgreSQL refuses to start with an existing
  logical slot and a lower level, so it stays until then).
- Products' `DebeziumCleanupService` drops `mango_debezium_slot`, `dbz_publication` and `debezium_publication` on every
  start (Npgsql only), logs what it dropped and never blocks start-up.
- Dev machines: `docker rm -f` the old `debezium-*` container; after switching to an older branch call its
  `POST /api/products/cdc-snapshots`.
