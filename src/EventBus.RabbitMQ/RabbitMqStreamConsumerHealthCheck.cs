using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EventBus.RabbitMQ;

/// <summary>
/// Reports whether the service's CDC stream consumer (<see cref="RabbitMqStreamConsumer"/>) is running,
/// like <see cref="RabbitMQConsumerHealthCheck"/> does for the queue consumer: Healthy while every stream
/// is read (or when the service reads none), Degraded while it starts, Unhealthy (the registration's
/// failure status) when its start-up failed, a stream's channel is closed or the broker cancelled its
/// consumer. Registered by <c>AddRabbitMQEventBus</c> as <see cref="Name"/>, without the <c>live</c> tag.
/// </summary>
internal sealed class RabbitMqStreamConsumerHealthCheck(RabbitMqStreamConsumer streamConsumer) : IHealthCheck
{
    public const string Name = "rabbitmq-stream-consumer";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var (state, error) = streamConsumer.Startup;

        var result = state switch
        {
            _ when !streamConsumer.HasSubscriptions => HealthCheckResult.Healthy("No stream subscriptions."),
            ConsumerStartupState.Failed => new HealthCheckResult(
                context.Registration.FailureStatus, "The RabbitMQ stream consumer could not start.", error),
            ConsumerStartupState.Starting => HealthCheckResult.Degraded("The RabbitMQ stream consumer is starting."),
            _ when !streamConsumer.IsConsuming => new HealthCheckResult(
                context.Registration.FailureStatus, "The RabbitMQ stream consumer is not consuming: a stream's channel is closed or the broker cancelled its consumer."),
            _ => HealthCheckResult.Healthy("Consuming every subscribed stream."),
        };

        return Task.FromResult(result);
    }
}
