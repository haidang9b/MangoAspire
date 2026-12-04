namespace Products.API.Tests.Features.Products;

public class CreateProductTests
{
    private readonly ProductDbContext _dbContext;

    public CreateProductTests()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ProductDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_CommandIsValid_Then_SavesProductAndReturnsId()
    {
        // Arrange
        var handler = new CreateProduct.Command.Handler(_dbContext);
        var command = new CreateProduct.Command
        {
            Name = "New Product",
            Price = 9.99m,
            Description = "A great product",
            CategoryName = "Electronics",
            CatalogTypeId = 1,
            ImageUrl = "http://example.com/image.png",
            Stock = 100
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldNotBe(Guid.Empty);

        var savedProduct = await _dbContext.Products.FirstOrDefaultAsync(p => p.Id == result.Data);
        savedProduct.ShouldNotBeNull();
        savedProduct.Name.ShouldBe("New Product");
        savedProduct.Price.ShouldBe(9.99m);
        savedProduct.AvailableStock.ShouldBe(100);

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
        var validator = new CreateProduct.Command.Validator();

        // Act
        var result = validator.Validate(CreateCommand(description));

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(CreateProduct.Command.Description)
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
        var validator = new CreateProduct.Command.Validator();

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
        var validator = new CreateProduct.Command.Validator();

        // Act
        var result = validator.Validate(CreateCommand(description));

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    private static CreateProduct.Command CreateCommand(string description) => new()
    {
        Name = "Mango Lassi",
        Price = 4.5m,
        Description = description,
        CategoryName = "Beverage",
        ImageUrl = "http://example.com/image.png",
        Stock = 10
    };
}
