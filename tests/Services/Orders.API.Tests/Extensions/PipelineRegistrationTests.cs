using Mango.Infrastructure.Behaviors;
using Mediator.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orders.API.Behaviours;
using Orders.API.Extensions;

namespace Orders.API.Tests.Extensions;

public class PipelineRegistrationTests
{
    [Fact]
    public void AddServices_When_Registered_Then_IdentifiedBehaviorRunsInsideTheTransaction()
    {
        // Arrange - first registered = outermost. Registered ahead of TransactionBehavior,
        // IdentifiedBehavior saved processed_messages after the commit, so a crash in between
        // re-ran the command and published a second event under a new Id.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:orderdb"] = "Host=localhost;Database=orderdb"
            })
            .Build();
        var services = new ServiceCollection();

        // Act
        services.AddServices(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>), typeof(TransactionBehavior<,>), typeof(IdentifiedBehavior<,>)]);
    }
}
