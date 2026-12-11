using EventBus.Events;
using Mango.Events.Catalog;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Products;

public class ReserveProductStockTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly ProductDbContext _dbContext;
    private readonly Mock<IOutbox> _outboxMock;
    private readonly ILogger<ReserveProductStock.Handler> _logger;
    private readonly DbContextOptions<ProductDbContext> _options;

    // A fresh cache per test, so no test sees another's epoch.
    private readonly SyncEpochCache _epochCache = new();

    public ReserveProductStockTests()
    {
        _options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .Options;
        _dbContext = new ProductDbContext(_options);
        _outboxMock = new Mock<IOutbox>();
        _logger = NullLogger<ReserveProductStock.Handler>.Instance;
    }

    /// <summary>A context on this test's in-memory store; contexts share the data.</summary>
    private ProductDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .AddInterceptors(interceptors)
            .Options;
        return new ProductDbContext(options);
    }

    private async Task<Guid> SeedProductAsync(int availableStock)
    {
        var productId = Guid.NewGuid();
        _dbContext.Products.Add(new Product
        {
            Id = productId,
            Name = "P1",
            Description = "D1",
            CategoryName = "C1",
            ImageUrl = "I1",
            AvailableStock = availableStock
        });
        await _dbContext.SaveChangesAsync();
        return productId;
    }

    /// <summary>Another checkout committing its reservation of the same product.</summary>
    private async Task TakeStockAsync(Guid productId, int quantity)
    {
        await using var otherCheckout = CreateDbContext();
        var product = await otherCheckout.Products.SingleAsync(p => p.Id == productId);
        product.AvailableStock -= quantity;
        await otherCheckout.SaveChangesAsync();
    }

    private async Task<int> ReadStockAsync(Guid productId)
    {
        await using var reader = CreateDbContext();
        return await reader.Products.Where(p => p.Id == productId).Select(p => p.AvailableStock).SingleAsync();
    }

    /// <summary>Every event the handler wrote to the outbox, in the store (not just tracked).</summary>
    private async Task<List<object>> ReadOutboxEventsAsync()
    {
        await using var reader = CreateDbContext();
        var rows = await reader.Set<OutboxMessage>().ToListAsync();
        return rows.Select(r => r.Deserialize()).ToList();
    }

    /// <summary>
    /// A handler context with the interceptors in Products.API's order (sync, then outbox), after the
    /// epoch is read; <paramref name="interceptors"/> run after them, as the database would.
    /// </summary>
    private async Task<ProductDbContext> CreateSyncDbContextAsync(params IInterceptor[] interceptors)
    {
        await using (var epochContext = CreateDbContext())
        {
            await _epochCache.EnsureAsync(epochContext);
        }

        return CreateDbContext([new SyncInterceptor(_epochCache, TimeProvider.System), new OutboxInterceptor(new OutboxSignal()), .. interceptors]);
    }

    /// <summary>An admin delete, which the sync interceptor turns into a soft delete: the row stays.</summary>
    private async Task SoftDeleteProductAsync(Guid productId)
    {
        await using (var admin = await CreateSyncDbContextAsync())
        {
            admin.Products.Remove(await admin.Products.SingleAsync(p => p.Id == productId));
            await admin.SaveChangesAsync();
        }

        await using var reader = CreateDbContext();
        (await reader.Products.IgnoreQueryFilters().SingleAsync(p => p.Id == productId)).IsDeleted.ShouldBeTrue();
    }

    private async Task<long> ReadRevisionAsync(Guid productId)
    {
        await using var reader = CreateDbContext();
        return await reader.Products.Where(p => p.Id == productId).Select(p => p.Revision).SingleAsync();
    }

    private static ReserveProductStock.Command CreateCommand(Guid correlationId, Guid productId, int quantity) => new()
    {
        CorrelationId = correlationId,
        Items = [new ReserveProductStock.Command.StockItem(productId, quantity)]
    };

    /// <summary>
    /// Fails the first save with a transient-looking error before anything is written, as a dropped
    /// connection would; the execution strategy then re-runs the handler on the same context.
    /// </summary>
    private sealed class TransientSaveFailureInterceptor : SaveChangesInterceptor
    {
        private bool _failed;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (_failed)
            {
                return ValueTask.FromResult(result);
            }

            _failed = true;
            throw new TimeoutException("Simulated transient failure while saving.");
        }
    }

    [Fact]
    public async Task HandleAsync_When_ReRunOnSameContextAfterTransientSaveFailure_Then_DecrementsStockOnce()
    {
        // Arrange: a re-run of this handler on the same DbContext, which still tracks the product the
        // failed run decremented. In production TxBehavior covers this (it rolls the attempt back and
        // clears the change tracker before retrying); the handler's Product detach is extra defence,
        // tested here without TxBehavior.
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        await using var handlerContext = CreateDbContext(new TransientSaveFailureInterceptor());
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);
        var command = CreateCommand(correlationId, productId, 4);
        await Should.ThrowAsync<TimeoutException>(() => handler.HandleAsync(command, CancellationToken.None));

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        (await ReadStockAsync(productId)).ShouldBe(6); // 10 - 4 once, not 10 - 4 - 4
        var @event = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem();
        @event.ShouldBeOfType<StockReservedEvent>().CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_StockReserved_Then_CommitsEventWithTheStockChange()
    {
        // Arrange - the real outbox over the context the handler saves.
        var correlationId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        _dbContext.Products.Add(new Product
        {
            Id = productId,
            Name = "P1",
            Description = "D1",
            CategoryName = "C1",
            ImageUrl = "I1",
            AvailableStock = 10
        });
        await _dbContext.SaveChangesAsync();

        var handler = new ReserveProductStock.Handler(_dbContext, new DbContextOutbox(_dbContext), _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = [new(productId, 4)]
        };

        // Act
        await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        await using var check = new ProductDbContext(_options);
        (await check.Products.SingleAsync(p => p.Id == productId)).AvailableStock.ShouldBe(6);
        var row = await check.Set<OutboxMessage>().SingleAsync();
        row.Deserialize().ShouldBeOfType<StockReservedEvent>().CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_ProductMissing_Then_SavesFailedEventToOutbox()
    {
        // Arrange - the failure path changes no stock, so the handler must save the event itself.
        var correlationId = Guid.NewGuid();
        var handler = new ReserveProductStock.Handler(_dbContext, new DbContextOutbox(_dbContext), _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = [new(Guid.NewGuid(), 1)]
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        await using var check = new ProductDbContext(_options);
        var row = await check.Set<OutboxMessage>().SingleAsync();
        row.Deserialize().ShouldBeOfType<StockReservationFailedEvent>().CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_StockAvailable_Then_DecreasesStockAndPublishesEvent()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var product = new Product
        {
            Id = productId,
            Name = "P1",
            Description = "D1",
            CategoryName = "C1",
            ImageUrl = "I1",
            AvailableStock = 10
        };
        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync();

        var handler = new ReserveProductStock.Handler(_dbContext, _outboxMock.Object, _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = new List<ReserveProductStock.Command.StockItem>
            {
                new(productId, 4)
            }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeTrue();

        var updatedProduct = await _dbContext.Products.FindAsync(productId);
        updatedProduct!.AvailableStock.ShouldBe(6);

        _outboxMock.Verify(x => x.EnqueueAsync(It.Is<StockReservedEvent>(e => e.CorrelationId == correlationId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_StockInsufficient_Then_ReturnsErrorAndPublishesFailedEvent()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var product = new Product
        {
            Id = productId,
            Name = "P1",
            Description = "D1",
            CategoryName = "C1",
            ImageUrl = "I1",
            AvailableStock = 2
        };
        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync();

        var handler = new ReserveProductStock.Handler(_dbContext, _outboxMock.Object, _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = new List<ReserveProductStock.Command.StockItem>
            {
                new(productId, 5)
            }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeFalse();
        result.IsError.ShouldBeTrue();

        _outboxMock.Verify(x => x.EnqueueAsync(It.Is<StockReservationFailedEvent>(e => e.CorrelationId == correlationId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_ProductListedTwice_Then_ReservesTheSummedQuantityOnce()
    {
        // Arrange - two cart lines for one product (two adds can race). This used to throw on the
        // duplicate dictionary key, dead-letter the command and leave the saga waiting for ever.
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var handler = new ReserveProductStock.Handler(_dbContext, _outboxMock.Object, _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = [new(productId, 2), new(productId, 3)]
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        (await ReadStockAsync(productId)).ShouldBe(5);
        _outboxMock.Verify(x => x.EnqueueAsync(It.Is<StockReservedEvent>(e => e.CorrelationId == correlationId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task HandleAsync_When_QuantityNotPositive_Then_PublishesFailedEventAndKeepsStock(int quantity)
    {
        // Arrange - answered with a failure event rather than a validation error, so the saga
        // cancels the order instead of never hearing back.
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var otherProductId = await SeedProductAsync(availableStock: 10);
        var handler = new ReserveProductStock.Handler(_dbContext, new DbContextOutbox(_dbContext), _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = [new(otherProductId, 1), new(productId, quantity)]
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        (await ReadStockAsync(productId)).ShouldBe(10);
        (await ReadStockAsync(otherProductId)).ShouldBe(10);
        var failed = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem().ShouldBeOfType<StockReservationFailedEvent>();
        failed.CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_NoItems_Then_PublishesFailedEvent()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var handler = new ReserveProductStock.Handler(_dbContext, new DbContextOutbox(_dbContext), _logger);
        var command = new ReserveProductStock.Command { CorrelationId = correlationId, Items = [] };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        var failed = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem().ShouldBeOfType<StockReservationFailedEvent>();
        failed.CorrelationId.ShouldBe(correlationId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_When_ItemsEmptyOrNotPositive_Then_LeavesThemToHandler(bool emptyItems)
    {
        // Arrange - only a missing CorrelationId (no saga to tell) is a validation error.
        var validator = new ReserveProductStock.Validator();
        var command = new ReserveProductStock.Command
        {
            CorrelationId = Guid.NewGuid(),
            Items = emptyItems ? [] : [new(Guid.NewGuid(), 0)]
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_ConcurrentReservationLeavesEnoughStock_Then_RetriesAndReservesFromFreshStock()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, () => TakeStockAsync(productId, 3));
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(1);
        (await ReadStockAsync(productId)).ShouldBe(3); // 10 - 3 (concurrent) - 4 (ours), not 10 - 4
        // One event for the attempt that succeeded; the conflicting attempt left no outbox row.
        var @event = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem();
        @event.ShouldBeOfType<StockReservedEvent>().CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_ConcurrentReservationTakesLastUnit_Then_PublishesFailedEventAndDoesNotOversell()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 1);
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, () => TakeStockAsync(productId, 1));
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 1), CancellationToken.None);

        // Assert
        result.Data.ShouldBeFalse();
        result.IsError.ShouldBeTrue();
        (await ReadStockAsync(productId)).ShouldBe(0);
        var @event = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem();
        @event.ShouldBeOfType<StockReservationFailedEvent>().CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_ConflictPersistsOnEveryAttempt_Then_PublishesFailedEventAfterMaxAttempts()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: int.MaxValue);
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert
        result.Data.ShouldBeFalse();
        result.IsError.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(ReserveProductStock.Handler.MaxAttempts);
        // The failure event is saved through this same context; a stale decrement left tracked here
        // would be written with it (and, on Postgres, conflict again).
        (await ReadStockAsync(productId)).ShouldBe(10);
        handlerContext.ChangeTracker.HasChanges().ShouldBeFalse();
        // Exactly one event: the failure, written once after the last attempt.
        var @event = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem();
        @event.ShouldBeOfType<StockReservationFailedEvent>().CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_Reserved_Then_OneSyncEventPerProductWithStockReserved()
    {
        // Arrange - seeded without the sync interceptor, so at revision 0 like HasData rows.
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var otherProductId = await SeedProductAsync(availableStock: 5);
        await using var handlerContext = await CreateSyncDbContextAsync();
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);
        var command = new ReserveProductStock.Command
        {
            CorrelationId = correlationId,
            Items = [new(productId, 4), new(otherProductId, 2)]
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var events = await ReadOutboxEventsAsync();
        events.OfType<StockReservedEvent>().ShouldHaveSingleItem().CorrelationId.ShouldBe(correlationId);

        var syncEvents = events.OfType<SyncEvent<ProductData>>().ToList();
        syncEvents.Count.ShouldBe(2);
        var reserved = syncEvents.Where(e => e.Data.Id == productId).ShouldHaveSingleItem();
        reserved.Revision.ShouldBe(1);
        reserved.IsDeleted.ShouldBeFalse();
        reserved.Data.AvailableStock.ShouldBe(6);
        var otherReserved = syncEvents.Where(e => e.Data.Id == otherProductId).ShouldHaveSingleItem();
        otherReserved.Revision.ShouldBe(1);
        otherReserved.Data.AvailableStock.ShouldBe(3);

        (await ReadRevisionAsync(productId)).ShouldBe(1);
        (await ReadRevisionAsync(otherProductId)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_RetriedAfterConflict_Then_OneSyncEventPerProduct()
    {
        // Arrange - the first attempt's save fails after the sync interceptor wrote its event, as a
        // stale xmin would; the retry saves the same context.
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, () => TakeStockAsync(productId, 3));
        await using var handlerContext = await CreateSyncDbContextAsync(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert - one event, with the stock the retry reserved, not also the failed attempt's 10 - 4.
        result.Data.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(1);
        var events = await ReadOutboxEventsAsync();
        var synced = events.OfType<SyncEvent<ProductData>>().ShouldHaveSingleItem();
        synced.Data.AvailableStock.ShouldBe(3); // 10 - 3 (concurrent) - 4 (ours)
        synced.Revision.ShouldBe(1);
        events.OfType<StockReservedEvent>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task HandleAsync_When_GivesUp_Then_NoSyncEventCommitted()
    {
        // Arrange - every attempt conflicts; the give-up path saves the same context for the failure event.
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: int.MaxValue);
        await using var handlerContext = await CreateSyncDbContextAsync(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(ReserveProductStock.Handler.MaxAttempts);
        var @event = (await ReadOutboxEventsAsync()).ShouldHaveSingleItem();
        @event.ShouldBeOfType<StockReservationFailedEvent>().CorrelationId.ShouldBe(correlationId);
        (await ReadStockAsync(productId)).ShouldBe(10);
        (await ReadRevisionAsync(productId)).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_ProductSoftDeleted_Then_FailsAsNotFound()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        await SoftDeleteProductAsync(productId);
        await using var handlerContext = await CreateSyncDbContextAsync();
        var handler = new ReserveProductStock.Handler(handlerContext, new DbContextOutbox(handlerContext), _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe($"Products not found: {productId}");
        var events = await ReadOutboxEventsAsync();
        events.OfType<StockReservationFailedEvent>().ShouldHaveSingleItem().CorrelationId.ShouldBe(correlationId);
        events.OfType<SyncEvent<ProductData>>().ShouldHaveSingleItem().IsDeleted.ShouldBeTrue(); // the delete's only
    }
}
