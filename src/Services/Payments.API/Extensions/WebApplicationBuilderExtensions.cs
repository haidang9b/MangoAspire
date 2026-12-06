using Mango.Core.Hosting;
using Mango.ServiceDefaults;
using Payments.API.Data;

namespace Payments.API.Extensions;

public static class WebApplicationBuilderExtensions
{
    public static WebApplicationBuilder AddApiDefaults(this WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults();

        builder.AddNpgsqlDataSource(connectionName: ResourceNames.Databases.Payments);

        builder.Services.AddServices(builder.Configuration);

        builder.EnrichNpgsqlDbContext<PaymentDbContext>();

        builder.Services.AddEndpointsApiExplorer();

        builder.Services.AddSwaggerGen();

        return builder;
    }
}
