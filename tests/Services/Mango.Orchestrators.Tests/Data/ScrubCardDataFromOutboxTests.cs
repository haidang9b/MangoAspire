using EventBus.Events;
using Mango.Infrastructure.Outbox;

namespace Mango.Orchestrators.Tests.Data;

/// <summary>
/// Outbox rows as the <c>ScrubCardDataFromOutbox</c> migration leaves them. Each payload is the
/// exact text PostgreSQL wrote when the migration ran on a pre-change row (jsonb re-serialises it:
/// keys reordered, spaces after separators).
/// </summary>
public class ScrubCardDataFromOutboxTests
{
    private const string ScrubbedCreateOrderCommand =
        """{"Id": "00000000-0000-0000-0000-0000000000b1", "Event": {"Id": "00000000-0000-0000-0000-0000000000a1", "Email": "user@example.com", "Phone": null, "CartId": "11111111-0000-0000-0000-000000000001", "UserId": "user-1", "LastName": "Last", "FirstName": "First", "CouponCode": "", "OrderTotal": 42.50, "PickupDate": "2026-12-04T10:00:00", "CartDetails": [{"Id": "22222222-0000-0000-0000-000000000001", "Count": 2, "ProductId": "33333333-0000-0000-0000-000000000001", "CartHeaderId": "11111111-0000-0000-0000-000000000001"}], "CreationDate": "2026-12-04T09:00:00Z", "DiscountTotal": 0, "CartTotalItems": 2}, "CartId": "11111111-0000-0000-0000-000000000001", "CreationDate": "2026-12-04T09:00:01Z", "CorrelationId": "44444444-0000-0000-0000-000000000001"}""";

    private const string ScrubbedCreatePaymentCommand =
        """{"Id": "00000000-0000-0000-0000-0000000000b2", "Email": "user@example.com", "OrderId": "55555555-0000-0000-0000-000000000001", "OrderTotal": 42.50, "CreationDate": "2026-12-04T09:05:00Z", "CorrelationId": "44444444-0000-0000-0000-000000000001"}""";

    [Fact]
    public async Task Deserialize_When_PendingCreateOrderCommandWasScrubbed_Then_RelayRebuildsItWithoutTokenOrCard()
    {
        // Arrange
        var template = new CreateOrderCommand(Guid.NewGuid(), Guid.NewGuid(), new CartCheckedOutEvent
        {
            UserId = "user-1",
            CouponCode = "",
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
        });
        var row = await StoreAndReloadAsync(template, ScrubbedCreateOrderCommand);

        // Act - what the relay publishes.
        var command = row.Deserialize().ShouldBeOfType<CreateOrderCommand>();

        // Assert - Orders gets a pre-token order (CardLast4 null is valid), and the saga, whose
        // context the ScrubCardDataFromContext migration scrubbed, compensates at the payment step.
        command.CorrelationId.ShouldBe(Guid.Parse("44444444-0000-0000-0000-000000000001"));
        command.Event.PaymentToken.ShouldBeNull();
        command.Event.CardLast4.ShouldBeNull();
        command.Event.Email.ShouldBe("user@example.com");
        command.Event.CartDetails.ShouldHaveSingleItem().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Deserialize_When_PendingCreatePaymentCommandWasScrubbed_Then_RelayRebuildsItWithoutTokenOrCard()
    {
        // Arrange
        var template = new CreatePaymentCommand(Guid.NewGuid(), Guid.NewGuid(), 1m, "tok_test_0001", null, "user@example.com");
        var row = await StoreAndReloadAsync(template, ScrubbedCreatePaymentCommand);

        // Act - what the relay publishes.
        var command = row.Deserialize().ShouldBeOfType<CreatePaymentCommand>();

        // Assert - Payments declines a command without a token, and the saga compensates.
        command.PaymentToken.ShouldBeNull();
        command.CardLast4.ShouldBeNull();
        command.OrderTotal.ShouldBe(42.50m);
        command.OrderId.ShouldBe(Guid.Parse("55555555-0000-0000-0000-000000000001"));
    }

    [Fact]
    public void Create_When_CommandsSerialised_Then_KeysArePascalCaseAsTheScrubSqlExpects()
    {
        // Arrange - the migration matches 'CardNumber', 'CVV', 'ExpiryMonthYear' and '{Event,…}'
        // literally, so the outbox must write property names unchanged (no naming policy).
        var createOrder = new CreateOrderCommand(Guid.NewGuid(), Guid.NewGuid(), new CartCheckedOutEvent
        {
            UserId = "user-1",
            CouponCode = "",
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
            PaymentToken = "tok_test_0001",
        });
        var createPayment = new CreatePaymentCommand(Guid.NewGuid(), Guid.NewGuid(), 1m, "tok_test_0001", "1111", "user@example.com");

        // Act
        var orderContent = OutboxMessage.Create(createOrder, null, DateTime.UtcNow).Content;
        var paymentContent = OutboxMessage.Create(createPayment, null, DateTime.UtcNow).Content;

        // Assert
        orderContent.ShouldNotBeNull();
        orderContent.ShouldContain("\"Event\":{", Case.Sensitive);
        orderContent.ShouldContain("\"PaymentToken\":\"tok_test_0001\"", Case.Sensitive);
        paymentContent.ShouldNotBeNull();
        paymentContent.ShouldContain("\"PaymentToken\":\"tok_test_0001\"", Case.Sensitive);
        paymentContent.ShouldContain("\"CardLast4\":\"1111\"", Case.Sensitive);
    }

    [Fact]
    public void Create_When_TextHoldsNulOrBackslash_Then_EscapesThemAsTheScrubSqlExpects()
    {
        // Arrange - jsonb rejects \u0000, so the scrub SQL rewrites that escape before parsing and
        // must tell it apart from a typed backslash followed by "u0000", which is written \\u0000.
        // It sets escaped backslashes aside as chr(1), which never appears raw: control characters
        // are escaped too.
        var createOrder = new CreateOrderCommand(Guid.NewGuid(), Guid.NewGuid(), new CartCheckedOutEvent
        {
            UserId = "user-1",
            CouponCode = "",
            FirstName = "a\0b\u0001c",
            LastName = "x\\u0000y",
            Email = "user@example.com",
        });

        // Act
        var content = OutboxMessage.Create(createOrder, null, DateTime.UtcNow).Content;

        // Assert
        content.ShouldNotBeNull();
        content.ShouldContain("\"FirstName\":\"a\\u0000b\\u0001c\"", Case.Sensitive);
        content.ShouldContain("\"LastName\":\"x\\\\u0000y\"", Case.Sensitive);
        content.ShouldNotContain("\u0001", Case.Sensitive);
    }

    /// <summary>
    /// Writes a row of the template's type with the scrubbed payload, then loads it in a new
    /// context, as the relay does.
    /// </summary>
    private static async Task<OutboxMessage> StoreAndReloadAsync(IntegrationEvent template, string content)
    {
        var options = new DbContextOptionsBuilder<SagaDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        await using (var write = new SagaDbContext(options))
        {
            var row = OutboxMessage.Create(template, null, DateTime.UtcNow);
            write.Set<OutboxMessage>().Add(row);
            write.Entry(row).Property(m => m.Content).CurrentValue = content;
            await write.SaveChangesAsync();
        }

        await using var read = new SagaDbContext(options);
        return await read.Set<OutboxMessage>().AsNoTracking().SingleAsync();
    }
}
