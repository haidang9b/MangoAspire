using Mediator.Abstractions;
using Payments.API.IntegrationHandlers;

namespace Payments.API.Tests.IntegrationHandlers;

public class CreatePaymentCommandHandlerTests
{
    private readonly Mock<ISender> _senderMock = new();

    [Fact]
    public async Task HandleAsync_When_CommandReceived_Then_SendsProcessPaymentWithTokenAndLast4()
    {
        // Arrange
        var handler = new CreatePaymentCommandHandler(_senderMock.Object, NullLogger<CreatePaymentCommandHandler>.Instance);
        var @event = new CreatePaymentCommand(
            Guid.NewGuid(), Guid.NewGuid(), 42.50m, "tok_0123456789abcdef0123456789abcdef", "1234", "test@test.com");

        // Act
        await handler.HandleAsync(@event);

        // Assert
        _senderMock.Verify(s => s.SendAsync(
            It.Is<ProcessPayment.Command>(c =>
                c.CorrelationId == @event.CorrelationId &&
                c.OrderId == @event.OrderId &&
                c.OrderTotal == 42.50m &&
                c.PaymentToken == "tok_0123456789abcdef0123456789abcdef" &&
                c.CardLast4 == "1234" &&
                c.Email == "test@test.com"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("CardNumber")]
    [InlineData("CVV")]
    [InlineData("ExpiryMonthYear")]
    public void CreatePaymentCommand_When_Inspected_Then_HasNoCardDataProperty(string cardField)
    {
        // Arrange
        var properties = typeof(CreatePaymentCommand).GetProperties();

        // Act & Assert - the command crosses RabbitMQ, so it must not carry the card.
        properties.ShouldNotContain(p => string.Equals(p.Name, cardField, StringComparison.OrdinalIgnoreCase));
    }
}
