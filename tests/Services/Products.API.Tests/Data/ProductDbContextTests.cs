using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Products.API.Tests.Data;

/// <summary>
/// Builds the model with the Npgsql provider through the design-time factory the migrations use.
/// No connection is opened.
/// </summary>
public class ProductDbContextTests
{
    private static ProductDbContext CreateNpgsqlContext() => new ProductDbContextFactory().CreateDbContext([]);

    [Fact]
    public void ProductVersion_When_ModelBuiltWithNpgsql_Then_IsXminConcurrencyToken()
    {
        // Arrange
        using var dbContext = CreateNpgsqlContext();
        var model = dbContext.GetService<IDesignTimeModel>().Model;

        // Act
        var version = model.FindEntityType(typeof(Product))!.FindProperty(nameof(Product.Version));

        // Assert
        version.ShouldNotBeNull();
        version.IsConcurrencyToken.ShouldBeTrue();
        version.ValueGenerated.ShouldBe(ValueGenerated.OnAddOrUpdate);
        version.GetColumnName().ShouldBe("xmin");
        version.GetColumnType().ShouldBe("xid");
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
