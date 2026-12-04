namespace Products.API.Tests.Data.EntityTypeConfigurations;

public class SettingConfigurationTests
{
    [Fact]
    public async Task EnsureCreated_When_DatabaseIsNew_Then_ContainsReorderThresholdSetting()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new ProductDbContext(options);

        // Act: applies HasData seeds, as a migration would on a fresh database
        await dbContext.Database.EnsureCreatedAsync();

        // Assert
        var setting = await dbContext.Settings.SingleAsync(s => s.Key == "inventory.reorder_threshold");
        setting.Value.ShouldBe("10");
        setting.ValueType.ShouldBe(SettingValueType.Integer);
    }
}
