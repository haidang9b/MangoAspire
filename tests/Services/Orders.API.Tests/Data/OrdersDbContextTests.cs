using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Orders.API.Entities;

namespace Orders.API.Tests.Data;

/// <summary>
/// Builds the model with the Npgsql provider through the design-time factory the migrations use.
/// No connection is opened.
/// </summary>
[Collection(NpgsqlModelCollection.Name)]
public class OrdersDbContextTests
{
    // OrdersDbContext.OnModelCreating sets the process-wide Npgsql.EnableLegacyTimestampBehavior switch,
    // but the provider's type mapping reads it before OnModelCreating runs. The service and dotnet-ef
    // build the Npgsql model first, so they map DateTime with the switch off, and the snapshot matches
    // that. In this process the InMemory tests build OrdersDbContext earlier and leave the switch on, so
    // reset it to what production sees. The collection keeps those tests from setting it again meanwhile.
    private static OrdersDbContext CreateNpgsqlContext()
    {
        AppContext.SetSwitch(LegacyTimestampSwitch, false);
        return new OrdersDbContextFactory().CreateDbContext([]);
    }

    private const string LegacyTimestampSwitch = "Npgsql.EnableLegacyTimestampBehavior";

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

/// <summary>Runs after the parallel tests, on its own, so nothing flips the legacy timestamp switch mid-build.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NpgsqlModelCollection
{
    public const string Name = "Npgsql model";
}
