using Mango.Core.Domain;
using Mango.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Orders.API.Behaviours;

namespace Orders.API.Tests.Behaviours;

public class TransactionBehaviorTests
{
    private const string PaymentToken = "tok_do-not-log-0123456789abcdef";
    private const string Email = "do-not-log@example.com";

    [Fact]
    public async Task HandleAsync_When_CommandRuns_Then_LogsTypeNameButNoRequestBody()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new OrdersDbContext(options);

        // An ambient transaction makes the behaviour log and then defer to it, so the test needs
        // no relational provider.
        var database = new Mock<DatabaseFacade>(dbContext);
        database.Setup(d => d.CurrentTransaction).Returns(Mock.Of<IDbContextTransaction>());
        var dbFacadeResolver = new Mock<IDbFacadeResolver>();
        dbFacadeResolver.Setup(r => r.Database).Returns(database.Object);

        var logger = new RecordingLogger<TransactionBehavior<CreateOrder.Command, ResultModel<Guid>>>();
        var behavior = new TransactionBehavior<CreateOrder.Command, ResultModel<Guid>>(
            dbFacadeResolver.Object, logger, new Mock<IIntegrationEventService>().Object);

        var command = new CreateOrder.Command
        {
            CorrelationId = Guid.NewGuid(),
            Event = new CartCheckedOutEvent
            {
                UserId = "user-1",
                CouponCode = "",
                FirstName = "First",
                LastName = "Last",
                Email = Email,
                PaymentToken = PaymentToken,
                CardLast4 = "1111"
            }
        };

        // Act
        await behavior.HandleAsync(command, () => Task.FromResult(ResultModel<Guid>.Create(Guid.NewGuid())), CancellationToken.None);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains(typeof(CreateOrder.Command).FullName!));
        logger.Entries.ShouldAllBe(e => !e.Contains(PaymentToken) && !e.Contains(Email));
    }

    /// <summary>Keeps each entry as an exporter would see it: message plus every structured value.</summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.Select(p => $"{p.Key}={Convert.ToString(p.Value)}")
                : [];

            Entries.Add(string.Join(" | ", [formatter(state, exception), .. values]));
        }
    }
}
