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
}
