using Mango.Infrastructure.ProcessedMessages;
using Mango.Infrastructure.Tests.Behaviors;

namespace Mango.Infrastructure.Tests.ProcessedMessages;

public class ProcessedMessageRepositoryTests
{
    [Fact]
    public async Task ExistsAsync_When_IdRecordedUnderAnotherTypeName_Then_ReturnsTrue()
    {
        // Arrange - the primary key is the Id alone, so the check must be too; matching on
        // (id, name) disagreed with the insert's conflict target.
        var databaseName = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();
        await using (var seed = new BehaviorTestDbContext(BehaviorTestDbContext.Options(databaseName)))
        {
            seed.Set<ProcessedMessage>().Add(new ProcessedMessage { Id = id, Name = "Orders.CancelOrder+Command", ProcessedDate = DateTime.UtcNow });
            await seed.SaveChangesAsync();
        }

        await using var context = new BehaviorTestDbContext(BehaviorTestDbContext.Options(databaseName));

        // Act
        var exists = await new ProcessedMessageRepository<BehaviorTestDbContext>(context).ExistsAsync(id);

        // Assert
        exists.ShouldBeTrue();
    }

    [Fact]
    public async Task BuildInsertSql_When_Built_Then_ConflictTargetIsThePrimaryKey()
    {
        // Arrange - the Npgsql model, as in the services; building the SQL needs no connection.
        await using var context = new BehaviorTestDbContext(
            new DbContextOptionsBuilder<BehaviorTestDbContext>()
                .UseNpgsql("Host=localhost")
                .UseSnakeCaseNamingConvention()
                .Options);

        // Act
        var sql = new ProcessedMessageRepository<BehaviorTestDbContext>(context).BuildInsertSql();

        // Assert - names come from the EF model: this context, like Products.API's, has no DbSet, so
        // the table is processed_message; Orders.API's is processed_messages.
        sql.ShouldStartWith("INSERT INTO processed_message (id, name, processed_date)");
        sql.ShouldEndWith("ON CONFLICT (id) DO NOTHING");
    }
}
