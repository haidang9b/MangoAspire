# Generic data sync (REFACTOR-CDC-001) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace Debezium CDC with a generic, outbox-based data-sync framework, and move products
and catalog types onto it.

**Architecture:** A source entity implements `ISyncSource<TData>`. An EF `SaveChangesInterceptor`
bumps its revision, turns `Remove()` into a soft delete and writes a `SyncEvent<TData>` outbox row
in the same save. Consumers register `AddSync<TData, TReplica, TMapper, TDbContext>()`, and a generic
handler applies the epoch and revision rule and keeps tombstones. Snapshots are requested each time a
consumer starts consuming. Migrations only expand the schema; REFACTOR-CDC-002 contracts it later.

**Tech Stack:** .NET 11, EF Core 10 on Npgsql (snake-case naming), RabbitMQ via `EventBus.RabbitMQ`,
the in-house mediator, xUnit + Moq + Shouldly with EF InMemory, Playwright for e2e.

**Spec:** `specs/data-sync-events/spec.md`, `design.md` (the blueprint, section refs `§n` below),
`acceptance-criteria.md` (AC-1…AC-19), `test-plan.md`. Read design.md before any task.

## Global Constraints

- Vertical Slice; `DbContext` in handlers; no repository layer; no cross-slice calls. The framework
  goes in `src/Shared/Mango.Infrastructure/Sync/` and the existing EventBus projects. No new project.
- Package versions only in `Directory.Packages.props`. No new packages are expected.
- Tests use xUnit + Moq + Shouldly, named `Method_When_Condition_Then_Result`. Unit tests use EF
  InMemory only; there is no SQLite and no Testcontainers.
- Only CS1998 and CS4014 fail the build. Add no new warnings, compared with a baseline
  `dotnet build MangoAspire.sln --no-incremental` of `a7a50d3`.
- **Migrations add only.** Drop nothing that `master`'s code maps (design.md §9). The obsolete
  mappings stay, marked `[Obsolete("Unused since REFACTOR-CDC-001; dropped by REFACTOR-CDC-002.")]`.
- **Keep `wal_level=logical`** in the AppHost.
- **Names fixed by the spec:**
  - `SyncEvent<TData>(Guid Epoch, long Revision, bool IsDeleted, TData Data)`, `ISyncData.SyncKey`,
    `SyncSnapshotRequestedEvent(string RequestedBy, IReadOnlyList<string> DataTypes)`;
  - `ProductData(Guid Id, string Name, decimal Price, string Description, string CategoryName,
    string ImageUrl, int? CatalogTypeId, int AvailableStock)` and `CatalogTypeData(int Id, string Type)`;
  - the route `POST /api/products/snapshots` (`AdminOnly`, 200 with `ResultModel<int>`);
  - the `sync_epoch` table.
- **Commits:** Conventional Commits, each ending with `Co-Authored-By: Claude Opus 5.5
  <noreply@anthropic.com>`. Push the branch `refactor/REFACTOR-CDC-001-data-sync`. Never open a PR.
- **Never start the AppHost or run `tests/e2e`.** The lead does that, one branch at a time.

## Review Focus

Inputs and failure modes the spec implies but no AC names directly. Each has a test in the task that
owns the code:

1. **Seeded rows at revision 0.** `HasData` products reach a fresh, empty consumer only through a
   snapshot at revision 0, and must apply. (Task 4: `HandleAsync_When_ReplicaMissingAndRevisionZero_Then_Creates`.)
2. **Decimal prices round-trip exactly through JSON**, now that `DebeziumNumericConverter` is gone,
   e.g. `12.3456m`. (Task 1: `Deserialize_When_SyncEventCarriesDecimal_Then_PriceIsExact`.)
