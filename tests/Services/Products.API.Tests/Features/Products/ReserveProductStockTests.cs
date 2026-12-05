using Mango.Infrastructure.Outbox;

namespace Products.API.Tests.Features.Products;

public class ReserveProductStockTests
{
    private readonly ProductDbContext _dbContext;
    private readonly Mock<IOutbox> _outboxMock;
    private readonly ILogger<ReserveProductStock.Handler> _logger;
    private readonly DbContextOptions<ProductDbContext> _options;

    public ReserveProductStockTests()
    {
        _options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ProductDbContext(_options);
        _outboxMock = new Mock<IOutbox>();
        _logger = NullLogger<ReserveProductStock.Handler>.Instance;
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
}
