using EventBus.Events;
using Mango.Infrastructure.Outbox;

namespace ShoppingCart.API.Tests.Data;

/// <summary>
/// An outbox row as the <c>ScrubCardDataFromOutbox</c> migration leaves it. The payload is the
/// exact text PostgreSQL wrote when the migration ran on a pre-change row (jsonb re-serialises it:
/// keys reordered, spaces after separators).
/// </summary>
public class ScrubCardDataFromOutboxTests
{
    private const string ScrubbedCartCheckedOutEvent =
        """{"Id": "00000000-0000-0000-0000-0000000000a1", "Email": "user@example.com", "Phone": null, "CartId": "11111111-0000-0000-0000-000000000001", "UserId": "user-1", "LastName": "Last", "FirstName": "First", "CouponCode": "", "OrderTotal": 42.50, "PickupDate": "2026-12-04T10:00:00", "CartDetails": [{"Id": "22222222-0000-0000-0000-000000000001", "Count": 2, "ProductId": "33333333-0000-0000-0000-000000000001", "CartHeaderId": "11111111-0000-0000-0000-000000000001"}], "CreationDate": "2026-12-04T09:00:00Z", "DiscountTotal": 0, "CartTotalItems": 2}""";

    [Fact]
    public async Task Deserialize_When_PendingCheckoutEventWasScrubbed_Then_RelayRebuildsItWithoutTokenOrCard()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var template = new CartCheckedOutEvent
        {
            UserId = "user-1",
            CouponCode = "",
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
        };

        await using (var write = new ShoppingCartDbContext(options))
        {
            var stored = OutboxMessage.Create(template, null, DateTime.UtcNow);
            write.Set<OutboxMessage>().Add(stored);
            write.Entry(stored).Property(m => m.Content).CurrentValue = ScrubbedCartCheckedOutEvent;
            await write.SaveChangesAsync();
        }

        await using var read = new ShoppingCartDbContext(options);
        var row = await read.Set<OutboxMessage>().AsNoTracking().SingleAsync();

        // Act - what the relay publishes.
        var checkedOut = row.Deserialize().ShouldBeOfType<CartCheckedOutEvent>();

        // Assert - a pre-token checkout: the saga starts and compensates at the payment step.
        checkedOut.PaymentToken.ShouldBeNull();
        checkedOut.CardLast4.ShouldBeNull();
        checkedOut.CartId.ShouldBe(Guid.Parse("11111111-0000-0000-0000-000000000001"));
        checkedOut.OrderTotal.ShouldBe(42.50m);
        checkedOut.CartDetails.ShouldHaveSingleItem().Count.ShouldBe(2);
    }
}
