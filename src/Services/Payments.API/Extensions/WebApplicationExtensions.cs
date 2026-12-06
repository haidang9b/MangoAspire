using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;
using Payments.API.Data;

namespace Payments.API.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplication UseApiPipeline(this WebApplication app)
    {
        app.UseGlobalExceptionHandler();

        app.UseHttpsRedirection();

        app.MapDefaultEndpoints();

        return app;
    }

    /// <summary>Validates the settings, then migrates the database (shared routine).</summary>
    public static async Task<WebApplication> MigrateDatabaseAsync(this WebApplication app)
    {
        await app.MigrateDatabaseAsync<PaymentDbContext>();
        return app;
    }
}
