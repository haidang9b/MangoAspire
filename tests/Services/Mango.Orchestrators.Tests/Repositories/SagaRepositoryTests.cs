namespace Mango.Orchestrators.Tests.Repositories;

public class SagaRepositoryTests
{
    private readonly SagaDbContext _dbContext;
    private readonly SagaRepository _repository;

    public SagaRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<SagaDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new SagaDbContext(options);
        _repository = new SagaRepository(_dbContext);
    }

    [Fact]
    public async Task TryStartAsync_When_NoSagaForEventOrCart_Then_InsertsAndReturnsTrue()
    {
        // Arrange
        var saga = NewSaga(cartId: Guid.NewGuid(), sourceEventId: Guid.NewGuid());

        // Act
        var started = await _repository.TryStartAsync(saga);

        // Assert
        started.ShouldBeTrue();
        (await _dbContext.CheckoutSagaStates.AsNoTracking().SingleAsync()).Id.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task TryStartAsync_When_SameEventAlreadyStartedASaga_Then_ReturnsFalse()
    {
        // Arrange: even a finished saga blocks a late redelivery of its event.
        var sourceEventId = Guid.NewGuid();
        await SeedAsync(NewSaga(Guid.NewGuid(), sourceEventId, OrderStatus.Completed));

        // Act
        var started = await _repository.TryStartAsync(NewSaga(Guid.NewGuid(), sourceEventId));

        // Assert
        started.ShouldBeFalse();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(OrderStatus.Started)]
    [InlineData(OrderStatus.OrderCreated)]
    [InlineData(OrderStatus.StockReserved)]
    public async Task TryStartAsync_When_CartHasUnfinishedSaga_Then_ReturnsFalse(OrderStatus status)
    {
        // Arrange
        var cartId = Guid.NewGuid();
        await SeedAsync(NewSaga(cartId, Guid.NewGuid(), status));

        // Act
        var started = await _repository.TryStartAsync(NewSaga(cartId, Guid.NewGuid()));

        // Assert
        started.ShouldBeFalse();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(OrderStatus.StockReservedFailed)]
    [InlineData(OrderStatus.PaymentFailed)]
    [InlineData(OrderStatus.Failed)]
    [InlineData(OrderStatus.Completed)]
    public async Task TryStartAsync_When_CartsEarlierSagaFinished_Then_StartsNewSaga(OrderStatus status)
    {
        // Arrange
        var cartId = Guid.NewGuid();
        await SeedAsync(NewSaga(cartId, Guid.NewGuid(), status));

        // Act
        var started = await _repository.TryStartAsync(NewSaga(cartId, Guid.NewGuid()));

        // Assert
        started.ShouldBeTrue();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(2);
    }

    private async Task SeedAsync(CheckoutSagaState saga)
    {
        _dbContext.CheckoutSagaStates.Add(saga);
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();
    }

    private static CheckoutSagaState NewSaga(Guid cartId, Guid sourceEventId, OrderStatus status = OrderStatus.Started) => new()
    {
        Id = Guid.NewGuid(),
        CartId = cartId,
        SourceEventId = sourceEventId,
        UserId = "user-1",
        StatusId = status,
        ContextData = "{}",
    };
}
