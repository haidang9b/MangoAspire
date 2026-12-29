using FluentValidation;
using Mango.Infrastructure;
using Mango.Infrastructure.Behaviors;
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
        // Arrange - PERF-API-001: the checkout is not a transaction request, so the behaviour passes
        // it straight on and logs nothing at all, card data included. (The name is the evidence
        // specs/checkout-card-data AC-8 cites.)
        var logger = new RecordingLogger<TxBehavior<CheckoutDto, ResultModel<bool>>>();
        var behavior = new TxBehavior<CheckoutDto, ResultModel<bool>>(Mock.Of<IDbFacadeResolver>(), logger);

        // Act
        await behavior.HandleAsync(CreateCheckout(), Succeed, CancellationToken.None);

        // Assert
        logger.Entries.ShouldBeEmpty();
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

    [Fact]
    public async Task HandleAsync_When_CheckoutFailsValidation_Then_LogsTheFieldsButNoCustomerData()
    {
        // Arrange
        var logger = new RecordingLogger<ValidationBehavior<CheckoutDto, ResultModel<bool>>>();
        IValidator<CheckoutDto>[] validators = [new CheckoutRequestValidator()];
        var behavior = new ValidationBehavior<CheckoutDto, ResultModel<bool>>(validators, logger);
        var checkout = CreateCheckout();
        checkout.CheckoutRequestDto.Email = "not-an-email";
        checkout.CheckoutRequestDto.Phone = "0123456789012345678901234567890123456789";

        // Act
        var result = await behavior.HandleAsync(checkout, Succeed, CancellationToken.None);

        // Assert
        result.ValidationErrors.Count.ShouldBe(2);
        logger.Entries.ShouldContain(e => e.Contains("CheckoutRequestDto.Email") && e.Contains("CheckoutRequestDto.Phone"));
        logger.Entries.ShouldAllBe(e =>
            !e.Contains("not-an-email") && !e.Contains("0123456789") && !e.Contains(CardNumber) && !e.Contains(Cvv));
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
