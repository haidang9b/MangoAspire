using Mango.Infrastructure;
using Mango.Infrastructure.Behaviors;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using ShoppingCart.API.Features.Carts.Checkout;

namespace ShoppingCart.API.Tests.Features.Carts;

/// <summary>
/// The shared <see cref="TxBehavior{TRequest, TResponse}"/> runs for ShoppingCart's checkout
/// command, the one command that still carries the card, so it is tested with that command here.
/// </summary>
public class CheckoutTxBehaviorLoggingTests
{
    private const string CardNumber = "4111111111111111";
    private const string Cvv = "737";

    [Fact]
    public async Task HandleAsync_When_CheckoutCommandRuns_Then_LogsNoCardData()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new ShoppingCartDbContext(options);

        // An ambient transaction makes the behaviour log and then defer to it, so the test needs
        // no relational provider.
        var database = new Mock<DatabaseFacade>(dbContext);
        database.Setup(d => d.CurrentTransaction).Returns(Mock.Of<IDbContextTransaction>());
        var dbFacadeResolver = new Mock<IDbFacadeResolver>();
        dbFacadeResolver.Setup(r => r.Database).Returns(database.Object);

        var logger = new RecordingLogger<TxBehavior<CheckoutDto, ResultModel<bool>>>();
        var behavior = new TxBehavior<CheckoutDto, ResultModel<bool>>(dbFacadeResolver.Object, logger);

        var command = new CheckoutDto
        {
            CheckoutRequestDto = new CheckoutRequestDto
            {
                FirstName = "Test",
                LastName = "User",
                Email = "test@user.com",
                CardNumber = CardNumber,
                CVV = Cvv,
                ExpiryMonthYear = "12/30"
            }
        };

        // Act
        await behavior.HandleAsync(command, () => Task.FromResult(ResultModel<bool>.Create(true)), CancellationToken.None);

        // Assert
        logger.Entries.ShouldNotBeEmpty();
        logger.Entries.ShouldAllBe(e => !e.Contains(CardNumber) && !e.Contains("\"CVV\""));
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
