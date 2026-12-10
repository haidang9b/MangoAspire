namespace Mango.Orchestrators.Tests.Data;

/// <summary>
/// Builds the model with the Npgsql provider through the design-time factory the migrations use.
/// No connection is opened.
/// </summary>
public class SagaDbContextTests
{
    [Fact]
    public void HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse()
    {
        // Arrange - e.g. the outbox's trace columns (BUG-TRACE-001) need a migration here too.
        using var dbContext = new ProductDbContextFactory().CreateDbContext([]);

        // Act
        var hasPendingChanges = dbContext.Database.HasPendingModelChanges();

        // Assert
        hasPendingChanges.ShouldBeFalse();
    }

    [Theory]
    [InlineData("ix_checkout_saga_states_cart_id_lookup", "cart_id")]                    // TryStartAsync's duplicate check
    [InlineData("ix_checkout_saga_states_status_id_updated_date", "status_id,updated_date")] // the timeout sweep
    public void Indexes_When_ModelIsBuiltForPostgres_Then_HaveAPlainIndexForEachSagaLookup(string indexName, string columns)
    {
        // Arrange - PERF-API-001: the only cart_id index was partial, and nothing covered the sweep.
        using var dbContext = new ProductDbContextFactory().CreateDbContext([]);
        var sagaType = dbContext.Model.FindEntityType(typeof(CheckoutSagaState))!;

        // Act
        var index = sagaType.GetIndexes().SingleOrDefault(i => i.GetDatabaseName() == indexName);

        // Assert - no filter and not unique, so every row (legacy ones included) is in it.
        index.ShouldNotBeNull();
        string.Join(",", index.Properties.Select(p => p.GetColumnName())).ShouldBe(columns);
        index.GetFilter().ShouldBeNull();
        index.IsUnique.ShouldBeFalse();
    }
}
