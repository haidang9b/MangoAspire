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
            PaymentToken = "tok_0123456789abcdef0123456789abcdef",
            CardLast4 = "1234",
            Email = "test@test.com"
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentSucceededEvent>(e => e.CorrelationId == correlationId)), Times.Once);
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
            PaymentToken = "tok_0123456789abcdef0123456789abcdef",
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

        _eventBusMock.Verify(x => x.PublishAsync(It.Is<PaymentFailedEvent>(e => e.CorrelationId == correlationId && e.Reason == "Payment declined")), Times.Once);
    }

    [Theory]
    [InlineData("tok_0123456789abcdef0123456789abcdef", true)]
    [InlineData("", false)]
    public void Validate_When_PaymentTokenGiven_Then_ValidOnlyIfNotEmpty(string paymentToken, bool expectedValid)
    {
        // Arrange
        var validator = new ProcessPayment.Validator();
        var command = new ProcessPayment.Command
        {
            CorrelationId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            OrderTotal = 100,
            PaymentToken = paymentToken,
            Email = "test@test.com"
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBe(expectedValid);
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
}
