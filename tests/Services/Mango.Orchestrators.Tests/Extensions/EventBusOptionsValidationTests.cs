using EventBus.RabbitMQ;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mango.Orchestrators.Tests.Extensions;

/// <summary>
/// REFACTOR-CONFIG-001: <c>AddRabbitMQEventBus</c> validates the <c>EventBus</c> and
/// <c>EventBus:Stream</c> settings when the host starts. Lives here, next to
/// <see cref="ConsumerHealthCheckRegistrationTests"/>, because this project has the host builder.
/// </summary>
public class EventBusOptionsValidationTests
{
    [Theory]
    [InlineData("EventBus:SubscriptionClientName", null)]
    [InlineData("EventBus:SubscriptionClientName", "")]
    [InlineData("EventBus:SubscriptionClientName", "   ")]
    [InlineData("EventBus:DomainName", null)]
    [InlineData("EventBus:DomainName", "")]
    public async Task StartAsync_When_QueueOrExchangeNameIsMissing_Then_ThrowsNamingTheKey(string key, string? value)
    {
        // Arrange
        using var host = BuildHost(new() { [key] = value });

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain(key);
    }

    [Theory]
    [InlineData("EventBus:RetryCount", "-1")]
    [InlineData("EventBus:PublishAttemptTimeout", "00:00:00")]
    [InlineData("EventBus:Stream:PrefetchCount", "0")]
    [InlineData("EventBus:Stream:CheckpointEveryMessages", "0")]
    [InlineData("EventBus:Stream:CheckpointInterval", "00:00:00")]
    [InlineData("EventBus:Stream:CheckpointInterval", "-00:00:01")]
    [InlineData("EventBus:Stream:HandlerRetryCount", "-1")]
    public async Task StartAsync_When_TuningValueIsOutOfRange_Then_ThrowsNamingTheKey(string key, string value)
    {
        // Arrange
        using var host = BuildHost(new() { [key] = value });

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain(key);
    }

    [Fact]
    public async Task ValidateAsync_When_OnlyTheTwoNamesAreSet_Then_TheDefaultsPass()
    {
        // Arrange - what every consuming service's appsettings.json supplies.
        using var host = BuildHost([]);

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

        // Assert
        var stream = host.Services.GetRequiredService<IOptions<StreamConsumerOptions>>().Value;
        stream.PrefetchCount.ShouldBe((ushort)100);
        host.Services.GetRequiredService<IOptions<EventBusOptions>>().Value.SubscriptionClientName
            .ShouldBe("orders-domain.queue");
    }

    private static IHost BuildHost(Dictionary<string, string?> overrides)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:eventbus"] = "amqp://guest:guest@localhost:5672",
            ["EventBus:DomainName"] = "orders-domain.events",
            ["EventBus:SubscriptionClientName"] = "orders-domain.queue",
        };
        foreach (var (key, value) in overrides)
        {
            // null means the key is absent, as in a file that does not set it.
            if (value is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = value;
            }
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddRabbitMQEventBus("eventbus");
        return builder.Build();
    }
}
