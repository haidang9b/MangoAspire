using Mango.Infrastructure.Sync;

namespace Mango.Infrastructure.Tests.Sync;

/// <summary>
/// AC-16: a test-only source and a test-only replica, wired only with the framework (an
/// <see cref="ISyncSource{TData}"/>, a replica, a mapper and one <c>AddSync</c> line).
/// </summary>
public class SyncRoundTripTests
{
    private readonly string _sourceDatabase = Guid.NewGuid().ToString();

    private readonly string _replicaDatabase = Guid.NewGuid().ToString();

    private readonly SyncEpochCache _epochCache = new();

    // The outbox rows already delivered to the consumer.
    private readonly HashSet<Guid> _delivered = [];

    [Fact]
    public async Task RoundTrip_When_TestItemAddedChangedRemoved_Then_ReplicaFollows()
    {
        // Arrange
        await using var consumer = BuildConsumer();
        var epoch = await EnsureEpochAsync();
        var id = Guid.NewGuid();

        // Act - added
        await using (var source = CreateSourceContext())
        {
            source.Items.Add(new TestItem { Id = id, Name = "first" });
            await source.SaveChangesAsync();
        }

        // Assert - created
        (await DeliverNewEventsAsync(consumer)).ShouldBe(1);
        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("first");
        replica.SourceRevision.ShouldBe(1);
        replica.SourceEpoch.ShouldBe(epoch);
        replica.IsDeleted.ShouldBeFalse();

        // Act - changed
        await using (var source = CreateSourceContext())
        {
            (await source.Items.SingleAsync()).Name = "renamed";
            await source.SaveChangesAsync();
        }

        // Assert - updated
        (await DeliverNewEventsAsync(consumer)).ShouldBe(1);
        replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("renamed");
        replica.SourceRevision.ShouldBe(2);

        // Act - saved unchanged
        await using (var source = CreateSourceContext())
        {
            (await source.Items.SingleAsync()).Name = "renamed";
            await source.SaveChangesAsync();
        }

        // Assert - nothing published
        (await DeliverNewEventsAsync(consumer)).ShouldBe(0);

        // Act - removed
        await using (var source = CreateSourceContext())
        {
            source.Items.Remove(await source.Items.SingleAsync());
            await source.SaveChangesAsync();
        }

        // Assert - tombstoned
        (await DeliverNewEventsAsync(consumer)).ShouldBe(1);
        replica = await ReadReplicaAsync(id);
        replica.IsDeleted.ShouldBeTrue();
        replica.SourceRevision.ShouldBe(3);
        replica.Name.ShouldBe("renamed");

        // Act - every event delivered again, as outbox retries may
        _delivered.Clear();

        // Assert - nothing moves backwards
        (await DeliverNewEventsAsync(consumer)).ShouldBe(3);
        replica = await ReadReplicaAsync(id);
        replica.IsDeleted.ShouldBeTrue();
        replica.SourceRevision.ShouldBe(3);
        replica.Name.ShouldBe("renamed");
    }

    /// <summary>The consumer service: its replica context and one <c>AddSync</c> line.</summary>
    private ServiceProvider BuildConsumer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SyncReplicaTestDbContext>(options => options.UseInMemoryDatabase(_replicaDatabase));

        var builder = new Mock<IEventBusBuilder>();
        builder.SetupGet(b => b.Services).Returns(services);
        builder.Object.AddSync<TestItemData, TestItemReplica, Guid, TestItemReplicaMapper, SyncReplicaTestDbContext>("source.events");

        return services.BuildServiceProvider(validateScopes: true);
    }

    /// <summary>
    /// Deserializes each outbox row not delivered yet and dispatches it as the event bus does: one
    /// scope per message, the handler keyed by event type. Returns how many were delivered.
    /// </summary>
    private async Task<int> DeliverNewEventsAsync(ServiceProvider consumer)
    {
        await using var check = CreateSourceCheckContext();
        var rows = (await check.OutboxMessages.AsNoTracking().ToListAsync())
            .Where(r => !_delivered.Contains(r.Id))
            .ToList();

        var events = rows.Select(r => r.Deserialize()).Cast<SyncEvent<TestItemData>>().OrderBy(e => e.Revision).ToList();

        foreach (var @event in events)
        {
            await using var scope = consumer.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventHandler>(@event.GetType());
            await handler.HandleAsync(@event, CancellationToken.None);
        }

        _delivered.UnionWith(rows.Select(r => r.Id));

        return events.Count;
    }

    private SyncTestDbContext CreateSourceContext()
        => new(SyncTestDbContext.Options(_sourceDatabase, new SyncInterceptor(_epochCache, TimeProvider.System)));

    private SyncTestDbContext CreateSourceCheckContext()
        => new(SyncTestDbContext.Options(_sourceDatabase));

    private async Task<Guid> EnsureEpochAsync()
    {
        await using var context = CreateSourceCheckContext();
        return await _epochCache.EnsureAsync(context, CancellationToken.None);
    }

    private async Task<TestItemReplica> ReadReplicaAsync(Guid id)
    {
        await using var context = new SyncReplicaTestDbContext(SyncReplicaTestDbContext.Options(_replicaDatabase));
        return await context.Items.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == id);
    }
}
