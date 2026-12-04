using Mango.Orchestrators.Features.CheckoutHealth;

namespace Mango.Orchestrators.Tests.Features.CheckoutHealth;

public class GetCheckoutHealthTests
{
    private readonly SagaDbContext _dbContext;

    public GetCheckoutHealthTests()
    {
        var options = new DbContextOptionsBuilder<SagaDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new SagaDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_SagasInEveryOutcome_Then_CountsStepsReachedAndWhereFailuresStopped()
    {
        // Arrange: a different count per status, so a mapping mix-up changes the totals.
        await SeedAsync(OrderStatus.Started, 1);
        await SeedAsync(OrderStatus.OrderCreated, 2);
        await SeedAsync(OrderStatus.StockReserved, 3);
        await SeedAsync(OrderStatus.Completed, 4);
        await SeedAsync(OrderStatus.StockReservedFailed, 5);
        await SeedAsync(OrderStatus.PaymentFailed, 6);
        await SeedAsync(OrderStatus.Failed, 7);

        // Act
        var result = await HandleAsync();

        // Assert
        result.IsError.ShouldBeFalse();
        var health = result.Data.ShouldNotBeNull();
        health.CheckedOut.ShouldBe(28);
        health.OrderCreated.ShouldBe(27);       // all but Started
        health.StockReserved.ShouldBe(13);      // StockReserved + Completed + PaymentFailed
        health.PaymentSucceeded.ShouldBe(4);
        health.InProgress.ShouldBe(6);          // Started + OrderCreated + StockReserved
        health.FailedAtStockReservation.ShouldBe(5);
        health.FailedAtPayment.ShouldBe(6);
        health.FailedAtUnknownStep.ShouldBe(7);
    }

    [Fact]
    public async Task HandleAsync_When_SagasInUnusedStatuses_Then_CountsThemAsInProgress()
    {
        // Arrange: the saga never sets these today, but a row in them must not be dropped.
        await SeedAsync(OrderStatus.CartCreated, 1);
        await SeedAsync(OrderStatus.PaymentInitiated, 1);

        // Act
        var result = await HandleAsync();

        // Assert
        var health = result.Data.ShouldNotBeNull();
        health.CheckedOut.ShouldBe(2);
        health.OrderCreated.ShouldBe(1);
        health.StockReserved.ShouldBe(1);
        health.PaymentSucceeded.ShouldBe(0);
        health.InProgress.ShouldBe(2);
    }

    [Fact]
    public async Task HandleAsync_When_NoSagas_Then_ReturnsAllZeros()
    {
        // Act
        var result = await HandleAsync();

        // Assert
        var health = result.Data.ShouldNotBeNull();
        health.CheckedOut.ShouldBe(0);
        health.OrderCreated.ShouldBe(0);
        health.StockReserved.ShouldBe(0);
        health.PaymentSucceeded.ShouldBe(0);
        health.InProgress.ShouldBe(0);
        health.FailedAtStockReservation.ShouldBe(0);
        health.FailedAtPayment.ShouldBe(0);
        health.FailedAtUnknownStep.ShouldBe(0);
    }

    private Task<Mango.Core.Domain.ResultModel<Mango.Orchestrators.Dtos.CheckoutHealthDto>> HandleAsync()
    {
        var handler = new GetCheckoutHealth.Query.Handler(_dbContext);
        return handler.HandleAsync(new GetCheckoutHealth.Query(), CancellationToken.None);
    }

    private async Task SeedAsync(OrderStatus status, int count)
    {
        for (var i = 0; i < count; i++)
        {
            _dbContext.CheckoutSagaStates.Add(new CheckoutSagaState
            {
                Id = Guid.NewGuid(),
                CartId = Guid.NewGuid(),
                UserId = "user-1",
                ContextData = "{}",
                StatusId = status,
                UpdatedDate = DateTime.UtcNow,
            });
        }

        await _dbContext.SaveChangesAsync();
    }
}
