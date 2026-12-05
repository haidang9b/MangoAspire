using Mango.Infrastructure.Behaviors;
using Mediator.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Products.API.Extensions;

namespace Products.API.Tests.Extensions;

public class PipelineRegistrationTests
{
    [Fact]
    public void AddServices_When_Registered_Then_IdentifiedBehaviorRunsInsideTheTransaction()
    {
        // Arrange - first registered = outermost. Registered ahead of TxBehavior, IdentifiedBehavior
        // saved processed_messages after the commit, so a crash in between re-ran the command:
        // stock reserved twice and a second StockReservedEvent under a new Id.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:productdb"] = "Host=localhost;Database=productdb"
            })
            .Build();
        var services = new ServiceCollection();

        // Act
        services.AddServices(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>), typeof(TxBehavior<,>), typeof(IdentifiedBehavior<,>)]);
    }
}
