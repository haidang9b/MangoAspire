using Mango.Core.Hosting;
using Mango.ServiceDefaults;

namespace ShoppingCart.API.Extensions;

public static class WebApplicationBuilderExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddApiDefaults()
        {
            builder.AddServiceDefaults();

            builder.AddNpgsqlDataSource(connectionName: ResourceNames.Databases.ShoppingCart);

            builder.Services.AddServices(builder.Configuration);

            builder.EnrichNpgsqlDbContext<ShoppingCartDbContext>();

            builder.Services.AddEndpointsApiExplorer();

            builder.Services.AddSwaggerGen();

            return builder;
        }
    }
}
