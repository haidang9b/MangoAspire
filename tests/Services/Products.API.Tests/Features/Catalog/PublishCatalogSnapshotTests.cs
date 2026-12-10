using Mango.Infrastructure.Sync;
using Products.API.Features.Catalog;

namespace Products.API.Tests.Features.Catalog;

public class PublishCatalogSnapshotTests
{
    [Fact]
    public async Task HandleAsync_When_Called_Then_ReturnsCountOfTypesAndProducts()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var epochCache = new SyncEpochCache();
        await using var dbContext = new ProductDbContext(options);
        await epochCache.EnsureAsync(dbContext);

        dbContext.CatalogTypes.AddRange(
            new CatalogType { Id = 9001, Type = "Snapshot type A" },
            new CatalogType { Id = 9002, Type = "Snapshot type B" });
        dbContext.Products.Add(new Product
        {
            Id = Guid.NewGuid(),
            Name = "Snapshot product",
            Description = "d",
            CategoryName = "c",
            ImageUrl = "i",
            CatalogTypeId = 9001,
        });
        await dbContext.SaveChangesAsync();

        var expected = await dbContext.CatalogTypes.IgnoreQueryFilters().CountAsync()
            + await dbContext.Products.IgnoreQueryFilters().CountAsync();
        var publisher = new SyncSnapshotPublisher<ProductDbContext>(dbContext, epochCache, TimeProvider.System);
        var handler = new PublishCatalogSnapshot.Command.Handler(publisher);

        // Act
        var result = await handler.HandleAsync(new PublishCatalogSnapshot.Command(), CancellationToken.None);

        // Assert
        expected.ShouldBeGreaterThanOrEqualTo(3);
        result.Data.ShouldBe(expected);
    }
}
