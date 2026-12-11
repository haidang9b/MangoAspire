using Mango.Infrastructure.Sync;

namespace Mango.Infrastructure.Tests.Sync;

public class SyncSnapshotPublisherTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    private readonly SyncEpochCache _epochCache = new();

    [Fact]
    public async Task PublishAsync_When_RowsExist_Then_OneEventPerRowAtCurrentRevision()
    {
        // Arrange
        var epoch = await SeedEpochAsync();
        var live = new TestItem { Id = Guid.NewGuid(), Name = "live", Revision = 3 };
        var deleted = new TestItem { Id = Guid.NewGuid(), Name = "gone", Revision = 7, IsDeleted = true };
        await SeedAsync(live, deleted);
        await using var context = CreateContext();

        // Act
        var count = await CreatePublisher(context).PublishAsync(null, CancellationToken.None);

        // Assert
        count.ShouldBe(2);
        var events = await ReadEventsAsync<TestItemData>();
        events.Count.ShouldBe(2);
        events.ShouldAllBe(e => e.Epoch == epoch);
        var liveEvent = events.Single(e => e.Data.Id == live.Id);
        liveEvent.Revision.ShouldBe(3);
        liveEvent.IsDeleted.ShouldBeFalse();
        liveEvent.Data.ShouldBe(new TestItemData(live.Id, "live"));
        var deletedEvent = events.Single(e => e.Data.Id == deleted.Id);
        deletedEvent.Revision.ShouldBe(7);
        deletedEvent.IsDeleted.ShouldBeTrue();

        await using var check = CreateCheckContext();
        var revisions = await check.Items.IgnoreQueryFilters().OrderBy(i => i.Revision).Select(i => i.Revision).ToListAsync();
        revisions.ShouldBe([3L, 7L]);
    }

    [Fact]
    public async Task PublishAsync_When_DataTypesGiven_Then_OnlyThoseTypes()
    {
        // Arrange
        await SeedEpochAsync();
        await SeedAsync(new TestItem { Id = Guid.NewGuid(), Name = "item", Revision = 1 });
        await using (var seed = CreateCheckContext())
        {
            seed.Notes.Add(new TestNote { Id = Guid.NewGuid(), Text = "note", Revision = 1 });
            await seed.SaveChangesAsync();
        }

        await using var context = CreateContext();

        // Act
        var count = await CreatePublisher(context).PublishAsync([nameof(TestNoteData)], CancellationToken.None);

        // Assert
        count.ShouldBe(1);
        (await ReadEventsAsync<TestNoteData>()).ShouldHaveSingleItem();
        (await ReadEventsAsync<TestItemData>()).ShouldBeEmpty();
    }

    private SyncSnapshotPublisher<SyncTestDbContext> CreatePublisher(SyncTestDbContext context)
        => new(context, _epochCache, TimeProvider.System);

    private SyncTestDbContext CreateContext()
        => new(SyncTestDbContext.Options(_databaseName, new SyncInterceptor(_epochCache, TimeProvider.System)));

    private SyncTestDbContext CreateCheckContext()
        => new(SyncTestDbContext.Options(_databaseName));

    private async Task<Guid> SeedEpochAsync()
    {
        await using var context = CreateCheckContext();
        return await _epochCache.EnsureAsync(context, CancellationToken.None);
    }

    private async Task SeedAsync(params TestItem[] items)
    {
        await using var context = CreateCheckContext();
        context.Items.AddRange(items);
        await context.SaveChangesAsync();
    }

    private async Task<List<SyncEvent<TData>>> ReadEventsAsync<TData>() where TData : class, ISyncData
    {
        await using var check = CreateCheckContext();
        var rows = await check.OutboxMessages.ToListAsync();

        return [.. rows.Select(r => r.Deserialize()).OfType<SyncEvent<TData>>()];
    }
}