3. **A mapper that throws** (ChatAgent's vector index failing) leaves the replica unchanged, and the
   message dead-letters as usual. (Task 4: `HandleAsync_When_MapperThrows_Then_ReplicaIsNotSaved`.)
4. **A failed admin update** (an `xmin` conflict becoming `DataVerificationException`) leaves no sync
   outbox row behind. (Task 5: `HandleAsync_When_UpdateConflicts_Then_NoSyncEventIsWritten`.)
5. **A product event that names a catalog type ChatAgent doesn't hold yet** still applies. There is
   no FK from product to category. (Task 7: `ApplyAsync_When_CategoryUnknown_Then_ProductStillApplies`.)

---

### Task 1: Contracts, generic routing keys, outbox round trip

**Files:**
- Create: `src/EventBus/Events/SyncEvent.cs` (`SyncEvent<TData>`, `ISyncData`)
- Create: `src/EventBus/Events/SyncSnapshotRequestedEvent.cs`
- Create: `src/Shared/Mango.Events/Catalog/ProductData.cs`, `src/Shared/Mango.Events/Catalog/CatalogTypeData.cs`
- Modify: `src/EventBus.RabbitMQ/EventRoutingKey.cs:15-20`
- Test: `tests/EventBus.RabbitMQ.Tests/EventRoutingKeyTests.cs` (new), `tests/Mango.Infrastructure.Tests/Outbox/OutboxMessageSyncEventTests.cs` (new)

**Interfaces:**
- Produces: the contracts above, verbatim from Global Constraints. `EventRoutingKey.For(Type)` returns
  `SyncEvent.ProductData` for `SyncEvent<ProductData>`: for a closed generic, the type name without
  its arity, then `.`, then each argument's `For(...)` joined with `.`. Non-generic types are
  unchanged.

- [ ] **Step 1: Write the failing tests.** `EventRoutingKeyTests`:
  `For_When_ClosedGenericSyncEvent_Then_KeyNamesTheDataType` (`"SyncEvent.ProductData"`),
  `For_When_TwoDataTypes_Then_KeysDiffer`, `For_When_NonGenericEvent_Then_KeyIsUnchanged`
  (`StockReservedEvent` → `"StockReservedEvent"`, plus an `[EventName("x.y")]` type → `"x.y"`).
  `OutboxMessageSyncEventTests`: `Deserialize_When_SyncEventCreated_Then_TypeAndDataRoundTrip`, which
  calls `OutboxMessage.Create(new SyncEvent<ProductData>(…), null, now).Deserialize()` and checks the
  type and every field; `Deserialize_When_SyncEventCarriesDecimal_Then_PriceIsExact` (`12.3456m`); and
  `Create_When_SyncEvent_Then_EventTypeFitsColumn`, which asserts `EventType.Length` ≤ the `event_type`
  max length configured in `OutboxMessageConfiguration`, read from the EF model.
- [ ] **Step 2: Run them and see them fail.**
  `dotnet test tests/EventBus.RabbitMQ.Tests --filter "FullyQualifiedName~EventRoutingKeyTests"` and
  `dotnet test tests/Mango.Infrastructure.Tests --filter "FullyQualifiedName~OutboxMessageSyncEventTests"`.
  Expected: compile errors or FAIL.
- [ ] **Step 3: Add the contracts and change `EventRoutingKey.For`.** If the column is too short,
  widen it in `OutboxMessageConfiguration`, which then needs an outbox migration in every outbox
  service; prefer confirming that it fits.
- [ ] **Step 4: Run both test classes.** Expected: PASS. Then run all of `tests/EventBus.RabbitMQ.Tests`,
  where existing routing-key tests must stay green.
- [ ] **Step 5: Commit.** `feat(eventbus): add generic SyncEvent contracts and routing keys (REFACTOR-CDC-001)`

### Task 2: Framework source side: interceptor, soft delete, epoch

**Files:**
- Create in `src/Shared/Mango.Infrastructure/Sync/`:
  - `ISyncSource.cs`;
  - `SyncEpoch.cs` (entity `Id int = 1`, `Epoch Guid`) and its configuration;
  - `SyncEpochCache.cs` (singleton);
  - `SyncSourceModelExtensions.cs` (`ApplySyncSourceConfiguration`);
  - `SyncInterceptor.cs`;
  - `SyncOutboxExtensions.cs`;
  - `SyncSourceExtensions.cs`, with `IServiceCollection AddSyncSource<TDbContext>()`. It registers
    `SyncInterceptor` (scoped), `SyncEpochCache` (singleton) and `ISyncOutbox` (scoped, over
    `TDbContext`). Task 3 adds the event-bus overload.
- Modify: `src/Shared/Mango.Infrastructure/Outbox/DbContextOutbox.cs`. Extract the body of the private
  `Add` into `internal static void OutboxWriter.Add(DbContext, IntegrationEvent, TimeProvider)` (new
  file `Outbox/OutboxWriter.cs`), and have `DbContextOutbox` call it.
- Test: `tests/Mango.Infrastructure.Tests/Sync/` (new folder): `SyncTestDbContext.cs` with a test-only
  `TestItem : ISyncSource<TestItemData>`, plus `SyncInterceptorTests.cs` and `SyncSourceModelTests.cs`.

**Interfaces:**
- Produces:
  - `ISyncSource<TData> { long Revision; bool IsDeleted; TData ToSyncData(); }`;
  - `modelBuilder.ApplySyncSourceConfiguration()`. It maps `revision bigint NOT NULL DEFAULT 0` and
    `is_deleted boolean NOT NULL DEFAULT false` on every `ISyncSource<>` entity, adds a query filter
    `!IsDeleted` (use a named filter if the entity already has one), and maps `sync_epoch`;
  - `SyncInterceptor : SaveChangesInterceptor`, scoped;
  - `SyncEpochCache.GetOrLoad(DbContext) : Guid`, which loads with `AsNoTracking` once per context
    type and throws `InvalidOperationException` when the row is missing;
  - `SyncEpochCache.EnsureAsync(DbContext, CancellationToken) : Task<Guid>`, which inserts
    `Id = 1, Epoch = Guid.NewGuid()` if missing (for InMemory and dev) and caches it;
  - `DbContext.DiscardPendingSyncEvents()`, which detaches `Added` `OutboxMessage` entries whose
    `EventType` starts with `EventBus.Events.SyncEvent`1`;
  - `ISyncOutbox.EnqueueCurrent<TData>(ISyncSource<TData> entity)` for paths that bypass change
    tracking. It enqueues at the entity's current revision without bumping it.
- Interceptor algorithm (design.md §3), in `SavingChanges` and `SavingChangesAsync`:
  1. Run `DetectChanges()`.
  2. For each `ISyncSource<>` entry: `Deleted` becomes `Modified` with `IsDeleted = true`; `Added`
     sets `Revision = 1`; a `Modified` entry with at least one changed property (excluding
     `Revision`) gets `Revision++`.
  3. `OutboxWriter.Add` a `SyncEvent<TData>(epoch, Revision, IsDeleted, ToSyncData())` for each.
     Build the generic type with reflection once per entity type and cache it.
  4. Remember the added entries per context. Detach them in `SaveChangesFailed` and
     `SaveChangesFailedAsync`; clear the memory on `SavedChanges`.

- [ ] **Step 1: Write the failing tests** (InMemory, `SyncInterceptor` and `OutboxInterceptor` both
  registered):
  - `SaveChanges_When_ItemAdded_Then_PublishesRevisionOne`: one outbox row whose deserialized
    `SyncEvent<TestItemData>` has `Revision == 1`, `IsDeleted == false`, the epoch from `EnsureAsync`
    and the data;
  - `SaveChanges_When_ItemChanged_Then_BumpsRevisionAndPublishes` (revision 2);
  - `SaveChanges_When_NothingChanged_Then_PublishesNothing`;
  - `SaveChanges_When_ItemRemoved_Then_SoftDeletesAndPublishesTombstone`: the row still exists via
    `IgnoreQueryFilters()` with `IsDeleted`; the event has `IsDeleted == true` and revision 2;
  - `Query_When_ItemSoftDeleted_Then_HiddenUnlessFiltersIgnored`;
  - `SaveChanges_When_SaveFails_Then_SyncOutboxEntriesAreDetached`: force a failure inside the save
    with an InMemory concurrency-token conflict, so EF raises `SaveChangesFailed`; assert no `Added`
    `OutboxMessage` remains and a following unrelated save writes no `SyncEvent` row;
  - `DiscardPendingSyncEvents_When_PendingRowsTracked_Then_OnlySyncRowsDetached`, where a plain
    `IOutbox.Enqueue` row stays.
- [ ] **Step 2: Run them and see them fail.**
  `dotnet test tests/Mango.Infrastructure.Tests --filter "FullyQualifiedName~Sync"`.
- [ ] **Step 3: Implement the files and signatures above.** Register the interceptor in contexts
  **before** `OutboxInterceptor` in `AddInterceptors`, so the outbox relay is signalled for sync rows.
- [ ] **Step 4: Run them again.** Expected: PASS. Then run all of `tests/Mango.Infrastructure.Tests`,
  where the existing outbox tests stay green after the `OutboxWriter` extraction.
- [ ] **Step 5: Commit.** `feat(sync): add sync source interceptor, soft delete and epoch (REFACTOR-CDC-001)`

### Task 3: Framework snapshots and the source-side request handler

**Files:**
- Create in `src/Shared/Mango.Infrastructure/Sync/`:
  - `SyncSnapshotPublisher.cs` (`ISyncSnapshotPublisher<TDbContext>`);
  - `SyncSnapshotRequestedEventHandler.cs`.
- Modify: `SyncSourceExtensions.cs`. Add `IEventBusBuilder AddSyncSource<TDbContext>(this IEventBusBuilder, params string[] consumerExchanges)`,
  which registers the publisher and subscribes the handler from each exchange.
- Modify: `src/Shared/Mango.Infrastructure/Mango.Infrastructure.csproj`. Add a `ProjectReference` to
  `..\..\EventBus.RabbitMQ\EventBus.RabbitMQ.csproj`, needed for `AddSubscription`. There is no
  cycle: `EventBus.RabbitMQ` references only `EventBus` and `Mango.Core`.
- Modify: `src/EventBus.RabbitMQ/RabbitMqDependencyInjectionExtensions.cs:73-75`. Correct the comment:
  dispatch resolves one keyed handler (`GetRequiredKeyedService`).
- Test: `tests/Mango.Infrastructure.Tests/Sync/SyncSnapshotPublisherTests.cs`, `SyncSnapshotRequestedEventHandlerTests.cs`;
  `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusTests.cs` (one new test).

**Interfaces:**
- Consumes: Task 2's model registry of sync types, and `OutboxWriter.Add`.
- Produces:
  - `ISyncSnapshotPublisher<TDbContext>.PublishAsync(IReadOnlyCollection<string>? dataTypes, CancellationToken) : Task<int>`.
    `null` means all types. It reads with `IgnoreQueryFilters().AsNoTracking()`, enqueues
    `SyncEvent<TData>` at the current revision without bumping it, publishes catalog types before
    products (registration order), saves once and returns the count.
  - The sync name of a data type is `typeof(TData).Name`, e.g. `"ProductData"`.

- [ ] **Step 1: Write the failing tests.**
  - `PublishAsync_When_RowsExist_Then_OneEventPerRowAtCurrentRevision`, including a soft-deleted row
    sent with `IsDeleted == true`, and revisions unchanged in the database;
  - `PublishAsync_When_DataTypesGiven_Then_OnlyThoseTypes`;
  - `HandleAsync_When_RequestNamesOwnedType_Then_PublishesSnapshot`;
  - `HandleAsync_When_RequestNamesOnlyUnknownTypes_Then_PublishesNothing`;
  - `ProcessEvent_When_SameHandlerSubscribedFromTwoExchanges_Then_HandlerRunsOnce`, in
    `RabbitMQEventBusTests` (AC-13).
- [ ] **Step 2: Run them and see them fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them again.** Expected: PASS.
- [ ] **Step 5: Commit.** `feat(sync): add snapshot publisher and request handler (REFACTOR-CDC-001)`

### Task 4: Framework consumer side: generic handler, `AddSync`, start-up request

**Files:**
- Create in `src/Shared/Mango.Infrastructure/Sync/`:
  - `ISyncReplica.cs`;
  - `ISyncMapper.cs`;
  - `SyncEventHandler.cs`;
  - `SyncConsumerExtensions.cs` (`AddSync`);
  - `SyncSnapshotRequester.cs` (hosted service).
- Test: `tests/Mango.Infrastructure.Tests/Sync/SyncEventHandlerTests.cs`, `SyncSnapshotRequesterTests.cs`,
  `SyncRoundTripTests.cs` (AC-16).

**Interfaces:**
- Produces:
  - `ISyncReplica<TKey> { TKey Id; Guid? SourceEpoch; long? SourceRevision; bool IsDeleted; }`;
  - `ISyncMapper<TData, TReplica> { Task ApplyAsync(TData data, TReplica replica, bool isNew, CancellationToken ct); }`;
    `isNew` replicas are created with `new TReplica()` (constraint `new()`), and the mapper fills them;
  - `SyncEventHandler<TData, TReplica, TKey, TMapper, TDbContext> : IIntegrationEventHandler<SyncEvent<TData>>`.
    It looks up by `EF.Property<TKey>(r, "Id")` with `IgnoreQueryFilters()`, then applies the rule in
    design.md §5: a different or null epoch applies and adopts the event's epoch; within the same epoch
    it applies only if `Revision > SourceRevision` or the replica has no revision; equal is stale.
    It creates missing replicas, deletes included, then runs the mapper, sets the epoch, revision and
    `IsDeleted`, and calls `SaveChangesAsync`.
  - `IEventBusBuilder AddSync<TData, TReplica, TKey, TMapper, TDbContext>(this IEventBusBuilder, string fromExchange)`.
    It calls `AddSubscription<SyncEvent<TData>, SyncEventHandler<…>>(fromExchange)`, registers
    `TMapper` as scoped, and adds `typeof(TData).Name` to the requester's list.
  - `SyncSnapshotRequester : BackgroundService`. It watches `IEventBusConsumerStatus.ConsumingSince`
    (poll every 1 s). On each new non-null value it publishes one
    `SyncSnapshotRequestedEvent(serviceName, dataTypes)` with `IEventBus.PublishAsync`, retrying
    `UnroutableEventException` and connection errors with backoff (1 s doubling, capped at 30 s)
    until success or shutdown. Use `TimeProvider` so tests can control time.

- [ ] **Step 1: Write the failing tests** (`SyncEventHandlerTests`, with an InMemory replica context
  and a recording mapper):
  - `HandleAsync_When_SameEpochLowerOrEqualRevision_Then_ChangesNothing`;
  - `HandleAsync_When_SameEpochHigherRevision_Then_Applies`;
  - `HandleAsync_When_ReplicaHasNoRevision_Then_Applies`;
  - `HandleAsync_When_EpochDiffers_Then_AppliesWhateverRevisionAndAdoptsEpoch` (AC-18);
  - `HandleAsync_When_DeleteForKnownRow_Then_Tombstones`;
  - `HandleAsync_When_DeleteForUnknownRow_Then_CreatesTombstone`;
  - `HandleAsync_When_LiveEventAfterTombstone_Then_ClearsTombstone`;
  - `HandleAsync_When_ReplicaMissingAndRevisionZero_Then_Creates`;
  - `HandleAsync_When_MapperThrows_Then_ReplicaIsNotSaved`.

  `SyncSnapshotRequesterTests`:
  - `ExecuteAsync_When_ConsumingStarts_Then_PublishesOneRequest`;
  - `ExecuteAsync_When_ConsumingRestartsAfterReconnect_Then_PublishesAgain`;
  - `ExecuteAsync_When_Unroutable_Then_RetriesUntilPublished`.

  `SyncRoundTripTests`: `RoundTrip_When_TestItemAddedChangedRemoved_Then_ReplicaFollows`. It saves
  `TestItem` through Task 2's interceptor, deserializes each outbox row, feeds it to the handler, and
  asserts the replica is created, then updated, then tombstoned. An unchanged save produces no row
  (AC-16).
- [ ] **Step 2: Run them and see them fail.**
  `dotnet test tests/Mango.Infrastructure.Tests --filter "FullyQualifiedName~Sync"`.
- [ ] **Step 3: Implement the signatures above.**
- [ ] **Step 4: Run them again.** Expected: PASS.
- [ ] **Step 5: Commit.** `feat(sync): add generic sync consumer and snapshot requester (REFACTOR-CDC-001)`

### Task 5: Products.API as a sync source

**Files:**
- Modify:
  - `src/Services/Products.API/Entities/Product.cs` (`: ISyncSource<ProductData>`, `Revision`,
    `IsDeleted`, `ToSyncData()`);
  - `Entities/CatalogType.cs` (`: ISyncSource<CatalogTypeData>`);
  - `Entities/DebeziumSignal.cs` (`[Obsolete]`);
  - `Data/ProductDbContext.cs:31-38` (`ApplySyncSourceConfiguration()`; mark the `DebeziumSignals`
    DbSet `[Obsolete]`);
  - `Extensions/IServiceCollectionExtensions.cs:28-33` (interceptors in the order `PerformanceInterceptor`,
    `SyncInterceptor`, `OutboxInterceptor`; add the `AddSyncSource<ProductDbContext>()` services);
  - `Extensions/IntegrationEventsExtensions.cs` (`.AddSyncSource<ProductDbContext>("carts.events", "chatagent.events")`);
  - `Features/Products/ReleaseProductStock.cs:51-56`;
  - `Features/Products/ReserveProductStock.cs:122-126, 145-157`.
- Create: an EF migration `AddDataSync` (`dotnet ef migrations add AddDataSync --project src/Services/Products.API`).
  It adds `revision`, `is_deleted` and `sync_epoch`, plus `migrationBuilder.Sql("INSERT INTO sync_epoch (id) VALUES (1) ON CONFLICT DO NOTHING;")`.
  The epoch column has `DEFAULT gen_random_uuid()`. **It drops nothing.**
- Test: `tests/Services/Products.API.Tests/Features/Products/ProductSyncTests.cs` (new),
  `ReserveProductStockTests.cs` (extend).

**Interfaces:**
- Consumes: Tasks 1–3.
- `ReleaseProductStock`:
  - the update becomes `.SetProperty(p => p.AvailableStock, p => p.AvailableStock + quantity).SetProperty(p => p.Revision, p => p.Revision + 1)`;
  - for each product it updated, it then reads the product back with `AsNoTracking()` and calls
    `syncOutbox.EnqueueCurrent(product)`;
  - it ends with one `SaveChangesAsync`.
- `ReserveProductStock`: in the `DbUpdateConcurrencyException` catch, call
  `dbContext.DiscardPendingSyncEvents()` next to `DetachTrackedProducts()`. Rewrite the comment at
  lines 122-126 to say that sync events are written by the interceptor in the stock save, and discarded
  with the stale products on a conflict.

- [ ] **Step 1: Write the failing tests** (`ProductSyncTests`, which runs the real slices through the
  mediator pipeline on InMemory with both interceptors and `SyncEpochCache.EnsureAsync` in setup):
  - `CreateProduct_When_Created_Then_SyncEventRevisionOne` (AC-1);
  - `UpdateProduct_When_Updated_Then_SyncEventNextRevision`;
  - `DeleteProduct_When_Deleted_Then_SoftDeletedAndTombstonePublished` (AC-1, AC-14);
  - `HandleAsync_When_UpdateConflicts_Then_NoSyncEventIsWritten`;
  - `GetProducts_When_ProductSoftDeleted_Then_NotListed`;
  - `GetProductById_When_ProductSoftDeleted_Then_NotFound`;
  - `GetStockLevels_When_ProductSoftDeleted_Then_Excluded`;
  - `UpdateProduct_When_ProductSoftDeleted_Then_ProductNotFound`;
  - `DeleteProduct_When_AlreadyDeleted_Then_ProductNotFound` (AC-14).

  `ReserveProductStockTests`:
  - `HandleAsync_When_Reserved_Then_OneSyncEventPerProductWithStockReserved` (AC-2);
  - `HandleAsync_When_RetriedAfterConflict_Then_OneSyncEventPerProduct`, using the existing
    `ConflictingWriteInterceptor` for the first attempt (AC-19);
  - `HandleAsync_When_GivesUp_Then_NoSyncEventCommitted` (AC-19);
  - `HandleAsync_When_ProductSoftDeleted_Then_FailsAsNotFound` (AC-14).
- [ ] **Step 2: Run them and see them fail.** `dotnet test tests/Services/Products.API.Tests`.
- [ ] **Step 3: Implement the changes listed under Files and Interfaces,** and generate the migration.
  Check that `HasPendingModelChanges` is false.
- [ ] **Step 4: Run them again.** Expected: PASS, and every existing Products test stays green.
  `ReleaseProductStock` has no unit test (InMemory can't run `ExecuteUpdate`); add it to TEST-INT-001's
  follow-ups in the ticket.
- [ ] **Step 5: Commit.** `feat(products): publish products and catalog types through the sync framework (REFACTOR-CDC-001)`

### Task 6: Products.API snapshot route and start-up Debezium cleanup

**Files:**
- Create:
  - `src/Services/Products.API/Features/Catalog/PublishCatalogSnapshot.cs` (a command with an empty
    validator; the handler calls `ISyncSnapshotPublisher<ProductDbContext>.PublishAsync(null, ct)`);
  - `Routes/CatalogSnapshotEndpoints.cs` (`POST /api/products/snapshots`, `AdminOnly`, `Results.Ok(result)`);
  - `Extensions/DebeziumCleanupService.cs` (an `IHostedService` that runs at start, after migrations).
- Delete: `Routes/CdcEndpoints.cs`, `Features/Cdc/RequestIncrementalSnapshot.cs`, and the `MapCdcApi()`
  call in `Extensions/WebApplicationExtensions.cs:32` (replace it with `MapCatalogSnapshotApi()`).
- Test: `tests/Services/Products.API.Tests/Routes/RouteAuthorizationTests.cs:65` (replace the
  `cdc-snapshots` row with `POST /api/products/snapshots/`); `Features/Catalog/PublishCatalogSnapshotTests.cs` (new).

**Interfaces:**
- `DebeziumCleanupService.StartAsync` runs once, idempotently, with SQL on `ProductDbContext`:
  - `SELECT pg_terminate_backend(active_pid) FROM pg_replication_slots WHERE slot_name = 'mango_debezium_slot' AND active_pid IS NOT NULL;`
  - `SELECT pg_drop_replication_slot('mango_debezium_slot') WHERE EXISTS (SELECT 1 FROM pg_replication_slots WHERE slot_name = 'mango_debezium_slot');`
  - `DROP PUBLICATION IF EXISTS dbz_publication; DROP PUBLICATION IF EXISTS debezium_publication;`

  It logs what it dropped. It also calls `SyncEpochCache.EnsureAsync`. It skips the SQL when the
  provider isn't Npgsql (`Database.IsNpgsql()`), so tests don't run it.

- [ ] **Step 1: Write the failing tests.**
  - `HandleAsync_When_Called_Then_ReturnsCountOfTypesAndProducts` (AC-8 count);
  - the authorization rows for `/api/products/snapshots` (admin 200, customer 403, anonymous 401),
    following `RouteAuthorizationTests`' existing pattern;
  - `MapCatalogSnapshotApi_When_Mapped_Then_OldCdcRouteAbsent` (no endpoint matches
    `/api/products/cdc-snapshots`).
- [ ] **Step 2: Run them and see them fail.**
- [ ] **Step 3: Implement.** Register `DebeziumCleanupService` in `AddServices`.
- [ ] **Step 4: Run them again.** Expected: PASS.
- [ ] **Step 5: Commit.** `feat(products): add catalog snapshot route and Debezium slot cleanup (REFACTOR-CDC-001)`

### Task 7: Consumers: ShoppingCart.API and ChatAgent.App

**Files (ShoppingCart.API):**
- Modify:
  - `Entities/Product.cs` (`: ISyncReplica<Guid>`; add `SourceEpoch` and `SourceRevision`; mark
    `SourceLsn` and `SourceTimestamp` `[Obsolete]`);
  - `Entities/CdcStreamOffset.cs` (`[Obsolete]`, still mapped);
  - `Extensions/IntegrationEventsExtensions.cs` (`.AddSync<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>("catalog.events")`,
    replacing `AddStreamSubscription`);
  - `Extensions/IServiceCollectionExtensions.cs:45` (remove the `ICdcOffsetStore` registration).
- Create: `IntegrationHandlers/ProductSyncMapper.cs`; a migration `AddSyncReplicaColumns` (adds
  `source_epoch` and `source_revision`; drops nothing).
- Delete: `Cdc/`, `IntegrationHandlers/ProductCdcEventHandler.cs`, `Data/CdcOffsetStore.cs`.

**Files (ChatAgent.App):**
- Modify:
  - `Data/Entities/Product.cs` and `ProductCategory.cs` (`ISyncReplica<Guid>` and `ISyncReplica<int>`;
    the same column changes);
  - `Data/Entities/CdcStreamOffset.cs` (`[Obsolete]`);
  - `Extensions/IntegrationEventsExtensions.cs` (two `AddSync` lines);
  - `Extensions/IServiceCollectionExtensions.cs:55` (remove the offset store);
  - `Services/VectorIndexer.cs:53-57` (return early when the content and metadata are unchanged);
  - the AppHost comment above `agentApp` (`src/Mango.AppHost/AppHost.cs:121-123`).
- Create: `IntegrationHandlers/ProductSyncMapper.cs` (fields, `BuildSearchableText`, and
  `IVectorIndexer.UpsertAsync`, or `RemoveAsync` for tombstones, as the old handler does);
  `IntegrationHandlers/CatalogTypeSyncMapper.cs`; a migration `AddSyncReplicaColumns`.
- Delete: `Cdc/` (including `DebeziumNumericConverter` and `CdcIntegrationEvent`), both
  `*CdcEventHandler.cs`, and `Data/CdcOffsetStore.cs`.
- Tests:
  - delete `tests/Services/ChatAgent.App.Tests/Cdc/*` and port
    `IntegrationHandlers/ProductCdcEventHandlerTests.cs` into `ProductSyncMapperTests.cs`;
  - add `CatalogTypeSyncMapperTests.cs` and `Services/VectorIndexerTests.cs`, and in ShoppingCart
    `IntegrationHandlers/ProductSyncMapperTests.cs`;
  - update both `Extensions/IntegrationEventsExtensionsTests.cs` files and the ShoppingCart
    `Features/Carts/UpsertCartTests.cs` references.

**Interfaces:**
- Consumes: Task 4's `ISyncReplica`, `ISyncMapper` and `AddSync`, and Task 1's `ProductData` and
  `CatalogTypeData`.

- [ ] **Step 1: Write the failing tests.**
  - `ApplyAsync_When_NewProduct_Then_FieldsCopied` (both consumers);
  - `ApplyAsync_When_StockOnlyChange_Then_VectorRowUntouched` (AC-9; `UpsertAsync` is either not
    called, or called and leaves `UpdatedAt` unchanged);
  - `ApplyAsync_When_Tombstone_Then_RemovedFromIndex`;
  - `ApplyAsync_When_CategoryUnknown_Then_ProductStillApplies`;
  - `UpsertAsync_When_ContentAndMetadataUnchanged_Then_RowNotModified`;
  - `AddIntegrationEvents_When_Built_Then_SyncSubscriptionsRegistered` (the replacement for the CDC
    assertions);
  - `UpsertCart_When_ProductTombstoned_Then_Refused`, which keeps today's assertion with the new
    columns (AC-5).
- [ ] **Step 2: Run them and see them fail.** `dotnet test` on both consumer test projects.
- [ ] **Step 3: Implement.** Generate both migrations; `HasPendingModelChanges` must be false.
- [ ] **Step 4: Run them again.** Expected: PASS.
  `git grep -n "AddStreamSubscription\|ICdcOffsetStore" src/Services` returns nothing.
- [ ] **Step 5: Commit**, one commit per consumer:
  `feat(cart): consume products through the sync framework (REFACTOR-CDC-001)` and
  `feat(chat): consume products and categories through the sync framework (REFACTOR-CDC-001)`

### Task 8: Remove stream support, Debezium infrastructure, Compose services

**Files:**
- Delete:
  - `src/EventBus.RabbitMQ/RabbitMqStreamConsumer.cs` and `StreamSubscriptionInfo.cs`;
  - `AddStreamSubscription` and the stream options and their validation in
    `RabbitMqDependencyInjectionExtensions.cs` and `EventBusOptions.cs`;
  - `src/EventBus/Abstractions/ICdcOffsetStore.cs`;
  - `tests/EventBus.RabbitMQ.Tests/RabbitMqStreamConsumerTests.cs`, and the stream cases in
    `EventBusOptionsValidationTests.cs`;
  - the services' `EventBus:Stream` settings, if any.
- Modify: `src/Mango.AppHost/AppHost.cs`. Remove `cdcTopology` and `debezium`, and the
  `init-scripts/productdb` bind mount. **Keep** `.WithArgs("-c", "wal_level=logical")`, and change its
  comment to point to REFACTOR-CDC-002.
- Delete: `src/Mango.AppHost/init-configs/products/application.properties`,
  `init-configs/rabbitmq/definitions.json`, `init-scripts/productdb/init-debezium.sql`.
- Modify: `docker-compose.yml` (remove the `cdc-topology` and `debezium` services) and
  `docker-compose.override.yml` (remove their mounts).

- [ ] **Step 1: Run** `git grep -n -i "debezium\|CdcIntegrationEvent\|ICdcOffsetStore\|AddStreamSubscription\|mango.cdc.stream" -- src tests docker-compose*.yml`.
  The only hits allowed by AC-12 are EF migrations, `DebeziumCleanupService`, and the `[Obsolete]`
  mappings.
- [ ] **Step 2: Delete and edit the files listed above.**
- [ ] **Step 3: Run** `dotnet build MangoAspire.sln --no-incremental` (no new warnings),
  `dotnet test MangoAspire.sln` (all green), and Step 1's grep again (only the allowed hits).
- [ ] **Step 4: Commit.** `refactor: remove Debezium and stream consumer infrastructure (REFACTOR-CDC-001)`

### Task 9: Docs, memory, follow-up ticket, e2e spec

**Files:**
- Create `docs/DATA_SYNC.md`, and delete `docs/CDC.md`. It covers, per design.md §11:
  - the checklist for syncing a new object, from the cost table;
  - the contracts, and the revision, epoch and migration rules;
  - soft deletes;
  - snapshots and the request on each consuming start;
  - failure handling;
  - the one-source limitation;
  - upgrade steps, with `docker rm -f` for the old `debezium-*` container, and "after switching back
    to an older branch, call `POST /api/products/cdc-snapshots`";
  - "How to run / test".
- Update the docs listed in design.md §11 that mention CDC or Debezium, following
  `.claude/rules/docs.md`.
- Update `.agent/memory/architecture.md` and `stack.md`, add `.agent/memory/domains/data-sync.md`,
  and link it from `.agent/memory/index.md`.
- Create `.agent/tickets/REFACTOR-CDC-002/ticket.md` (kind `refactor`, `not_started`) with the
  contract step from design.md §9.
- Create `tests/e2e/tests/product-sync.spec.ts` (AC-6 and the AC-8 authorization rows), following the
  existing specs' fixtures. Restore the price after the test. Typecheck it only:
  `pnpm --dir tests/e2e typecheck`.

- [ ] **Step 1: Write the docs, memory, ticket and e2e spec.**
- [ ] **Step 2: Run** `pnpm --dir tests/e2e typecheck` (exit 0) and
  `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check` ("harness check: OK").
- [ ] **Step 3: Commit.** `docs: document the data-sync framework and plan its contract step (REFACTOR-CDC-001)`

### Task 10: Lead verification (not the implementer's)

- [ ] Run the full gates:
  - `dotnet build MangoAspire.sln --no-incremental` (warnings equal the baseline);
  - `dotnet test MangoAspire.sln`;
  - `dotnet format --verify-no-changes --include <changed files>`;
  - `sync-agent-harness.ps1 -Check`.
- [ ] Get a fresh `code-reviewer` on `origin/master...HEAD`, and fix its findings.
- [ ] Run serial e2e last of the in-flight branches. First `docker rm -f` the old `debezium-*`
  containers. Then run the full suite plus `product-sync.spec.ts` on Duende and on OpenIddict.
- [ ] Do the manual checks in design.md §10:
  - AC-3, release after a failed checkout;
  - AC-7, an empty copy, and a broker restart while the services keep running;
  - AC-10, the AppHost resources;
  - AC-11, slots and publications gone, and gone again after a `master` run;
  - AC-15, a missed delete is repaired;
  - AC-18, productdb is recreated.
- [ ] Switch back to `master` once, and check that it starts and its e2e suite passes on the expanded
  schema.
- [ ] Tick each AC with evidence. Set the ticket to `awaiting_approval` for the PR.
