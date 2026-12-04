using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Products;

public class ReleaseProductStockTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly ProductDbContext _dbContext;
    private readonly ILogger<ReleaseProductStock.Handler> _logger;

    public ReleaseProductStockTests()
    {
        _dbContext = CreateDbContext();
        _logger = NullLogger<ReleaseProductStock.Handler>.Instance;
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

    /// <summary>A checkout committing its reservation of the same product.</summary>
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

    private static ReleaseProductStock.Command CreateCommand(Guid productId, int quantity) => new()
    {
        CorrelationId = Guid.NewGuid(),
        Items = [new ReleaseProductStock.Command.StockItem(productId, quantity)]
    };

    [Fact]
    public async Task HandleAsync_When_ConcurrentReservation_Then_RetriesAndReleasesOntoFreshStock()
    {
        // Arrange
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, () => TakeStockAsync(productId, 2));
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReleaseProductStock.Handler(handlerContext, _logger);

        // Act
        var result = await handler.HandleAsync(CreateCommand(productId, 5), CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        interceptor.ConflictsRaised.ShouldBe(1);
        (await ReadStockAsync(productId)).ShouldBe(13); // 10 - 2 (concurrent) + 5 (ours), not 10 + 5
    }

    [Fact]
    public async Task HandleAsync_When_ConflictPersistsOnEveryAttempt_Then_ThrowsDbUpdateConcurrencyException()
    {
        // Arrange
        var productId = await SeedProductAsync(availableStock: 10);
        var interceptor = new ConflictingWriteInterceptor(conflicts: int.MaxValue);
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new ReleaseProductStock.Handler(handlerContext, _logger);

        // Act / Assert
        await Should.ThrowAsync<DbUpdateConcurrencyException>(
            () => handler.HandleAsync(CreateCommand(productId, 5), CancellationToken.None));

        interceptor.ConflictsRaised.ShouldBe(ReleaseProductStock.Handler.MaxAttempts);
        (await ReadStockAsync(productId)).ShouldBe(10);
    }

    [Fact]
    public async Task HandleAsync_When_ProductsExist_Then_IncreasesStockAndReturnsTrue()
    {
        // Arrange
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

        var handler = new ReleaseProductStock.Handler(_dbContext, _logger);
        var command = new ReleaseProductStock.Command
        {
            CorrelationId = Guid.NewGuid(),
            Items = new List<ReleaseProductStock.Command.StockItem>
            {
                new(productId, 5)
            }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeTrue();

        var updatedProduct = await _dbContext.Products.FindAsync(productId);
        updatedProduct!.AvailableStock.ShouldBe(15);
    }
}
