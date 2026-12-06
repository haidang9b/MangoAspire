using Mango.Infrastructure.Outbox;
using Mango.Orchestrators.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Mango.Orchestrators.Tests.Sagas;

public class SagaTimeoutSweeperTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SweepAsync_When_SagasStuckPastTheTimeout_Then_TimesOutEachAndLeavesTheRest()
    {
        // Arrange - the real repository, orchestrator and outbox over EF InMemory, as in the service.
        var databaseName = Guid.NewGuid().ToString();
        await using var provider = BuildProvider(services =>
        {
            services.AddDbContext<SagaDbContext>(options => options.UseInMemoryDatabase(databaseName));
            services.AddScoped<IOutbox>(sp => new DbContextOutbox(sp.GetRequiredService<SagaDbContext>()));
            services.AddScoped<ISagaRepository, SagaRepository>();
            services.AddScoped<ICheckoutSagaOrchestrator, CheckoutSagaOrchestrator>();
        });
        var timeout = new SagaTimeoutOptions().Timeout;
        var started = await SeedAsync(provider, OrderStatus.Started, Now - timeout - TimeSpan.FromMinutes(1));
        var orderCreated = await SeedAsync(provider, OrderStatus.OrderCreated, Now - timeout - TimeSpan.FromMinutes(2));
        var stockReserved = await SeedAsync(provider, OrderStatus.StockReserved, Now - timeout - TimeSpan.FromMinutes(3));
        var recent = await SeedAsync(provider, OrderStatus.StockReserved, Now - TimeSpan.FromMinutes(1));
        var completed = await SeedAsync(provider, OrderStatus.Completed, Now - TimeSpan.FromDays(1));

        // Act
        var compensated = await CreateSweeper(provider).SweepAsync(CancellationToken.None);

        // Assert
        compensated.ShouldBe(3);
        await using var scope = provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SagaDbContext>();
        var statuses = await dbContext.CheckoutSagaStates.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.StatusId);
        statuses[started].ShouldBe(OrderStatus.TimedOut);
        statuses[orderCreated].ShouldBe(OrderStatus.TimedOut);
        statuses[stockReserved].ShouldBe(OrderStatus.TimedOut);
        statuses[recent].ShouldBe(OrderStatus.StockReserved);
        statuses[completed].ShouldBe(OrderStatus.Completed);
        var restores = (await dbContext.Set<OutboxMessage>().AsNoTracking().ToListAsync())
            .Select(m => m.Deserialize()).OfType<CheckoutFailedEvent>().Select(e => e.CorrelationId);
        restores.ShouldBe([started, orderCreated, stockReserved], ignoreOrder: true);
    }

    [Theory]
    [InlineData(null)]          // starting, failed, or its channel closed (e.g. a broker outage)
    [InlineData(1)]             // the orchestrator restarted a minute ago
    [InlineData(14)]            // not yet a whole timeout
    public async Task SweepAsync_When_ConsumerHasNotConsumedForAWholeTimeout_Then_TimesOutNothing(int? minutesConsuming)
    {
        // Arrange (OQ-8): replies that waited in the queue during a restart or an outage must get a
        // full timeout to arrive before any saga is compensated.
        var repository = new Mock<ISagaRepository>();
        await using var provider = BuildProvider(services => services.AddSingleton(repository.Object));
        var consumingSince = minutesConsuming is { } minutes ? Now - TimeSpan.FromMinutes(minutes) : (DateTimeOffset?)null;

        // Act
        var compensated = await CreateSweeper(provider, consumerStatus: new FixedConsumerStatus(consumingSince))
            .SweepAsync(CancellationToken.None);

        // Assert
        compensated.ShouldBe(0);
        repository.Verify(r => r.FindStuckAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SweepAsync_When_ConsumerHasConsumedForAWholeTimeout_Then_Sweeps()
    {
        // Arrange
        var repository = new Mock<ISagaRepository>();
        repository.Setup(r => r.FindStuckAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        await using var provider = BuildProvider(services => services.AddSingleton(repository.Object));
        var timeout = new SagaTimeoutOptions().Timeout;

        // Act
        await CreateSweeper(provider, consumerStatus: new FixedConsumerStatus(Now - timeout)).SweepAsync(CancellationToken.None);

        // Assert
        repository.Verify(r => r.FindStuckAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SweepAsync_When_OrchestratorJustRestartedWithAPaidSagaStuck_Then_LeavesItForItsQueuedReply()
    {
        // Arrange (review C1, scenario A): down 20 minutes, PaymentSucceededEvent waiting in the queue.
        var databaseName = Guid.NewGuid().ToString();
        await using var provider = BuildProvider(services =>
        {
            services.AddDbContext<SagaDbContext>(options => options.UseInMemoryDatabase(databaseName));
            services.AddScoped<IOutbox>(sp => new DbContextOutbox(sp.GetRequiredService<SagaDbContext>()));
            services.AddScoped<ISagaRepository, SagaRepository>();
            services.AddScoped<ICheckoutSagaOrchestrator, CheckoutSagaOrchestrator>();
        });
        var stockReserved = await SeedAsync(provider, OrderStatus.StockReserved, Now - TimeSpan.FromMinutes(20));

        // Act - the consumer came up with the orchestrator, a moment ago.
        var compensated = await CreateSweeper(provider, consumerStatus: new FixedConsumerStatus(Now - TimeSpan.FromSeconds(5)))
            .SweepAsync(CancellationToken.None);

        // Assert
        compensated.ShouldBe(0);
        await using var scope = provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SagaDbContext>();
        (await dbContext.CheckoutSagaStates.AsNoTracking().SingleAsync(s => s.Id == stockReserved)).StatusId.ShouldBe(OrderStatus.StockReserved);
        (await dbContext.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task SweepAsync_When_Sweeping_Then_LooksForSagasOlderThanTheTimeoutInBatches()
    {
        // Arrange
        var repository = new Mock<ISagaRepository>();
        repository.Setup(r => r.FindStuckAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        await using var provider = BuildProvider(services => services.AddSingleton(repository.Object));
        var options = new SagaTimeoutOptions { Timeout = TimeSpan.FromMinutes(30), BatchSize = 7 };

        // Act
        await CreateSweeper(provider, options).SweepAsync(CancellationToken.None);

        // Assert
        repository.Verify(r => r.FindStuckAsync((Now - TimeSpan.FromMinutes(30)).UtcDateTime, 7, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SweepAsync_When_OneSagaFails_Then_StillTimesOutTheOthers()
    {
        // Arrange
        var failing = Guid.NewGuid();
        var others = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var repository = new Mock<ISagaRepository>();
        repository.Setup(r => r.FindStuckAsync(It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([others[0], failing, others[1]]);
        var orchestrator = new Mock<ICheckoutSagaOrchestrator>();
        orchestrator.Setup(o => o.TimeOutAsync(It.IsAny<Guid>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        orchestrator.Setup(o => o.TimeOutAsync(failing, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Context data is null or invalid"));
        await using var provider = BuildProvider(services =>
        {
            services.AddSingleton(repository.Object);
            services.AddSingleton(orchestrator.Object);
        });

        // Act
        var compensated = await CreateSweeper(provider).SweepAsync(CancellationToken.None);

        // Assert
        compensated.ShouldBe(2);
        foreach (var sagaId in others)
        {
            orchestrator.Verify(o => o.TimeOutAsync(sagaId, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    [Fact]
    public void SagaTimeoutOptions_When_NotConfigured_Then_UsesTheDecidedDefaults()
    {
        // Arrange
        var configuration = Configuration();
        var services = new ServiceCollection();
        services.AddSingleton(configuration); // the host registers it; BindConfiguration reads it

        // Act
        services.AddServices(configuration);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<SagaTimeoutOptions>>().Value;

        // Assert
        options.Timeout.ShouldBe(TimeSpan.FromMinutes(15));
        options.SweepInterval.ShouldBe(TimeSpan.FromMinutes(1));
        options.BatchSize.ShouldBe(50);
        services.ShouldContain(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(SagaTimeoutSweeper));
    }

    [Fact]
    public void SagaTimeoutOptions_When_Configured_Then_BindsTheSagaTimeoutSection()
    {
        // Arrange
        var configuration = Configuration(("SagaTimeout:Timeout", "00:00:30"), ("SagaTimeout:SweepInterval", "00:00:05"), ("SagaTimeout:BatchSize", "10"));
        var services = new ServiceCollection();
        services.AddSingleton(configuration);

        // Act
        services.AddServices(configuration);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<SagaTimeoutOptions>>().Value;

        // Assert
        options.Timeout.ShouldBe(TimeSpan.FromSeconds(30));
        options.SweepInterval.ShouldBe(TimeSpan.FromSeconds(5));
        options.BatchSize.ShouldBe(10);
    }

    [Theory]
    [InlineData("SagaTimeout:Timeout", "00:00:00")]
    [InlineData("SagaTimeout:SweepInterval", "-00:00:01")]
    [InlineData("SagaTimeout:BatchSize", "0")]
    public void SagaTimeoutOptions_When_NotPositive_Then_FailsValidation(string key, string value)
    {
        // Arrange - ValidateOnStart runs this same validation when the host starts.
        var configuration = Configuration((key, value));
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddServices(configuration);
        using var provider = services.BuildServiceProvider();

        // Act
        var act = () => provider.GetRequiredService<IOptions<SagaTimeoutOptions>>().Value;

        // Assert
        act.ShouldThrow<OptionsValidationException>();
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(
                settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            {
                ["ConnectionStrings:sagaorchestratorsdb"] = "Host=localhost;Database=sagaorchestratorsdb"
            })
            .Build();

    private static ServiceProvider BuildProvider(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        configure(services);
        return services.BuildServiceProvider();
    }

    /// <summary>A sweeper whose consumer has been consuming for a day, unless told otherwise.</summary>
    private static SagaTimeoutSweeper CreateSweeper(
        IServiceProvider provider, SagaTimeoutOptions? options = null, IEventBusConsumerStatus? consumerStatus = null) => new(
        provider.GetRequiredService<IServiceScopeFactory>(),
        consumerStatus ?? new FixedConsumerStatus(Now - TimeSpan.FromDays(1)),
        Options.Create(options ?? new SagaTimeoutOptions()),
        new FixedTimeProvider(Now),
        NullLogger<SagaTimeoutSweeper>.Instance);

    private static async Task<Guid> SeedAsync(IServiceProvider provider, OrderStatus status, DateTimeOffset updatedDate)
    {
        await using var scope = provider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SagaDbContext>();
        var cartId = Guid.NewGuid();
        var checkedOut = new CartCheckedOutEvent
        {
            CartId = cartId,
            UserId = "user-1",
            CouponCode = "",
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
            PaymentToken = "tok_test_0003",
            CartDetails = [new CartCheckedOutEvent.CartDetailsDto { CartHeaderId = cartId, ProductId = Guid.NewGuid(), Count = 1 }],
        };
        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = cartId,
            SourceEventId = checkedOut.Id,
            OrderId = status == OrderStatus.Started ? null : Guid.NewGuid(),
            UserId = checkedOut.UserId,
            StatusId = status,
            UpdatedDate = updatedDate.UtcDateTime,
            ContextData = JsonSerializer.Serialize(checkedOut),
        };
        dbContext.CheckoutSagaStates.Add(saga);
        await dbContext.SaveChangesAsync();
        return saga.Id;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedConsumerStatus(DateTimeOffset? consumingSince) : IEventBusConsumerStatus
    {
        public DateTimeOffset? ConsumingSince => consumingSince;
    }
}
