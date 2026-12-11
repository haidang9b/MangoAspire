using Mango.Infrastructure.Sync;

namespace Mango.Infrastructure.Tests.Sync;

public class SyncEventHandlerTests
{
    private static readonly Guid Epoch = Guid.NewGuid();

    private readonly string _databaseName = Guid.NewGuid().ToString();

    private readonly TestItemReplicaMapper _mapper = new();

    [Theory]
    [InlineData(4L)]
    [InlineData(5L)]
    public async Task HandleAsync_When_SameEpochLowerOrEqualRevision_Then_ChangesNothing(long revision)
    {
        // Arrange
        var id = await SeedAsync(new TestItemReplica { Name = "current", SourceEpoch = Epoch, SourceRevision = 5 });

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, revision, false, new TestItemData(id, "older")));

        // Assert
        _mapper.Calls.ShouldBeEmpty();
        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("current");
        replica.SourceRevision.ShouldBe(5);
        replica.SourceEpoch.ShouldBe(Epoch);
    }

    [Fact]
    public async Task HandleAsync_When_SameEpochHigherRevision_Then_Applies()
    {
        // Arrange
        var id = await SeedAsync(new TestItemReplica { Name = "current", SourceEpoch = Epoch, SourceRevision = 5 });

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 6, false, new TestItemData(id, "newer")));

        // Assert
        _mapper.Calls.ShouldHaveSingleItem().IsNew.ShouldBeFalse();
        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("newer");
        replica.SourceRevision.ShouldBe(6);
        replica.SourceEpoch.ShouldBe(Epoch);
        replica.IsDeleted.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_ReplicaHasNoRevision_Then_Applies(bool hasEpoch)
    {
        // Arrange - a row filled before revisions (and possibly epochs) existed.
        var id = await SeedAsync(new TestItemReplica { Name = "legacy", SourceEpoch = hasEpoch ? Epoch : null, SourceRevision = null });

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 1, false, new TestItemData(id, "synced")));

        // Assert
        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("synced");
        replica.SourceRevision.ShouldBe(1);
        replica.SourceEpoch.ShouldBe(Epoch);
    }

    [Fact]
    public async Task HandleAsync_When_EpochDiffers_Then_AppliesWhateverRevisionAndAdoptsEpoch()
    {
        // Arrange - the source database was recreated, so its revisions started again.
        var id = await SeedAsync(new TestItemReplica { Name = "old history", SourceEpoch = Epoch, SourceRevision = 9 });
        var newEpoch = Guid.NewGuid();

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(newEpoch, 1, false, new TestItemData(id, "new history")));

        // Assert
        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("new history");
        replica.SourceRevision.ShouldBe(1);
        replica.SourceEpoch.ShouldBe(newEpoch);

        // The adopted epoch now orders the source's events again.
        await HandleAsync(new SyncEvent<TestItemData>(newEpoch, 1, false, new TestItemData(id, "redelivered")));
        (await ReadReplicaAsync(id)).Name.ShouldBe("new history");
    }

    [Fact]
    public async Task HandleAsync_When_DeleteForKnownRow_Then_Tombstones()
    {
        // Arrange
        var id = await SeedAsync(new TestItemReplica { Name = "live", SourceEpoch = Epoch, SourceRevision = 2 });

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 3, true, new TestItemData(id, "last state")));

        // Assert
        var replica = await ReadReplicaAsync(id);
        replica.IsDeleted.ShouldBeTrue();
        replica.SourceRevision.ShouldBe(3);
        replica.Name.ShouldBe("last state");

        await using var check = CreateContext();
        (await check.Items.AnyAsync(r => r.Id == id)).ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_DeleteForUnknownRow_Then_CreatesTombstone()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 3, true, new TestItemData(id, "last state")));

        // Assert
        var call = _mapper.Calls.ShouldHaveSingleItem();
        call.IsNew.ShouldBeTrue();
        call.IsDeleted.ShouldBeTrue();
        var replica = await ReadReplicaAsync(id);
        replica.IsDeleted.ShouldBeTrue();
        replica.SourceRevision.ShouldBe(3);
        replica.SourceEpoch.ShouldBe(Epoch);
        replica.Name.ShouldBe("last state");

        // An older upsert delivered late cannot bring the row back.
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 2, false, new TestItemData(id, "older")));
        (await ReadReplicaAsync(id)).IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_LiveEventAfterTombstone_Then_ClearsTombstone()
    {
        // Arrange - the tombstone is hidden by the replica's query filter.
        var id = await SeedAsync(new TestItemReplica { Name = "deleted", SourceEpoch = Epoch, SourceRevision = 3, IsDeleted = true });

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 4, false, new TestItemData(id, "restored")));

        // Assert
        _mapper.Calls.ShouldHaveSingleItem().IsNew.ShouldBeFalse();
        var replica = await ReadReplicaAsync(id);
        replica.IsDeleted.ShouldBeFalse();
        replica.SourceRevision.ShouldBe(4);
        replica.Name.ShouldBe("restored");

        await using var check = CreateContext();
        (await check.Items.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_MapperRuns_Then_ReplicaCarriesTheEventsDeleteFlag(bool isDeleted)
    {
        // Arrange - a mapper with side effects (ChatAgent's vector index) must tell a tombstone from a
        // live row, so the replica holds the opposite flag and the mapper must see the event's.
        var id = await SeedAsync(new TestItemReplica { Name = "current", SourceEpoch = Epoch, SourceRevision = 1, IsDeleted = !isDeleted });

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 2, isDeleted, new TestItemData(id, "changed")));

        // Assert
        _mapper.Calls.ShouldHaveSingleItem().IsDeleted.ShouldBe(isDeleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_MapperFlipsIsDeleted_Then_TheEventsFlagWins(bool isDeleted)
    {
        // Arrange
        var id = await SeedAsync(new TestItemReplica { Name = "current", SourceEpoch = Epoch, SourceRevision = 1, IsDeleted = !isDeleted });
        _mapper.FlipIsDeleted = true;

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 2, isDeleted, new TestItemData(id, "changed")));

        // Assert
        (await ReadReplicaAsync(id)).IsDeleted.ShouldBe(isDeleted);
    }

    [Fact]
    public async Task HandleAsync_When_TheConsumerIsStopping_Then_StopsWithoutWriting()
    {
        // Arrange
        var id = await SeedAsync(new TestItemReplica { Name = "current", SourceEpoch = Epoch, SourceRevision = 1 });
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        await Should.ThrowAsync<OperationCanceledException>(
            () => HandleAsync(new SyncEvent<TestItemData>(Epoch, 2, false, new TestItemData(id, "changed")), cts.Token));

        // Assert
        _mapper.Calls.ShouldBeEmpty();
        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("current");
        replica.SourceRevision.ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_ReplicaMissingAndRevisionZero_Then_Creates()
    {
        // Arrange - a row the source held before it had a revision column.
        var id = Guid.NewGuid();

        // Act
        await HandleAsync(new SyncEvent<TestItemData>(Epoch, 0, false, new TestItemData(id, "seeded")));

        // Assert
        var call = _mapper.Calls.ShouldHaveSingleItem();
        call.IsNew.ShouldBeTrue();
        call.ReplicaId.ShouldBe(id);

        var replica = await ReadReplicaAsync(id);
        replica.Name.ShouldBe("seeded");
        replica.SourceRevision.ShouldBe(0);
        replica.SourceEpoch.ShouldBe(Epoch);
        replica.IsDeleted.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_MapperThrows_Then_ReplicaIsNotSaved(bool replicaExists)
    {
        // Arrange
        var id = replicaExists
            ? await SeedAsync(new TestItemReplica { Name = "current", SourceEpoch = Epoch, SourceRevision = 1 })
            : Guid.NewGuid();
        _mapper.ThrowAfterApplying = true;

        // Act
        await Should.ThrowAsync<InvalidOperationException>(
            () => HandleAsync(new SyncEvent<TestItemData>(Epoch, 2, true, new TestItemData(id, "changed"))));

        // Assert
        await using var check = CreateContext();
        var replica = await check.Items.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id);

        if (replicaExists)
        {
            replica.ShouldNotBeNull();
            replica.Name.ShouldBe("current");
            replica.SourceRevision.ShouldBe(1);
            replica.IsDeleted.ShouldBeFalse();
        }
        else
        {
            replica.ShouldBeNull();
        }
    }

    private SyncReplicaTestDbContext CreateContext() => new(SyncReplicaTestDbContext.Options(_databaseName));

    private async Task HandleAsync(SyncEvent<TestItemData> @event, CancellationToken cancellationToken = default)
    {
        // A fresh context per message, as the consumer's per-message scope gives.
        await using var context = CreateContext();
        var handler = new SyncEventHandler<TestItemData, TestItemReplica, Guid, TestItemReplicaMapper, SyncReplicaTestDbContext>(
            context, _mapper, NullLogger<SyncEventHandler<TestItemData, TestItemReplica, Guid, TestItemReplicaMapper, SyncReplicaTestDbContext>>.Instance);

        await handler.HandleAsync(@event, cancellationToken);
    }

    private async Task<Guid> SeedAsync(TestItemReplica replica)
    {
        replica.Id = Guid.NewGuid();
        await using var context = CreateContext();
        context.Items.Add(replica);
        await context.SaveChangesAsync();
        return replica.Id;
    }

    private async Task<TestItemReplica> ReadReplicaAsync(Guid id)
    {
        await using var context = CreateContext();
        return await context.Items.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == id);
    }
}
