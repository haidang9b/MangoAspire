namespace Payments.API.Tests.Features;

public class ProcessPaymentTests
{
    private readonly Mock<IEventBus> _eventBusMock;
    private readonly Mock<IOptionsMonitor<PaymentOptions>> _optionsMock;
    private readonly ILogger<ProcessPayment.Handler> _logger;

    public ProcessPaymentTests()
    {
        _eventBusMock = new Mock<IEventBus>();
        _optionsMock = new Mock<IOptionsMonitor<PaymentOptions>>();
        _logger = NullLogger<ProcessPayment.Handler>.Instance;
    }

    [Fact]
    public async Task HandleAsync_When_PaymentOptionsSucceed_Then_PublishesSuccessEventAndReturnsTrue()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, _logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = correlationId,
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = "tok_test_0001",
            CardLast4 = "1234",
            Email = "test@test.com"
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        // Called with CancellationToken.None, so a cancellable token proves the publish is bounded.
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentSucceededEvent>(e => e.CorrelationId == correlationId), It.Is<CancellationToken>(t => t.CanBeCanceled)), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_PaymentOptionsFail_Then_PublishesFailedEventAndReturnsFalseWithError()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = false });

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, _logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = correlationId,
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = "tok_test_0001",
            CardLast4 = "1234",
            Email = "test@test.com"
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeTrue();
        result.Data.ShouldBeFalse();
        result.ErrorMessage.ShouldBe("Payment declined");

        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentFailedEvent>(e => e.CorrelationId == correlationId && e.Reason == "Payment declined"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_When_PaymentTokenMissing_Then_PublishesFailedEventEvenIfPaymentsWouldSucceed(string? paymentToken)
    {
        // Arrange - a CreatePaymentCommand queued before SEC-PCI-001 arrives without a token.
        var correlationId = Guid.NewGuid();
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, _logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = correlationId,
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = paymentToken,
            Email = "test@test.com"
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert - declined, so the saga compensates; not a thrown error that dead-letters it.
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe(ProcessPayment.Handler.MissingPaymentTokenReason);
        // Called with CancellationToken.None, so a cancellable token proves the publish is bounded.
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentFailedEvent>(e =>
            e.CorrelationId == correlationId && e.Reason == ProcessPayment.Handler.MissingPaymentTokenReason),
            It.Is<CancellationToken>(t => t.CanBeCanceled)), Times.Once);
        _eventBusMock.Verify(x => x.PublishAsync(It.IsAny<PaymentSucceededEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_When_PaymentTokenMissing_Then_DeclinesWithoutLoggingACharge(string? paymentToken)
    {
        // Arrange - the decline must come before the simulated charge and its log line.
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = paymentToken,
            Email = "test@test.com"
        };

        // Act
        await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains("no payment token"));
        logger.Entries.ShouldNotContain(e => e.Contains("Charging order"));
    }

    [Fact]
    public async Task HandleAsync_When_PaymentTokenPresent_Then_LogsTheCharge()
    {
        // Arrange - the counterpart, so the test above cannot pass on a renamed log line.
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = "tok_test_0001",
            Email = "test@test.com"
        };

        // Act
        await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains("Charging order"));
    }

    [Theory]
    [InlineData("tok_test_0001", 100, true)]
    [InlineData(null, 100, true)]
    [InlineData("tok_test_0001", 0, true)]
    [InlineData("tok_test_0001", -5, true)]
    public void Validate_When_CommandHasCorrelationId_Then_LeavesTokenAndTotalToHandler(string? paymentToken, decimal orderTotal, bool expectedValid)
    {
        // Arrange - a validation failure dead-letters the command and strands the saga, so only a
        // missing CorrelationId (nobody to tell) is a validation error.
        var validator = new ProcessPayment.Validator();
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            OrderTotal = orderTotal,
            PaymentToken = paymentToken,
            Email = "test@test.com"
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBe(expectedValid);
    }

    [Fact]
    public void Validate_When_CorrelationIdMissing_Then_IsInvalid()
    {
        // Arrange
        var validator = new ProcessPayment.Validator();
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.Empty,
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = "tok_test_0001",
            Email = "test@test.com"
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    public async Task HandleAsync_When_OrderTotalNotPositive_Then_PublishesFailedEventWithoutCharging(decimal orderTotal)
    {
        // Arrange - a zero-total checkout (a coupon worth the whole cart) used to fail validation
        // here, dead-letter, and leave the saga holding the reserved stock.
        var correlationId = Guid.NewGuid();
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });
        var logger = new RecordingLogger<ProcessPayment.Handler>();

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = correlationId,
            OrderId = Guid.NewGuid(),
            OrderTotal = orderTotal,
            PaymentToken = "tok_test_0001",
            Email = "test@test.com"
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert - declined, so the saga releases the stock and cancels the order.
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe(ProcessPayment.Handler.NonPositiveTotalReason);
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentFailedEvent>(e =>
            e.CorrelationId == correlationId && e.Reason == ProcessPayment.Handler.NonPositiveTotalReason),
            It.Is<CancellationToken>(t => t.CanBeCanceled)), Times.Once);
        _eventBusMock.Verify(x => x.PublishAsync(It.IsAny<PaymentSucceededEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        logger.Entries.ShouldNotContain(e => e.Contains("Charging order"));
    }

    [Fact]
    public async Task HandleAsync_When_OrderIdMissing_Then_PublishesFailedEventWithoutCharging()
    {
        // Arrange
        var correlationId = Guid.NewGuid();
        _optionsMock.Setup(x => x.CurrentValue).Returns(new PaymentOptions { PaymentSucceeded = true });

        var handler = new ProcessPayment.Handler(_eventBusMock.Object, _optionsMock.Object, _logger);
        var command = new ProcessPayment.Command
        {
            CorrelationId = correlationId,
            OrderId = Guid.Empty,
            OrderTotal = 100,
            PaymentToken = "tok_test_0001",
            Email = "test@test.com"
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldBe(ProcessPayment.Handler.MissingOrderReason);
        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentFailedEvent>(e =>
            e.CorrelationId == correlationId && e.Reason == ProcessPayment.Handler.MissingOrderReason),
            It.IsAny<CancellationToken>()), Times.Once);
        _eventBusMock.Verify(x => x.PublishAsync(It.IsAny<PaymentSucceededEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("CardNumber")]
    [InlineData("CVV")]
    [InlineData("ExpiryMonthYear")]
    public void Command_When_Inspected_Then_HasNoCardDataProperty(string cardField)
    {
        // Arrange
        var properties = typeof(ProcessPayment.Command).GetProperties();

        // Act & Assert - Payments works from the token only.
        properties.ShouldNotContain(p => string.Equals(p.Name, cardField, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Keeps each formatted log message.</summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }
}
