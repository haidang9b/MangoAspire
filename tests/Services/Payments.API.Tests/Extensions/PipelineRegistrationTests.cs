using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Outbox;
using Mediator.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Payments.API.Data;
using Payments.API.Extensions;

namespace Payments.API.Tests.Extensions;

public class PipelineRegistrationTests
{
    private static ServiceCollection AddServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:paymentdb"] = "Host=localhost;Database=paymentdb"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddServices(configuration);
        return services;
    }

    [Fact]
    public void AddServices_When_Registered_Then_BehavioursRunLoggingValidationThenTransaction()
    {
        // Arrange - first registered = outermost. The payment row is the idempotency record, so there
        // is no IdentifiedBehavior.

        // Act
        var services = AddServices();

        // Assert
        services.Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>), typeof(TxBehavior<,>)]);
    }

    [Fact]
    public void AddServices_When_Registered_Then_RegistersTheOutboxAndItsRelay()
    {
        // Arrange & Act
        var services = AddServices();

        // Assert - payment results are enqueued, and the relay publishes them.
        services.ShouldContain(d => d.ServiceType == typeof(IOutbox));
        services.ShouldContain(d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType == typeof(OutboxRelay<PaymentDbContext>));
        // ProcessPayment.Handler takes the clock that AddOutbox registers.
        services.ShouldContain(d => d.ServiceType == typeof(TimeProvider));
    }
}
