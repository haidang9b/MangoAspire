using Coupons.API.Routes;
using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;

namespace Coupons.API.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplication UseApiPipeline(this WebApplication app)
    {
        app.UseGlobalExceptionHandler();

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "Coupons API");
                options.RoutePrefix = "swagger";
            });
        }

        app.UseHttpsRedirection();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapDefaultEndpoints();
        app.MapCouponEndpoints();
        app.MapCouponRedemptionEndpoints();

        return app;
    }

    /// <summary>Validates the settings, then migrates the database (shared routine).</summary>
    public static async Task<WebApplication> MigrateDatabaseAsync(this WebApplication app)
    {
        await app.MigrateDatabaseAsync<CouponDbContext>();
        return app;
    }
}
