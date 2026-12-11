using Mango.Infrastructure.Sync;
using Mango.Infrastructure.Tests.Outbox;

namespace Mango.Infrastructure.Tests.Sync;

public class SyncInterceptorTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    // A fresh cache per test, so no test sees another's epoch.
    private readonly SyncEpochCache _epochCache = new();

    private readonly OutboxSignal _signal = new();

    [Fact]
    public async Task SaveChanges_When_ItemAdded_Then_PublishesRevisionOne()
    {
        // Arrange
        var epoch = await EnsureEpochAsync();
        var item = new TestItem { Id = Guid.NewGuid(), Name = "first" };
        await using var context = CreateContext();
        context.Items.Add(item);

        // Act
        await context.SaveChangesAsync();

        // Assert
        var @event = (await ReadSyncEventsAsync()).ShouldHaveSingleItem();
        @event.Revision.ShouldBe(1);
        @event.IsDeleted.ShouldBeFalse();
        @event.Epoch.ShouldBe(epoch);
        @event.Data.ShouldBe(new TestItemData(item.Id, "first"));

        await using var check = CreateCheckContext();
        (await check.Items.SingleAsync()).Revision.ShouldBe(1);

        // The sync row was added before OutboxInterceptor looked, so the relay is woken.
        (await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task SaveChanges_When_ItemChanged_Then_BumpsRevisionAndPublishes()
    {
        // Arrange
        await EnsureEpochAsync();
        var id = await AddItemAsync("first");
        await using var context = CreateContext();
        (await context.Items.SingleAsync()).Name = "renamed";

        // Act
        context.SaveChanges();

        // Assert
        var events = await ReadSyncEventsAsync();
        events.Count.ShouldBe(2);
        events[1].Revision.ShouldBe(2);
        events[1].IsDeleted.ShouldBeFalse();
        events[1].Data.ShouldBe(new TestItemData(id, "renamed"));

        await using var check = CreateCheckContext();
        (await check.Items.SingleAsync()).Revision.ShouldBe(2);
    }

    [Fact]
    public async Task SaveChanges_When_NothingChanged_Then_PublishesNothing()
    {
        // Arrange
        await EnsureEpochAsync();
        await AddItemAsync("first");
        await using var context = CreateContext();
        var item = await context.Items.SingleAsync();
        item.Name = "first";

        // Act
        await context.SaveChangesAsync();

        // Assert
        (await ReadSyncEventsAsync()).ShouldHaveSingleItem().Revision.ShouldBe(1);

        await using var check = CreateCheckContext();
        (await check.Items.SingleAsync()).Revision.ShouldBe(1);
    }

    [Fact]
    public async Task SaveChanges_When_ItemRemoved_Then_SoftDeletesAndPublishesTombstone()
    {
        // Arrange
        await EnsureEpochAsync();
        var id = await AddItemAsync("first");
        await using var context = CreateContext();
        context.Items.Remove(await context.Items.SingleAsync());

        // Act
        await context.SaveChangesAsync();

        // Assert
        await using var check = CreateCheckContext();
        var row = await check.Items.IgnoreQueryFilters().SingleAsync();
        row.IsDeleted.ShouldBeTrue();
        row.Revision.ShouldBe(2);

        var tombstone = (await ReadSyncEventsAsync())[1];
        tombstone.IsDeleted.ShouldBeTrue();
        tombstone.Revision.ShouldBe(2);
        tombstone.Data.ShouldBe(new TestItemData(id, "first"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveChanges_When_SaveFails_Then_SyncOutboxEntriesAreDetached(bool async)
    {
        // Arrange - the context reads the item, then another writer changes its concurrency token.
        await EnsureEpochAsync();
        await AddItemAsync("first");
        await using var context = CreateContext();
        var stale = await context.Items.SingleAsync();
        await using (var other = CreateContext())
        {
            (await other.Items.SingleAsync()).Name = "changed elsewhere";
            await other.SaveChangesAsync();
        }

        stale.Name = "conflicting";

        // Act
        if (async)
        {
            await Should.ThrowAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync());
        }
        else
        {
            Should.Throw<DbUpdateConcurrencyException>(() => context.SaveChanges());
        }

        // Assert
        context.ChangeTracker.Entries<OutboxMessage>().ShouldNotContain(e => e.State == EntityState.Added);

        // A following unrelated save on the same context writes its own event and no sync row. (InMemory
        // is not transactional, so the failed save may have stored its own row already; Postgres rolls
        // it back with the save.)
        var syncRowsBefore = (await ReadSyncEventsAsync()).Count;
        context.Entry(stale).State = EntityState.Detached;
        var plain = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        new DbContextOutbox(context).Enqueue(plain);
        await context.SaveChangesAsync();

        (await ReadSyncEventsAsync()).Count.ShouldBe(syncRowsBefore);
        await using var check = CreateCheckContext();
        (await check.OutboxMessages.AnyAsync(m => m.Id == plain.Id)).ShouldBeTrue();
    }

    [Fact]
    public async Task SaveChanges_When_SaveIsCancelled_Then_SyncOutboxEntriesAreDetached()
    {
        // Arrange
        await EnsureEpochAsync();
        await using var context = CreateContext();
        context.Items.Add(new TestItem { Id = Guid.NewGuid(), Name = "first" });
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        await Should.ThrowAsync<OperationCanceledException>(() => context.SaveChangesAsync(cts.Token));

        // Assert
        context.ChangeTracker.Entries<OutboxMessage>().ShouldNotContain(e => e.State == EntityState.Added);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveChanges_When_StoreRejectsSave_Then_SyncOutboxEntriesAreDetached(bool async)
    {
        // Arrange - a second row with the same key, which the store refuses.
        await EnsureEpochAsync();
        var id = await AddItemAsync("first");
        await using var context = CreateContext();
        var duplicate = new TestItem { Id = id, Name = "duplicate" };
        context.Items.Add(duplicate);

        // Act
        if (async)
        {
            await Should.ThrowAsync<ArgumentException>(() => context.SaveChangesAsync());
        }
        else
        {
            Should.Throw<ArgumentException>(() => context.SaveChanges());
        }

        // Assert
        context.ChangeTracker.Entries<OutboxMessage>().ShouldNotContain(e => e.State == EntityState.Added);

        context.Entry(duplicate).State = EntityState.Detached;
        await context.SaveChangesAsync();
        (await ReadSyncEventsAsync()).ShouldHaveSingleItem().Data.Name.ShouldBe("first");
    }

    [Fact]
    public async Task DiscardPendingSyncEvents_When_PendingRowsTracked_Then_OnlySyncRowsDetached()
    {
        // Arrange
        await EnsureEpochAsync();
        await using var context = CreateContext();
        var plain = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        new DbContextOutbox(context).Enqueue(plain);
        CreateSyncOutbox(context).EnqueueCurrent(new TestItem { Id = Guid.NewGuid(), Name = "first", Revision = 3 });

        // Act
        context.DiscardPendingSyncEvents();

        // Assert
        context.ChangeTracker.Entries<OutboxMessage>().ShouldHaveSingleItem().Entity.Id.ShouldBe(plain.Id);

        await context.SaveChangesAsync();
        await using var check = CreateCheckContext();
        (await check.OutboxMessages.SingleAsync()).Id.ShouldBe(plain.Id);
    }

    [Fact]
    public async Task EnqueueCurrent_When_EntityReadBackUntracked_Then_PublishesItsCurrentRevision()
    {
        // Arrange - as after an ExecuteUpdate that bumped the revision, read back with AsNoTracking.
        var epoch = await EnsureEpochAsync();
        var item = new TestItem { Id = Guid.NewGuid(), Name = "released", Revision = 5 };
        await using var context = CreateContext();

        // Act
        CreateSyncOutbox(context).EnqueueCurrent(item);
        await context.SaveChangesAsync();

        // Assert
        var @event = (await ReadSyncEventsAsync()).ShouldHaveSingleItem();
        @event.Revision.ShouldBe(5);
        @event.IsDeleted.ShouldBeFalse();
        @event.Epoch.ShouldBe(epoch);
        @event.Data.ShouldBe(new TestItemData(item.Id, "released"));
        item.Revision.ShouldBe(5);
    }

    [Fact]
    public async Task SaveChanges_When_EpochRowMissing_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        await using var context = CreateContext();
        context.Items.Add(new TestItem { Id = Guid.NewGuid(), Name = "first" });

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        // Assert
        exception.Message.ShouldContain("sync_epoch");
    }

    [Fact]
    public async Task AddSyncSource_When_Called_Then_RegistersInterceptorEpochCacheAndSyncOutbox()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddDbContext<SyncTestDbContext>(options => options.UseInMemoryDatabase(_databaseName));

        // Act
        services.AddSyncSource<SyncTestDbContext>();

        // Assert
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<SyncInterceptor>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<ISyncOutbox>().ShouldBeOfType<DbContextSyncOutbox>();
        scope.ServiceProvider.GetRequiredService<SyncEpochCache>().ShouldBeSameAs(provider.GetRequiredService<SyncEpochCache>());
    }

    private SyncTestDbContext CreateContext()
        => new(SyncTestDbContext.Options(
            _databaseName,
            new SyncInterceptor(_epochCache, TimeProvider.System),
            new OutboxInterceptor(_signal)));

    private SyncTestDbContext CreateCheckContext()
        => new(SyncTestDbContext.Options(_databaseName));

    private DbContextSyncOutbox CreateSyncOutbox(SyncTestDbContext context)
        => new(context, _epochCache, TimeProvider.System);

    private async Task<Guid> EnsureEpochAsync()
    {
        await using var context = CreateContext();
        return await _epochCache.EnsureAsync(context, CancellationToken.None);
    }

    private async Task<Guid> AddItemAsync(string name)
    {
        var item = new TestItem { Id = Guid.NewGuid(), Name = name };
        await using var context = CreateContext();
        context.Items.Add(item);
        await context.SaveChangesAsync();
        return item.Id;
    }

    private async Task<List<SyncEvent<TestItemData>>> ReadSyncEventsAsync()
    {
        await using var check = CreateCheckContext();
        var rows = await check.OutboxMessages.ToListAsync();

        return [.. rows.Select(r => r.Deserialize()).OfType<SyncEvent<TestItemData>>().OrderBy(e => e.Revision)];
    }
}
