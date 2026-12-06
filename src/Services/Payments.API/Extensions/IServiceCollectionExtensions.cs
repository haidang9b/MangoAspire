using Mango.Core.Hosting;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Interceptors;
using Mango.Infrastructure.Outbox;
using Mediator.Extensions;
using Payments.API.Configurations;
using Payments.API.Data;

namespace Payments.API.Extensions;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Add services to the container.
        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        services.AddOpenApi();

        services.AddPostgresDbContext<PaymentDbContext>(
            configuration.GetConnectionString(ResourceNames.Databases.Payments)
                ?? throw new ArgumentNullException(ResourceNames.Databases.Payments),
            doMoreDbContextOptionsConfigure: (sp, options) =>
            {
                options.AddInterceptors(
                    sp.GetRequiredService<PerformanceInterceptor>(),
                    sp.GetRequiredService<OutboxInterceptor>());
            });

        services.AddScoped<PerformanceInterceptor>();

        // Payment results are written to the outbox with the payment record and published after commit.
        services.AddOutbox<PaymentDbContext>();

        services.AddMediator(typeof(Program).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        // The payment row is the idempotency record (REL-PAY-001), so no IdentifiedBehavior.
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TxBehavior<,>));


        services.AddValidatorsFromAssembly(typeof(Program).Assembly);

        services.AddEndpointsApiExplorer();

        services.AddGlobalExceptionHandler();

        services.AddOptions<PaymentOptions>()
            .BindConfiguration(PaymentOptions.SectionName);
        return services;
    }
}
