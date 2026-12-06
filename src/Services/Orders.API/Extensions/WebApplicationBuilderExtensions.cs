using Mango.Core.Hosting;
using Mango.ServiceDefaults;

namespace Orders.API.Extensions;

public static class WebApplicationBuilderExtensions
{
    public static WebApplicationBuilder AddApiDefaults(this WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults();

        builder.AddNpgsqlDataSource(connectionName: ResourceNames.Databases.Orders);

        builder.Services.AddServices(builder.Configuration);

        builder.EnrichNpgsqlDbContext<OrdersDbContext>();

        builder.Services.AddEndpointsApiExplorer();

        builder.Services.AddSwaggerGen();

        return builder;
    }
}
