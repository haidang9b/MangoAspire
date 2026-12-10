using Mango.Infrastructure.Sync;

namespace Mango.Infrastructure.Tests.Sync;

public class SyncSnapshotRequestedEventHandlerTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    private readonly SyncEpochCache _epochCache = new();

    [Fact]
    public async Task HandleAsync_When_RequestNamesOwnedType_Then_PublishesSnapshot()
    {
        // Arrange
        await SeedAsync();
        await using var context = CreateContext();
        var handler = CreateHandler(context);

        // Act
        await handler.HandleAsync(new SyncSnapshotRequestedEvent("orders", [nameof(TestItemData)]), CancellationToken.None);

        // Assert
        await using var check = CreateCheckContext();
        var events = (await check.OutboxMessages.ToListAsync()).Select(r => r.Deserialize()).OfType<SyncEvent<TestItemData>>().ToList();
        events.ShouldHaveSingleItem().Revision.ShouldBe(4);
    }

    [Fact]
    public async Task HandleAsync_When_RequestNamesOnlyUnknownTypes_Then_PublishesNothing()
    {
        // Arrange
        await SeedAsync();
        await using var context = CreateContext();
        var handler = CreateHandler(context);

        // Act
        await handler.HandleAsync(new SyncSnapshotRequestedEvent("orders", ["ProductData"]), CancellationToken.None);

        // Assert
        await using var check = CreateCheckContext();
        (await check.OutboxMessages.CountAsync()).ShouldBe(0);
    }

    private SyncSnapshotRequestedEventHandler<SyncTestDbContext> CreateHandler(SyncTestDbContext context)
        => new(new SyncSnapshotPublisher<SyncTestDbContext>(context, _epochCache, TimeProvider.System));

    private SyncTestDbContext CreateContext()
        => new(SyncTestDbContext.Options(_databaseName, new SyncInterceptor(_epochCache, TimeProvider.System)));

    private SyncTestDbContext CreateCheckContext()
        => new(SyncTestDbContext.Options(_databaseName));

    private async Task SeedAsync()
    {
        await using var context = CreateCheckContext();
        await _epochCache.EnsureAsync(context, CancellationToken.None);
        context.Items.Add(new TestItem { Id = Guid.NewGuid(), Name = "item", Revision = 4 });
        await context.SaveChangesAsync();
    }
}
