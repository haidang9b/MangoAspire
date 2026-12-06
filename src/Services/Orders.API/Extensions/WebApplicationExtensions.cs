using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;
using Orders.API.Routes;

namespace Orders.API.Extensions;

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
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "Orders API");
                options.RoutePrefix = "swagger";
            });
        }

        app.UseHttpsRedirection();

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseCurrentUserContext();

        app.MapDefaultEndpoints();
        app.MapOrdersApi();

        return app;
    }


    /// <summary>Validates the settings, then migrates the database (shared routine).</summary>
    public static async Task<WebApplication> MigrateDatabaseAsync(this WebApplication app)
    {
        await app.MigrateDatabaseAsync<OrdersDbContext>();
        return app;
    }
}
