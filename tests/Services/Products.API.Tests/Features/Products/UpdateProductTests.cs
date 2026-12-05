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

    private async Task<(Guid ProductId, uint Version)> SeedProductAsync(int availableStock)
    {
        var productId = Guid.NewGuid();
        _dbContext.Products.Add(new Product
        {
            Id = productId,
            Name = "Old Name",
            Description = "Old Desc",
            Price = 10,
            CategoryName = "Category",
            ImageUrl = "OldImg",
            AvailableStock = availableStock
        });
        await _dbContext.SaveChangesAsync();

        await using var reader = CreateDbContext();
        var version = await reader.Products.Where(p => p.Id == productId).Select(p => p.Version).SingleAsync();
        return (productId, version);
    }

    private static UpdateProduct.Command CreateCommand(Guid productId, int stock, uint? version) => new()
    {
        Id = productId,
        Name = "New Name",
        Price = 15,
        Description = "New Desc",
        ImageUrl = "NewImg",
        Stock = stock,
        Version = version
    };

    [Fact]
    public async Task HandleAsync_When_FormVersionIsStale_Then_ThrowsDataVerificationExceptionAndKeepsStock()
    {
        // Arrange: the admin opened the form at an older version; a checkout has since reserved
        // stock, which moved the row version on.
        var (productId, currentVersion) = await SeedProductAsync(availableStock: 7);
        await using var handlerContext = CreateDbContext();
        var handler = new UpdateProduct.Command.Handler(handlerContext);

        // Act / Assert
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(CreateCommand(productId, stock: 10, version: currentVersion + 7), CancellationToken.None));

        exception.Message.ShouldContain("changed since you opened it");
        await using var reader = CreateDbContext();
        var stored = await reader.Products.SingleAsync(p => p.Id == productId);
        stored.AvailableStock.ShouldBe(7);
        stored.Name.ShouldBe("Old Name");
    }

    [Fact]
    public async Task HandleAsync_When_FormVersionIsCurrent_Then_UpdatesProduct()
    {
        // Arrange
        var (productId, currentVersion) = await SeedProductAsync(availableStock: 7);
        await using var handlerContext = CreateDbContext();
        var handler = new UpdateProduct.Command.Handler(handlerContext);

        // Act
        var result = await handler.HandleAsync(CreateCommand(productId, stock: 12, version: currentVersion), CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        await using var reader = CreateDbContext();
        var stored = await reader.Products.SingleAsync(p => p.Id == productId);
        stored.AvailableStock.ShouldBe(12);
        stored.Name.ShouldBe("New Name");
    }

    [Theory]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("Sweet <b>mango</b> lassi")]
    [InlineData("Line one<br/>Line two")]
    [InlineData("Ends with a closing tag</p>")]
    [InlineData("<!-- hidden -->")]
    [InlineData("<?xml")]
    public void Validate_When_DescriptionContainsHtml_Then_IsInvalid(string description)
    {
        // Arrange
        var validator = new UpdateProduct.Command.Validator();

        // Act
        var result = validator.Validate(CreateCommand(description));

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateProduct.Command.Description)
            && e.ErrorMessage == "Description must be plain text; HTML markup is not allowed.");
    }

    [Theory]
    [InlineData("A great product")]
    [InlineData("We <3 mangoes")]
    [InlineData("Spicy level > 3, sweetness >= 2")]
    [InlineData("Fish & chips")]
    [InlineData("Line one\nLine two")]
    public void Validate_When_DescriptionIsPlainText_Then_IsValid(string description)
    {
        // Arrange
        var validator = new UpdateProduct.Command.Validator();

        // Act
        var result = validator.Validate(CreateCommand(description));

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("a < b")]
    [InlineData("Price < RM10")]
    [InlineData("<3")]
    public void Validate_When_LessThanIsFollowedBySpaceOrDigit_Then_IsValid(string description)
    {
        // Arrange
        var validator = new UpdateProduct.Command.Validator();

        // Act
        var result = validator.Validate(CreateCommand(description));

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    private static UpdateProduct.Command CreateCommand(string description) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Mango Lassi",
        Price = 4.5m,
        Description = description,
        ImageUrl = "http://example.com/image.png",
        Stock = 10
    };
}
