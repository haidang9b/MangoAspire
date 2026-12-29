using FluentValidation;
using Mango.Core.Domain;
using Mediator.Abstractions;
using Payments.API.IntegrationHandlers;
using System.Text.Json;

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
            Guid.NewGuid(), Guid.NewGuid(), 42.50m, "tok_test_0001", "1234", "test@test.com");

        // Act
        await handler.HandleAsync(@event, CancellationToken.None);

        // Assert
        _senderMock.Verify(s => s.SendAsync(
            It.Is<ProcessPayment.Command>(c =>
                c.CorrelationId == @event.CorrelationId &&
                c.OrderId == @event.OrderId &&
                c.OrderTotal == 42.50m &&
                c.PaymentToken == "tok_test_0001" &&
                c.CardLast4 == "1234" &&
                c.Email == "test@test.com"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_GivenTheConsumerToken_Then_PassesItToTheMediator()
    {
        // Arrange - REFACTOR-CONFIG-001: a shutdown cancels the payment command in progress.
        var handler = new CreatePaymentCommandHandler(_senderMock.Object, NullLogger<CreatePaymentCommandHandler>.Instance);
        using var consumerStopping = new CancellationTokenSource();

        // Act
        await handler.HandleAsync(
            new CreatePaymentCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, "tok_test_0002", "4242", "test@test.com"),
            consumerStopping.Token);

        // Assert
        _senderMock.Verify(s => s.SendAsync(It.IsAny<ProcessPayment.Command>(), consumerStopping.Token), Times.Once);
    }

    [Theory]
    // Queued in RabbitMQ before SEC-PCI-001, card fields included.
    [InlineData("""{"CorrelationId":"44444444-0000-0000-0000-000000000001","OrderId":"55555555-0000-0000-0000-000000000001","OrderTotal":42.50,"CardNumber":"4111111111111111","CVV":"737","ExpiryMonthYear":"12/30","Email":"test@test.com"}""")]
    // A pending outbox row after the ScrubCardDataFromOutbox migration, as PostgreSQL wrote it.
    [InlineData("""{"Id": "00000000-0000-0000-0000-0000000000b2", "Email": "test@test.com", "OrderId": "55555555-0000-0000-0000-000000000001", "OrderTotal": 42.50, "CreationDate": "2026-12-04T09:05:00Z", "CorrelationId": "44444444-0000-0000-0000-000000000001"}""")]
    public async Task HandleAsync_When_PreTokenMessageArrives_Then_ForwardsWithoutTokenOrCard(string json)
    {
        // Arrange - a CreatePaymentCommand from before SEC-PCI-001, read as the event bus reads it.
        var @event = JsonSerializer.Deserialize<CreatePaymentCommand>(json, new EventBusSubscriptionInfo().JsonSerializerOptions);
        var handler = new CreatePaymentCommandHandler(_senderMock.Object, NullLogger<CreatePaymentCommandHandler>.Instance);

        // Act
        await handler.HandleAsync(@event!, CancellationToken.None);

        // Assert - no token reaches ProcessPayment, whose handler then declines the payment.
        _senderMock.Verify(s => s.SendAsync(
            It.Is<ProcessPayment.Command>(c => c.PaymentToken == null && c.CardLast4 == null && c.OrderTotal == 42.50m),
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

    [Fact]
    public async Task HandleAsync_When_ProcessPaymentFailsValidation_Then_ThrowsSoTheMessageIsDeadLettered()
    {
        // Arrange - REFACTOR-VALIDATION-001: validation returns its failure; acked, the message would be lost.
        _senderMock.Setup(s => s.SendAsync(It.IsAny<ProcessPayment.Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<bool>.Invalid([new ValidationError("Id", "NotEmptyValidator", "invalid")]));
        var handler = new CreatePaymentCommandHandler(_senderMock.Object, NullLogger<CreatePaymentCommandHandler>.Instance);

        // Act
        var act = () => handler.HandleAsync(new CreatePaymentCommand(Guid.NewGuid(), Guid.NewGuid(), 10m, "tok_test_0003", "4242", "test@test.com"), CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<ValidationException>();
    }
}
