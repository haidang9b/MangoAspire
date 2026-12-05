using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Payments.API.Data;
using Payments.API.Data.EntityTypeConfigurations;
using Payments.API.Entities;

namespace Payments.API.Tests.Data;

/// <summary>
/// Builds the model with the Npgsql provider through the design-time factory the migrations use.
/// No connection is opened.
/// </summary>
public class PaymentDbContextTests
{
    private static PaymentDbContext CreateNpgsqlContext() => new PaymentDbContextFactory().CreateDbContext([]);

    private static IEntityType PaymentEntity(PaymentDbContext dbContext)
        => dbContext.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Payment))!;

    [Theory]
    [InlineData(nameof(Payment.CorrelationId), PaymentConfiguration.CorrelationIdIndex)]
    [InlineData(nameof(Payment.OrderId), PaymentConfiguration.OrderIdIndex)]
    public void PaymentIndexes_When_ModelBuiltWithNpgsql_Then_OnePaymentPerCheckoutAndPerOrder(string property, string indexName)
    {
        // Arrange
        using var dbContext = CreateNpgsqlContext();

        // Act
        var index = PaymentEntity(dbContext).GetIndexes().Single(i => i.Properties.Single().Name == property);

        // Assert - the handler matches a lost claim race by these names.
        index.IsUnique.ShouldBeTrue();
        index.GetDatabaseName().ShouldBe(indexName);
    }

    [Fact]
    public void PaymentColumns_When_ModelBuiltWithNpgsql_Then_StoreTheOutcomeButNoCardDataOrToken()
    {
        // Arrange
        using var dbContext = CreateNpgsqlContext();
        var entity = PaymentEntity(dbContext);

        // Act
        var columns = entity.GetProperties().Select(p => p.GetColumnName()).ToList();

        // Assert
        entity.GetTableName().ShouldBe("payments");
        columns.ShouldBe(
            ["id", "correlation_id", "order_id", "amount", "status", "failure_reason", "created_at"],
            ignoreOrder: true);
        // numeric without a scale, so a repeat's amount compares exactly.
        entity.FindProperty(nameof(Payment.Amount))!.GetColumnType().ShouldBe("numeric");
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
        dbContext.Database.GetMigrations().ShouldContain(m => m.EndsWith("_Init"));
    }
}
