using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EventBus.RabbitMQ;

/// <summary>
/// How far a consumer's start-up has got: <see cref="RabbitMQEventBus"/>'s queue consumer, or
/// <see cref="RabbitMqStreamConsumer"/>'s stream readers.
/// </summary>
internal enum ConsumerStartupState
{
    /// <summary>Waiting for the broker (or the database), or declaring and binding the queue.</summary>
    Starting,

    /// <summary>The queue is declared, bound and consumed (every stream is read).</summary>
    Consuming,

    /// <summary>The start-up failed for a reason that is not transient; nothing is consumed.</summary>
    Failed
}

/// <summary>
/// Reports whether the service's RabbitMQ consumer is running: Healthy while it consumes, Degraded
/// while it starts, Unhealthy (the registration's failure status) when its start-up failed, its
/// channel is closed or the broker cancelled the consumer. Registered by <c>AddRabbitMQEventBus</c> as <see cref="Name"/>, without the
/// <c>live</c> tag: <c>/health</c> includes it, <c>/alive</c> does not, so a broken consumer fails
/// readiness without restarting the service.
/// </summary>
internal sealed class RabbitMQConsumerHealthCheck(RabbitMQEventBus eventBus) : IHealthCheck
{
    public const string Name = "rabbitmq-consumer";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var (state, error) = eventBus.ConsumerStartup;
        var queue = eventBus.QueueName;

        var result = state switch
        {
            ConsumerStartupState.Failed => new HealthCheckResult(
                context.Registration.FailureStatus, $"The RabbitMQ consumer for queue '{queue}' could not start.", error),
            ConsumerStartupState.Starting => HealthCheckResult.Degraded(
                $"The RabbitMQ consumer for queue '{queue}' is starting."),
            _ when !eventBus.IsConsuming => new HealthCheckResult(
                context.Registration.FailureStatus, $"The RabbitMQ consumer for queue '{queue}' is not consuming: its channel is closed or the broker cancelled it."),
            _ => HealthCheckResult.Healthy($"Consuming queue '{queue}'."),
        };

        return Task.FromResult(result);
    }
}
