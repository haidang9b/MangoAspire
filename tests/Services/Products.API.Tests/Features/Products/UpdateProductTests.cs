namespace Products.API.Tests.Features.Products;

public class UpdateProductTests
{
    private readonly ProductDbContext _dbContext;

    public UpdateProductTests()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ProductDbContext(options);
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
