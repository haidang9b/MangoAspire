using Coupons.API.Extensions;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.ProcessedMessages;
using Mediator.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Coupons.API.Tests.Extensions;

public class PipelineRegistrationTests
{
    [Fact]
    public void AddServices_When_Registered_Then_IdentifiedBehaviorRunsInsideTheTransaction()
    {
        // Arrange - first registered = outermost. Inside TxBehavior, a handled OrderCancelledEvent is
        // recorded in the same commit as the coupon use it gave back, so a redelivery is skipped.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:coupondb"] = "Host=localhost;Database=coupondb"
            })
            .Build();
        var services = new ServiceCollection();

        // Act
        services.AddServices(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>), typeof(TxBehavior<,>), typeof(IdentifiedBehavior<,>)]);
        services.ShouldContain(d => d.ServiceType == typeof(IProcessedMessageRepository));
    }
}
