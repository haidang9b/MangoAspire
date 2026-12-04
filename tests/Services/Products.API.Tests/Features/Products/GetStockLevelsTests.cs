namespace Products.API.Tests.Features.Products;

public class GetStockLevelsTests
{
    private readonly ProductDbContext _dbContext;

    public GetStockLevelsTests()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ProductDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_StockIsBelowThreshold_Then_FlagsLowStock()
    {
        // Arrange
        AddThreshold("10");
        AddProduct("Below", 9);
        AddProduct("AtThreshold", 10);
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await HandleAsync();

        // Assert
        result.ReorderThreshold.ShouldBe(10);
        result.Products.Single(p => p.Name == "Below").IsLowStock.ShouldBeTrue();
        result.Products.Single(p => p.Name == "AtThreshold").IsLowStock.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_ProductsExist_Then_SortsByStockThenName()
    {
        // Arrange
        AddThreshold("10");
        AddProduct("B", 5);
        AddProduct("A", 5);
        AddProduct("C", 1);
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await HandleAsync();

        // Assert
        result.Products.Select(p => p.Name).ShouldBe(["C", "A", "B"]);
        result.Products.Select(p => p.Stock).ShouldBe([1, 5, 5]);
    }

    [Fact]
    public async Task HandleAsync_When_ThresholdSettingIsMissing_Then_UsesDefaultOfTen()
    {
        // Arrange: no settings row at all
        AddProduct("Below", 9);
        AddProduct("AtThreshold", 10);
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await HandleAsync();

        // Assert
        result.ReorderThreshold.ShouldBe(10);
        result.Products.Single(p => p.Name == "Below").IsLowStock.ShouldBeTrue();
        result.Products.Single(p => p.Name == "AtThreshold").IsLowStock.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_ThresholdSettingIsUnparsable_Then_UsesDefaultOfTen()
    {
        // Arrange
        AddThreshold("abc");
        AddProduct("Below", 9);
        AddProduct("AtThreshold", 10);
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await HandleAsync();

        // Assert
        result.ReorderThreshold.ShouldBe(10);
        result.Products.Single(p => p.Name == "Below").IsLowStock.ShouldBeTrue();
        result.Products.Single(p => p.Name == "AtThreshold").IsLowStock.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_ThresholdIsZero_Then_FlagsNothing()
    {
        // Arrange
        AddThreshold("0");
        AddProduct("OutOfStock", 0);
        AddProduct("InStock", 3);
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await HandleAsync();

        // Assert
        result.ReorderThreshold.ShouldBe(0);
        result.Products.Count.ShouldBe(2);
        result.Products.ShouldAllBe(p => !p.IsLowStock);
    }

    [Fact]
    public async Task HandleAsync_When_NoProducts_Then_ReturnsEmptyListWithThreshold()
    {
        // Arrange
        AddThreshold("7");
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await HandleAsync();

        // Assert
        result.ReorderThreshold.ShouldBe(7);
        result.Products.ShouldBeEmpty();
    }

    private void AddThreshold(string value) =>
        _dbContext.Settings.Add(new Setting
        {
            Key = SettingKeys.ReorderThreshold,
            Value = value,
            ValueType = SettingValueType.Integer
        });

    private void AddProduct(string name, int stock) =>
        _dbContext.Products.Add(new Product
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = "Desc",
            CategoryName = "Category",
            ImageUrl = "img",
            Price = 1,
            AvailableStock = stock
        });

    private async Task<StockLevelsDto> HandleAsync()
    {
        var handler = new GetStockLevels.Query.Handler(_dbContext);
        var result = await handler.HandleAsync(new GetStockLevels.Query(), CancellationToken.None);
        result.Data.ShouldNotBeNull();
        return result.Data;
    }
}
