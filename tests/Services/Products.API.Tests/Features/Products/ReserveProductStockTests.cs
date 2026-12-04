using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Products;

public class ReserveProductStockTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly ProductDbContext _dbContext;
    private readonly Mock<IEventBus> _eventBusMock;
    private readonly ILogger<ReserveProductStock.Handler> _logger;

    public ReserveProductStockTests()
    {
        _dbContext = CreateDbContext();
        _eventBusMock = new Mock<IEventBus>();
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

    private static ReserveProductStock.Command CreateCommand(Guid correlationId, Guid productId, int quantity) => new()
    {
        CorrelationId = correlationId,
        Items = [new ReserveProductStock.Command.StockItem(productId, quantity)]
    };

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

        var handler = new ReserveProductStock.Handler(_dbContext, _eventBusMock.Object, _logger);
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

        _eventBusMock.Verify(x => x.PublishAsync(It.Is<StockReservedEvent>(e => e.CorrelationId == correlationId)), Times.Once);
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

        var handler = new ReserveProductStock.Handler(_dbContext, _eventBusMock.Object, _logger);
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

        _eventBusMock.Verify(x => x.PublishAsync(It.Is<StockReservationFailedEvent>(e => e.CorrelationId == correlationId)), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_ConcurrentReservationLeavesEnoughStock_Then_RetriesAndReservesFromFreshStock()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, () => TakeStockAsync(productId, 3));
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, _eventBusMock.Object, _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(1);
        (await ReadStockAsync(productId)).ShouldBe(3); // 10 - 3 (concurrent) - 4 (ours), not 10 - 4
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<StockReservedEvent>(e => e.CorrelationId == correlationId)), Times.Once);
        _eventBusMock.Verify(x => x.PublishAsync(It.IsAny<StockReservationFailedEvent>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_When_ConcurrentReservationTakesLastUnit_Then_PublishesFailedEventAndDoesNotOversell()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 1);
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, () => TakeStockAsync(productId, 1));
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, _eventBusMock.Object, _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 1), CancellationToken.None);

        // Assert
        result.Data.ShouldBeFalse();
        result.IsError.ShouldBeTrue();
        (await ReadStockAsync(productId)).ShouldBe(0);
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<StockReservationFailedEvent>(e => e.CorrelationId == correlationId)), Times.Once);
        _eventBusMock.Verify(x => x.PublishAsync(It.IsAny<StockReservedEvent>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_When_ConflictPersistsOnEveryAttempt_Then_PublishesFailedEventAfterMaxAttempts()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: int.MaxValue);
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReserveProductStock.Handler(handlerContext, _eventBusMock.Object, _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(correlationId, productId, 4), CancellationToken.None);

        // Assert
        result.Data.ShouldBeFalse();
        result.IsError.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(ReserveProductStock.Handler.MaxAttempts);
        (await ReadStockAsync(productId)).ShouldBe(10);
        // IdentifiedBehavior saves this same context after the handler; a stale decrement left
        // tracked here would be written then.
        handlerContext.ChangeTracker.HasChanges().ShouldBeFalse();
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<StockReservationFailedEvent>(e => e.CorrelationId == correlationId)), Times.Once);
        _eventBusMock.Verify(x => x.PublishAsync(It.IsAny<StockReservedEvent>()), Times.Never);
    }
}
