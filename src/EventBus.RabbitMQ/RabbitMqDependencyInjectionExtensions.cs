using EventBus.Abstractions;
using EventBus.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using System.Diagnostics.CodeAnalysis;

namespace EventBus.RabbitMQ;

public static class RabbitMQDependencyInjectionExtensions
{
    private const string SectionName = "EventBus";

    public static IEventBusBuilder AddRabbitMQEventBus(this IHostApplicationBuilder builder, string connectionName)
    {
        ArgumentNullException.ThrowIfNull(builder, nameof(builder));

        // Add RabbitMQ Client (Aspire)
        builder.AddRabbitMQClient(connectionName);

        builder.Services.AddOpenTelemetry()
           .WithTracing(tracing =>
           {
               tracing.AddSource(RabbitMQTelemetry.ActivitySourceName);
           });

        // Validated when the host starts: a missing queue or exchange name stops the service with
        // a message naming the key, instead of reaching the broker as an empty name.
        builder.Services.AddOptions<EventBusOptions>()
            .BindConfiguration(SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton<RabbitMQTelemetry>();
        builder.Services.TryAddSingleton(TimeProvider.System); // ConsumingSince timestamps
        builder.Services.AddSingleton<IEventBus, RabbitMQEventBus>();

        builder.Services.AddSingleton<IHostedService>(sp => (RabbitMQEventBus)sp.GetRequiredService<IEventBus>());
        builder.Services.AddSingleton<IEventBusConsumerStatus>(sp => (RabbitMQEventBus)sp.GetRequiredService<IEventBus>());

        // Served by ServiceDefaults' /health (not /alive): a consumer that could not start fails it.
        builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
            RabbitMQConsumerHealthCheck.Name,
            sp => new RabbitMQConsumerHealthCheck((RabbitMQEventBus)sp.GetRequiredService<IEventBus>()),
            failureStatus: null,
            tags: null));

        return new RabbitMQEventBusBuilder(builder.Services);
    }

    private class RabbitMQEventBusBuilder(IServiceCollection services) : IEventBusBuilder
    {
        public IServiceCollection Services => services;
    }

    public static IEventBusBuilder AddSubscription<T, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TH>(
        this IEventBusBuilder eventBusBuilder,
        string fromExchangeName
    ) where T : IntegrationEvent
        where TH : class, IIntegrationEventHandler<T>
    {
        // Keyed by event type. Dispatch resolves exactly one handler (GetRequiredKeyedService, the last
        // registered), so subscribing the same handler from several exchanges still runs it once.
        eventBusBuilder.Services.AddKeyedTransient<IIntegrationEventHandler, TH>(typeof(T));

        eventBusBuilder.Services.Configure<RabbitMQInfo>(o =>
        {
            // Keep track of all registered event types and their exchange mapping.
            // This list is used to subscribe to events from the underlying message broker.
            o.EventTypes.Add((fromExchangeName, typeof(T)));
        });

        return eventBusBuilder;
    }
}
