using Mango.Core.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Coupons.API.Data;

public class CouponDbContextFactory : IDesignTimeDbContextFactory<CouponDbContext>
{
    public CouponDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<CouponDbContext>();

        // Only `dotnet ef` uses this factory, and it never connects while adding a migration:
        // the database name stands in for a connection string.
        optionsBuilder.UseNpgsql(ResourceNames.Databases.Coupons)
            .UseSnakeCaseNamingConvention();

        return new CouponDbContext(optionsBuilder.Options);
    }
}
