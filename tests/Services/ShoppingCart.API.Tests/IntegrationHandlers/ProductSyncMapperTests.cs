using EventBus.Events;
using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;
using Microsoft.Extensions.Logging.Abstractions;
using ShoppingCart.API.IntegrationHandlers;

namespace ShoppingCart.API.Tests.IntegrationHandlers;

public class ProductSyncMapperTests
{
    private static ProductData Data(Guid id, string name = "Mango", decimal price = 4.5m) =>
        new(id, name, price, "Sweet", "Fruit", "http://localhost/m.png", CatalogTypeId: 3, AvailableStock: 7);

    private static ShoppingCartDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static SyncEventHandler<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext> CreateHandler(
        ShoppingCartDbContext dbContext) =>
        new(dbContext, new ProductSyncMapper(), NullLogger<SyncEventHandler<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>>.Instance);

    [Fact]
    public async Task ApplyAsync_When_NewProduct_Then_FieldsCopied()
    {
        // Arrange
        var id = Guid.NewGuid();
        var replica = new Product { Id = id, Name = "", Description = "", CategoryName = "", ImageUrl = "" };

        // Act
        await new ProductSyncMapper().ApplyAsync(Data(id), replica, isNew: true, CancellationToken.None);

        // Assert
        replica.Id.ShouldBe(id);
        replica.Name.ShouldBe("Mango");
        replica.Price.ShouldBe(4.5m);
        replica.Description.ShouldBe("Sweet");
        replica.CategoryName.ShouldBe("Fruit");
        replica.ImageUrl.ShouldBe("http://localhost/m.png");
    }

    [Fact]
    public async Task HandleAsync_When_NewProductEvent_Then_RowCreatedWithSourceKeyAndSyncColumns()
    {
        // Arrange
        await using var dbContext = CreateDbContext();
        var id = Guid.NewGuid();
        var epoch = Guid.NewGuid();

        // Act
        await CreateHandler(dbContext).HandleAsync(new SyncEvent<ProductData>(epoch, 5, false, Data(id)), CancellationToken.None);

        // Assert
        var row = await dbContext.Products.SingleAsync();
        row.Id.ShouldBe(id);
        row.Name.ShouldBe("Mango");
        row.SourceEpoch.ShouldBe(epoch);
        row.SourceRevision.ShouldBe(5);
        row.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_Tombstone_Then_RowKeptAndMarkedDeleted()
    {
        // Arrange
        await using var dbContext = CreateDbContext();
        var id = Guid.NewGuid();
        var epoch = Guid.NewGuid();
        var handler = CreateHandler(dbContext);
        await handler.HandleAsync(new SyncEvent<ProductData>(epoch, 1, false, Data(id)), CancellationToken.None);

        // Act
        await handler.HandleAsync(new SyncEvent<ProductData>(epoch, 2, true, Data(id)), CancellationToken.None);

        // Assert
        var row = await dbContext.Products.SingleAsync();
        row.IsDeleted.ShouldBeTrue();
        row.SourceRevision.ShouldBe(2);
    }

    [Fact]
    public void Model_When_Built_Then_ProductKeyIsNotGeneratedByTheStore()
    {
        // Arrange
        using var dbContext = CreateDbContext();

        // Act
        var key = dbContext.Model.FindEntityType(typeof(Product))!.FindPrimaryKey()!.Properties.Single();

        // Assert: the sync handler sets the source's key itself
        key.ValueGenerated.ShouldBe(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never);
    }
}
