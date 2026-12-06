using Mango.Core.Auth;
using Mango.Core.Hosting;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Interceptors;
using Mango.Infrastructure.Outbox;
using Mango.Orchestrators.Data;
using Mediator.Abstractions;
using Mediator.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Mango.Orchestrators.Extensions;

public static class IServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddServices(IConfiguration configuration)
        {
            // Add services to the container.
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            services.AddOpenApi();

            services.AddPostgresDbContext<SagaDbContext>(
                configuration.GetConnectionString(ResourceNames.Databases.SagaOrchestrators)
                    ?? throw new ArgumentNullException(ResourceNames.Databases.SagaOrchestrators),
                doMoreDbContextOptionsConfigure: (sp, options) =>
                {
                    options.AddInterceptors(
                        sp.GetRequiredService<PerformanceInterceptor>(),
                        sp.GetRequiredService<OutboxInterceptor>());
                });

            services.AddScoped<PerformanceInterceptor>();

            // Saga commands are written to the outbox in the same SaveChangesAsync as the saga
            // state and published after commit.
            services.AddOutbox<SagaDbContext>();

            // The saga: used by the integration event handlers and by the timeout sweeper below.
            services.AddScoped<ISagaRepository, SagaRepository>();
            services.AddScoped<ICheckoutSagaOrchestrator, CheckoutSagaOrchestrator>();

            // Compensates sagas stuck waiting for a reply (REL-SAGA-002). Settings: SagaTimeout section.
            services.AddOptions<SagaTimeoutOptions>()
                .BindConfiguration(SagaTimeoutOptions.SectionName)
                .Validate(options => options.IsValid(), "Invalid SagaTimeout settings: Timeout, SweepInterval and BatchSize must be positive.")
                .ValidateOnStart();
            services.AddHostedService<SagaTimeoutSweeper>();

            services.AddMediator(typeof(Program).Assembly);
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TxBehavior<,>));


            services.AddValidatorsFromAssembly(typeof(Program).Assembly);

            services.AddEndpointsApiExplorer();

            services.AddGlobalExceptionHandler();

            services.AddCurrentUserContext();

            services.AddMangoJwtAuthentication(configuration, ApiAudiences.Orchestrators);

            return services;
        }
    }

}
