using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Products;

public class UpdateProductTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly ProductDbContext _dbContext;

    public UpdateProductTests()
    {
        _dbContext = CreateDbContext();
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

    [Fact]
    public async Task HandleAsync_When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsReservation()
    {
        // Arrange
        var productId = Guid.NewGuid();
        _dbContext.Products.Add(new Product
        {
            Id = productId,
            Name = "Old Name",
            Description = "Old Desc",
            Price = 10,
            CategoryName = "Category",
            ImageUrl = "OldImg",
            AvailableStock = 10
        });
        await _dbContext.SaveChangesAsync();

        // A checkout reserves one unit after the admin's update read the product.
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, async () =>
        {
            await using var checkout = CreateDbContext();
            var product = await checkout.Products.SingleAsync(p => p.Id == productId);
            product.AvailableStock -= 1;
            await checkout.SaveChangesAsync();
        });
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new UpdateProduct.Command.Handler(handlerContext);
        var command = new UpdateProduct.Command
        {
            Id = productId,
            Name = "New Name",
            Price = 15,
            Description = "New Desc",
            ImageUrl = "NewImg",
            Stock = 20
        };

        // Act / Assert
        await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(command, CancellationToken.None));

        await using var reader = CreateDbContext();
        var stored = await reader.Products.SingleAsync(p => p.Id == productId);
        stored.AvailableStock.ShouldBe(9);
        stored.Name.ShouldBe("Old Name");
    }

    [Fact]
    public async Task HandleAsync_When_ProductExists_Then_UpdatesValuesAndReturnsTrue()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var product = new Product
        {
            Id = productId,
            Name = "Old Name",
            Description = "Old Desc",
            Price = 10,
            CategoryName = "Category",
            ImageUrl = "OldImg",
            AvailableStock = 10
        };
        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync();

        var handler = new UpdateProduct.Command.Handler(_dbContext);
        var command = new UpdateProduct.Command
        {
            Id = productId,
            Name = "New Name",
            Price = 15,
            Description = "New Desc",
            ImageUrl = "NewImg",
            Stock = 20
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeTrue();

        var updatedProduct = await _dbContext.Products.FindAsync(productId);
        updatedProduct!.Name.ShouldBe("New Name");
        updatedProduct.Price.ShouldBe(15);
        updatedProduct.AvailableStock.ShouldBe(20);
    }
}
