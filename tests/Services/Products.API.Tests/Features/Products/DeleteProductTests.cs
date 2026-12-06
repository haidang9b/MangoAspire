using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Products;

public class DeleteProductTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();
    private readonly ProductDbContext _dbContext;

    public DeleteProductTests()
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
    public async Task HandleAsync_When_StockReservedConcurrently_Then_ThrowsDataVerificationExceptionAndKeepsProduct()
    {
        // Arrange
        var productId = Guid.NewGuid();
        _dbContext.Products.Add(new Product
        {
            Id = productId,
            Name = "To Delete",
            Description = "D1",
            CategoryName = "C1",
            ImageUrl = "I1",
            AvailableStock = 10
        });
        await _dbContext.SaveChangesAsync();

        // A checkout reserves one unit after the delete read the product.
        var interceptor = new ConflictingWriteInterceptor(conflicts: 1, async () =>
        {
            await using var checkout = CreateDbContext();
            var product = await checkout.Products.SingleAsync(p => p.Id == productId);
            product.AvailableStock -= 1;
            await checkout.SaveChangesAsync();
        });
        await using var handlerContext = CreateDbContext(interceptor);
        var handler = new DeleteProduct.Command.Handler(handlerContext);

        // Act / Assert
        await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(new DeleteProduct.Command { Id = productId }, CancellationToken.None));

        await using var reader = CreateDbContext();
        var stored = await reader.Products.SingleOrDefaultAsync(p => p.Id == productId);
        stored.ShouldNotBeNull();
        stored.AvailableStock.ShouldBe(9);
    }

    [Fact]
    public async Task HandleAsync_When_ProductExists_Then_DeletesProductAndReturnsTrue()
    {
        // Arrange
        var productId = Guid.NewGuid();
        var product = new Product
        {
            Id = productId,
            Name = "To Delete",
            Description = "D1",
            CategoryName = "C1",
            ImageUrl = "I1",
            AvailableStock = 10
        };
        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync();

        var handler = new DeleteProduct.Command.Handler(_dbContext);
        var command = new DeleteProduct.Command { Id = productId };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeTrue();

        var deletedProduct = await _dbContext.Products.FindAsync(productId);
        deletedProduct.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_When_ProductDoesNotExist_Then_ThrowDataVerificationException()
    {
        // Arrange
        var handler = new DeleteProduct.Command.Handler(_dbContext);
        var command = new DeleteProduct.Command { Id = Guid.NewGuid() };

        // Act && Assert
        var act = await Assert.ThrowsAsync<DataVerificationException>(() => handler.HandleAsync(command, CancellationToken.None));
    }

    [Fact]
    public void Validate_When_IdIsEmpty_Then_IsInvalid()
    {
        // Arrange - DELETE /api/products/00000000-0000-0000-0000-000000000000 matches the {id:guid} route.
        var validator = new DeleteProduct.Command.Validator();

        // Act
        var result = validator.Validate(new DeleteProduct.Command { Id = Guid.Empty });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(DeleteProduct.Command.Id));
    }

    [Fact]
    public void Validate_When_IdIsSet_Then_IsValid()
    {
        // Arrange
        var validator = new DeleteProduct.Command.Validator();

        // Act
        var result = validator.Validate(new DeleteProduct.Command { Id = Guid.NewGuid() });

        // Assert
        result.IsValid.ShouldBeTrue();
    }
}
