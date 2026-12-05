using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Mango.Infrastructure.Tests.Outbox;

public class OutboxRelayTests
{
    [Fact]
    public async Task ExecuteAsync_When_OutboxRowCommitted_Then_PublishesWithoutWaitingForThePoll()
    {
        // Arrange - the poll interval is far longer than the test, so only the commit can wake it.
        var databaseName = Guid.NewGuid().ToString();
        var published = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventBus = new Mock<IEventBus>();
        eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback<object, CancellationToken>((e, _) => published.TrySetResult(e))
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddSingleton(eventBus.Object);
        services.AddDbContext<OutboxTestDbContext>((sp, options) => options
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(sp.GetRequiredService<OutboxInterceptor>()));
        services.AddOutbox<OutboxTestDbContext>();
        services.Configure<OutboxOptions>(options => options.PollInterval = TimeSpan.FromMinutes(10));
        await using var provider = services.BuildServiceProvider();

        var relay = provider.GetServices<IHostedService>().OfType<OutboxRelay<OutboxTestDbContext>>().Single();
        await relay.StartAsync(CancellationToken.None);
        await Task.Delay(200); // let the first, empty pass finish and start waiting

        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");

        // Act
        await using (var scope = provider.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue(@event);
            await scope.ServiceProvider.GetRequiredService<OutboxTestDbContext>().SaveChangesAsync();
        }

        var result = await published.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await relay.StopAsync(CancellationToken.None);

        // Assert
        result.ShouldBeOfType<OrderPlacedTestEvent>().Id.ShouldBe(@event.Id);
    }
}
