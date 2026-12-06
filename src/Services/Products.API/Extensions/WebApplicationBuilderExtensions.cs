using Mango.Core.Hosting;
using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;

namespace Products.API.Extensions;

public static class WebApplicationBuilderExtensions
{
    public static WebApplicationBuilder AddApiDefaults(this WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults();
        builder.Services.AddGlobalExceptionHandler();

        builder.AddNpgsqlDataSource(connectionName: ResourceNames.Databases.Products);

        builder.Services.AddServices(builder.Configuration);

        builder.EnrichNpgsqlDbContext<ProductDbContext>();

        builder.Services.AddEndpointsApiExplorer();

        builder.Services.AddSwaggerGen();

        return builder;
    }
}
