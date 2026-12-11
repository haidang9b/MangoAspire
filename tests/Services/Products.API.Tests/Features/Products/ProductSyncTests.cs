using EventBus.Events;
using Mango.Core.Exceptions;
using Mango.Events.Catalog;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Products.API.Tests.Data;

namespace Products.API.Tests.Features.Products;

/// <summary>
/// AC-1, AC-14: the product slices, which hold no sync code, publish through the sync framework once
/// the context carries the sync and outbox interceptors, as Products.API wires them; a delete is a
/// soft delete that every read then skips.
/// </summary>
public class ProductSyncTests : IAsyncLifetime
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly InMemoryDatabaseRoot _databaseRoot = new();

    // A fresh cache per test, so no test sees another's epoch.
    private readonly SyncEpochCache _epochCache = new();
    private Guid _epoch;

    public async Task InitializeAsync()
    {
        await using var context = CreateReaderContext();
        _epoch = await _epochCache.EnsureAsync(context);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CreateProduct_When_Created_Then_SyncEventRevisionOne()
    {
        // Arrange
        await using var context = CreateSyncContext();
        var handler = new CreateProduct.Command.Handler(context);
        var command = CreateCommand("Mango Lassi", stock: 10);

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        var productId = result.Data;
        var @event = (await ReadProductSyncEventsAsync()).ShouldHaveSingleItem();
        @event.Epoch.ShouldBe(_epoch);
        @event.Revision.ShouldBe(1);
        @event.IsDeleted.ShouldBeFalse();
        @event.Data.ShouldBe(new ProductData(productId, "Mango Lassi", 4.5m, "Sweet and cold", "Beverage",
            "http://example.com/lassi.png", 2, 10));

        (await ReadStoredProductAsync(productId)).Revision.ShouldBe(1);
    }

    [Fact]
    public async Task UpdateProduct_When_Updated_Then_SyncEventNextRevision()
    {
        // Arrange
        var productId = await CreateProductAsync("Mango Lassi", stock: 10);
        await using var context = CreateSyncContext();
        var handler = new UpdateProduct.Command.Handler(context);

        // Act
        await handler.HandleAsync(UpdateCommand(productId, "Mango Smoothie", stock: 7), CancellationToken.None);

        // Assert
        var events = await ReadProductSyncEventsAsync();
        events.Count.ShouldBe(2);
        events[1].Revision.ShouldBe(2);
        events[1].IsDeleted.ShouldBeFalse();
        events[1].Data.Name.ShouldBe("Mango Smoothie");
        events[1].Data.AvailableStock.ShouldBe(7);

        (await ReadStoredProductAsync(productId)).Revision.ShouldBe(2);
    }

    [Fact]
    public async Task DeleteProduct_When_Deleted_Then_SoftDeletedAndTombstonePublished()
    {
        // Arrange
        var productId = await CreateProductAsync("Mango Lassi", stock: 10);
        await using var context = CreateSyncContext();
        var handler = new DeleteProduct.Command.Handler(context);

        // Act
        var result = await handler.HandleAsync(new DeleteProduct.Command { Id = productId }, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();

        var stored = await ReadStoredProductAsync(productId);
        stored.IsDeleted.ShouldBeTrue();
        stored.Revision.ShouldBe(2);

        var tombstone = (await ReadProductSyncEventsAsync())[1];
        tombstone.Revision.ShouldBe(2);
        tombstone.IsDeleted.ShouldBeTrue();
        tombstone.Data.Id.ShouldBe(productId);
        tombstone.Data.Name.ShouldBe("Mango Lassi");
    }

    [Fact]
    public async Task HandleAsync_When_UpdateConflicts_Then_NoSyncEventIsWritten()
    {
        // Arrange - a checkout writes the product after the admin's update read it; the update fails
        // as a business error after the sync interceptor already ran.
        var productId = await CreateProductAsync("Mango Lassi", stock: 10);
        await using var context = CreateSyncContext(new ConflictingWriteInterceptor(conflicts: 1));
        var handler = new UpdateProduct.Command.Handler(context);

        // Act
        await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(UpdateCommand(productId, "Mango Smoothie", stock: 7), CancellationToken.None));

        // Assert - only the create's event is stored
        (await ReadProductSyncEventsAsync()).ShouldHaveSingleItem().Revision.ShouldBe(1);
        (await ReadStoredProductAsync(productId)).Revision.ShouldBe(1);
    }

    [Fact]
    public async Task GetProducts_When_ProductSoftDeleted_Then_NotListed()
    {
        // Arrange
        var liveId = await CreateProductAsync("Live", stock: 10);
        await SoftDeleteAsync(await CreateProductAsync("Deleted", stock: 10));
        await using var context = CreateSyncContext();
        var handler = new GetProducts.Query.Handler(context);
        var query = new GetProducts.Query { Options = new ProductSearchRequestDto { PageIndex = 0, PageSize = 10 } };

        // Act
        var result = await handler.HandleAsync(query, CancellationToken.None);

        // Assert
        var page = result.Data.ShouldNotBeNull();
        page.Count.ShouldBe(1);
        page.Data.ShouldHaveSingleItem().Id.ShouldBe(liveId);
    }

    [Fact]
    public async Task GetProductById_When_ProductSoftDeleted_Then_NotFound()
    {
        // Arrange
        var productId = await CreateProductAsync("Deleted", stock: 10);
        await SoftDeleteAsync(productId);
        await using var context = CreateSyncContext();
        var handler = new GetProductById.Query.Handler(context);

        // Act
        var act = () => handler.HandleAsync(new GetProductById.Query { ProductId = productId }, CancellationToken.None);

        // Assert
        (await Should.ThrowAsync<DataVerificationException>(act)).Message.ShouldBe("Product not found");
    }

    [Fact]
    public async Task GetStockLevels_When_ProductSoftDeleted_Then_Excluded()
    {
        // Arrange
        var liveId = await CreateProductAsync("Live", stock: 10);
        await SoftDeleteAsync(await CreateProductAsync("Deleted", stock: 1));
        await using var context = CreateSyncContext();
        var handler = new GetStockLevels.Query.Handler(context);

        // Act
        var result = await handler.HandleAsync(new GetStockLevels.Query(), CancellationToken.None);

        // Assert
        result.Data.ShouldNotBeNull().Products.ShouldHaveSingleItem().Id.ShouldBe(liveId);
    }

    [Fact]
    public async Task UpdateProduct_When_ProductSoftDeleted_Then_ProductNotFound()
    {
        // Arrange
        var productId = await CreateProductAsync("Deleted", stock: 10);
        await SoftDeleteAsync(productId);
        await using var context = CreateSyncContext();
        var handler = new UpdateProduct.Command.Handler(context);

        // Act
        var act = () => handler.HandleAsync(UpdateCommand(productId, "Back again", stock: 5), CancellationToken.None);

        // Assert
        (await Should.ThrowAsync<DataVerificationException>(act)).Message.ShouldBe("Product not found");
        (await ReadProductSyncEventsAsync()).Count.ShouldBe(2); // create and delete only
    }

    [Fact]
    public async Task DeleteProduct_When_AlreadyDeleted_Then_ProductNotFound()
    {
        // Arrange
        var productId = await CreateProductAsync("Deleted", stock: 10);
        await SoftDeleteAsync(productId);
        await using var context = CreateSyncContext();
        var handler = new DeleteProduct.Command.Handler(context);

        // Act
        var act = () => handler.HandleAsync(new DeleteProduct.Command { Id = productId }, CancellationToken.None);

        // Assert
        (await Should.ThrowAsync<DataVerificationException>(act)).Message.ShouldBe("Product not found");
        (await ReadProductSyncEventsAsync()).Count.ShouldBe(2); // create and delete only
        (await ReadStoredProductAsync(productId)).Revision.ShouldBe(2);
    }

    /// <summary>
    /// A context on this test's in-memory store with the interceptors in Products.API's order (sync,
    /// then outbox); <paramref name="interceptors"/> run after them, as the database would.
    /// </summary>
    private ProductDbContext CreateSyncContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .AddInterceptors([new SyncInterceptor(_epochCache, TimeProvider.System), new OutboxInterceptor(new OutboxSignal()), .. interceptors])
            .Options;
        return new ProductDbContext(options);
    }

    /// <summary>A context with no interceptors, for reading the store.</summary>
    private ProductDbContext CreateReaderContext()
    {
        var options = new DbContextOptionsBuilder<ProductDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .Options;
        return new ProductDbContext(options);
    }

    private static CreateProduct.Command CreateCommand(string name, int stock) => new()
    {
        Name = name,
        Price = 4.5m,
        Description = "Sweet and cold",
        CategoryName = "Beverage",
        CatalogTypeId = 2,
        ImageUrl = "http://example.com/lassi.png",
        Stock = stock
    };

    private static UpdateProduct.Command UpdateCommand(Guid productId, string name, int stock) => new()
    {
        Id = productId,
        Name = name,
        Price = 5m,
        Description = "Sweet and cold",
        CatalogTypeId = 2,
        ImageUrl = "http://example.com/lassi.png",
        Stock = stock
    };

    private async Task<Guid> CreateProductAsync(string name, int stock)
    {
        await using var context = CreateSyncContext();
        var result = await new CreateProduct.Command.Handler(context).HandleAsync(CreateCommand(name, stock), CancellationToken.None);
        return result.Data;
    }

    /// <summary>Deletes through the slice; the row stays, flagged, so what a test proves is the filter.</summary>
    private async Task SoftDeleteAsync(Guid productId)
    {
        await using (var context = CreateSyncContext())
        {
            await new DeleteProduct.Command.Handler(context).HandleAsync(new DeleteProduct.Command { Id = productId }, CancellationToken.None);
        }

        (await ReadStoredProductAsync(productId)).IsDeleted.ShouldBeTrue();
    }

    /// <summary>The stored row, soft-deleted or not.</summary>
    private async Task<Product> ReadStoredProductAsync(Guid productId)
    {
        await using var reader = CreateReaderContext();
        return await reader.Products.IgnoreQueryFilters().SingleAsync(p => p.Id == productId);
    }

    /// <summary>Every product sync event in the store (not just tracked), oldest revision first.</summary>
    private async Task<List<SyncEvent<ProductData>>> ReadProductSyncEventsAsync()
    {
        await using var reader = CreateReaderContext();
        var rows = await reader.Set<OutboxMessage>().ToListAsync();
        return [.. rows.Select(r => r.Deserialize()).OfType<SyncEvent<ProductData>>().OrderBy(e => e.Revision)];
    }
}
