using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Orders.API.Entities;

namespace Orders.API.Tests.Data;

/// <summary>
/// Builds the model with the Npgsql provider through the design-time factory the migrations use.
/// No connection is opened.
/// </summary>
public class OrdersDbContextTests
{
    private static OrdersDbContext CreateNpgsqlContext() => new OrdersDbContextFactory().CreateDbContext([]);

    [Fact]
    public void OrderHeaderUserIdIndex_When_ModelBuiltWithNpgsql_Then_ExistsAndIsNotUnique()
    {
        // Arrange
        using var dbContext = CreateNpgsqlContext();
        var model = dbContext.GetService<IDesignTimeModel>().Model;

        // Act
        var index = model.FindEntityType(typeof(OrderHeader))!
            .GetIndexes()
            .SingleOrDefault(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(OrderHeader.UserId)]));

        // Assert
        index.ShouldNotBeNull();
        index.IsUnique.ShouldBeFalse();
        index.GetDatabaseName().ShouldBe("ix_order_headers_user_id");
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
