namespace Products.API.Tests.Features.Settings;

public class GetSettingsTests
{
    private readonly ProductDbContext _dbContext;

    public GetSettingsTests()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ProductDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_SettingsExist_Then_ReturnsAllOrderedByKey()
    {
        // Arrange: inserted out of key order
        _dbContext.Settings.AddRange(
            new Setting { Key = "b.key", Value = "x", ValueType = SettingValueType.Text },
            new Setting { Key = "a.key", Value = "1", ValueType = SettingValueType.Integer });
        await _dbContext.SaveChangesAsync();

        var handler = new GetSettings.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetSettings.Query(), CancellationToken.None);

        // Assert
        result.Data.ShouldNotBeNull();
        result.Data.Select(s => s.Key).ShouldBe(["a.key", "b.key"]);
        result.Data[0].Value.ShouldBe("1");
        result.Data[0].ValueType.ShouldBe("Integer");
        result.Data[1].ValueType.ShouldBe("Text");
    }
}
