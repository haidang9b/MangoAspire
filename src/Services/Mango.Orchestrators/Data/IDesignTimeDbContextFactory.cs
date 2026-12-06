using Mango.Core.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Mango.Orchestrators.Data;

public class ProductDbContextFactory
    : IDesignTimeDbContextFactory<SagaDbContext>
{
    public SagaDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<SagaDbContext>();

        // Only `dotnet ef` uses this factory, and it never connects while adding a migration:
        // the database name stands in for a connection string.
        optionsBuilder.UseNpgsql(ResourceNames.Databases.SagaOrchestrators)
            .UseSnakeCaseNamingConvention();

        return new SagaDbContext(optionsBuilder.Options);
    }
}
