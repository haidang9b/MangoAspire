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

        optionsBuilder.UseNpgsql(ResourceNames.Databases.SagaOrchestrators)
            .UseSnakeCaseNamingConvention();

        return new SagaDbContext(optionsBuilder.Options);
    }
}
