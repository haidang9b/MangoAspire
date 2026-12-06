using Mango.Core.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ShoppingCart.API.Data;

public class ProductDbContextFactory
    : IDesignTimeDbContextFactory<ShoppingCartDbContext>
{
    public ShoppingCartDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ShoppingCartDbContext>();

        // Only `dotnet ef` uses this factory, and it never connects while adding a migration:
        // the database name stands in for a connection string.
        optionsBuilder.UseNpgsql(ResourceNames.Databases.ShoppingCart)
            .UseSnakeCaseNamingConvention();

        return new ShoppingCartDbContext(optionsBuilder.Options);
    }
}
