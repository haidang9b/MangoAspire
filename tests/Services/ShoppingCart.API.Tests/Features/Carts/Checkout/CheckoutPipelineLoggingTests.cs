using FluentValidation;
using Mango.Infrastructure;
using Mango.Infrastructure.Behaviors;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using ShoppingCart.API.Features.Carts.Checkout;
using System.Text.Json;

namespace ShoppingCart.API.Tests.Features.Carts;

/// <summary>
/// The shared pipeline behaviours run for ShoppingCart's checkout command, the one command that
/// still carries the card, so they are tested with that command here.
/// </summary>
public class CheckoutPipelineLoggingTests
{
    private const string CardNumber = "4111111111111111";
    private const string Cvv = "737";

    [Fact]
    public async Task HandleAsync_When_TxBehaviorRunsCheckoutCommand_Then_LogsNoCardData()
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

        // Act
        await behavior.HandleAsync(CreateCheckout(), Succeed, CancellationToken.None);

        // Assert
        logger.Entries.ShouldNotBeEmpty();
        logger.Entries.ShouldAllBe(e => !e.Contains(CardNumber) && !e.Contains("\"CVV\""));
    }

    [Fact]
    public async Task HandleAsync_When_LoggingBehaviorRunsCheckoutCommand_Then_LogsNoCardData()
    {
        // Arrange
        var logger = new RecordingLogger<LoggingBehavior<CheckoutDto, ResultModel<bool>>>();
        var behavior = new LoggingBehavior<CheckoutDto, ResultModel<bool>>(logger);

        // Act
        await behavior.HandleAsync(CreateCheckout(), Succeed, CancellationToken.None);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains(nameof(CheckoutDto)));
        logger.Entries.ShouldAllBe(e => !e.Contains(CardNumber) && !e.Contains("\"CVV\""));
    }

    [Fact]
    public async Task HandleAsync_When_ValidationBehaviorRunsCheckoutCommand_Then_LogsNoCardData()
    {
        // Arrange
        var logger = new RecordingLogger<ValidationBehavior<CheckoutDto, ResultModel<bool>>>();
        IValidator<CheckoutDto>[] validators = [new CheckoutRequestValidator()];
        var behavior = new ValidationBehavior<CheckoutDto, ResultModel<bool>>(validators, logger);

        // Act
        await behavior.HandleAsync(CreateCheckout(), Succeed, CancellationToken.None);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains(nameof(CheckoutDto)));
        logger.Entries.ShouldAllBe(e => !e.Contains(CardNumber) && !e.Contains("\"CVV\""));
    }

    private static Task<ResultModel<bool>> Succeed() => Task.FromResult(ResultModel<bool>.Create(true));

    private static CheckoutDto CreateCheckout() => new()
    {
        CheckoutRequestDto = new CheckoutRequestDto
        {
            FirstName = "Test",
            LastName = "User",
            Email = "test@user.com",
            Phone = "1234567890",
            CardNumber = CardNumber,
            CVV = Cvv,
            ExpiryMonthYear = "12/30"
        }
    };

    /// <summary>
    /// Keeps each entry as a destructuring sink would write it: the message plus every structured
    /// value, objects serialised in full (what <c>{@Value}</c> means to Serilog, for example).
    /// </summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.Select(p => $"{p.Key}={Render(p.Value)}")
                : [];

            Entries.Add(string.Join(" | ", [formatter(state, exception), .. values]));
        }

        private static string? Render(object? value) => value switch
        {
            null or string or ValueType => Convert.ToString(value),
            _ => JsonSerializer.Serialize(value, value.GetType())
        };
    }
}
