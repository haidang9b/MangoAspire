using EventBus.RabbitMQ;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mango.Orchestrators.Tests.Extensions;

/// <summary>
/// REL-SAGA-002: the orchestrator's <c>AddRabbitMQEventBus</c> call (in <c>AddIntegrationEvents</c>) registers the
/// consumer health check that ServiceDefaults serves on <c>/health</c>. Lives here because this
/// project has the host builder; the check itself is tested in EventBus.RabbitMQ.Tests.
/// </summary>
public class ConsumerHealthCheckRegistrationTests
{
    [Fact]
    public void AddRabbitMQEventBus_When_Registered_Then_AddsTheConsumerCheckToHealthButNotToAlive()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:eventbus"] = "amqp://guest:guest@localhost:5672";

        // Act
        builder.AddRabbitMQEventBus("eventbus");
        using var provider = builder.Services.BuildServiceProvider();

        // Assert - ServiceDefaults maps /health to every check and /alive to the checks tagged "live",
        // so a consumer that could not start fails readiness without restarting the service.
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Where(r => r.Name == "rabbitmq-consumer")
            .ShouldHaveSingleItem();
        registration.Tags.ShouldNotContain("live");
        registration.FailureStatus.ShouldBe(HealthStatus.Unhealthy);
    }
}
