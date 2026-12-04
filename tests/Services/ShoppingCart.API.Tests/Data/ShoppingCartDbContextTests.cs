using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ShoppingCart.API.Tests.Data;

/// <summary>
/// Builds the model with the Npgsql provider through the design-time factory the migrations use.
/// No connection is opened.
/// </summary>
public class ShoppingCartDbContextTests
{
    private static ShoppingCartDbContext CreateNpgsqlContext() => new ProductDbContextFactory().CreateDbContext([]);

    [Fact]
    public void CartHeaderUserIdIndex_When_ModelBuiltWithNpgsql_Then_IsUnique()
    {
        // Arrange
        using var dbContext = CreateNpgsqlContext();
        var model = dbContext.GetService<IDesignTimeModel>().Model;

        // Act
        var index = model.FindEntityType(typeof(CartHeader))!
            .GetIndexes()
            .SingleOrDefault(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(CartHeader.UserId)]));

        // Assert
        index.ShouldNotBeNull();
        index.IsUnique.ShouldBeTrue();
        index.GetDatabaseName().ShouldBe("ix_cart_headers_user_id");
    }

    [Fact]
    public void HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse()
    {
        // Arrange
        using var dbContext = CreateNpgsqlContext();

        // Act
        var hasPendingChanges = dbContext.Database.HasPendingModelChanges();

        // Assert
        hasPendingChanges.ShouldBeFalse();
    }
}
