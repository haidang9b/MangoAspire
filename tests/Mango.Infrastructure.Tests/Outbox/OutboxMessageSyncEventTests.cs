using Mango.Events.Catalog;

namespace Mango.Infrastructure.Tests.Outbox;

public class OutboxMessageSyncEventTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Deserialize_When_SyncEventCreated_Then_TypeAndDataRoundTrip()
    {
        // Arrange
        var data = new ProductData(Guid.NewGuid(), "Mango", 9.5m, "Sweet", "Fruit", "http://img/1.png", 3, 42);
        var epoch = Guid.NewGuid();
        var original = new SyncEvent<ProductData>(epoch, 7, true, data);

        // Act
        var result = OutboxMessage.Create(original, null, Now).Deserialize();

        // Assert
        var restored = result.ShouldBeOfType<SyncEvent<ProductData>>();
        restored.Id.ShouldBe(original.Id);
        restored.Epoch.ShouldBe(epoch);
        restored.Revision.ShouldBe(7);
        restored.IsDeleted.ShouldBeTrue();
        restored.Data.ShouldBe(data);
    }

    [Fact]
    public void Deserialize_When_SyncEventCarriesDecimal_Then_PriceIsExact()
    {
        // Arrange
        var data = new ProductData(Guid.NewGuid(), "Mango", 12.3456m, "Sweet", "Fruit", "img", null, 1);

        // Act
        var result = OutboxMessage.Create(new SyncEvent<ProductData>(Guid.NewGuid(), 1, false, data), null, Now).Deserialize();

        // Assert
        result.ShouldBeOfType<SyncEvent<ProductData>>().Data.Price.ShouldBe(12.3456m);
    }

    [Fact]
    public void Create_When_SyncEvent_Then_EventTypeFitsColumn()
    {
        // Arrange
        var data = new ProductData(Guid.NewGuid(), "Mango", 1m, "d", "c", "i", null, 0);
        using var context = new OutboxTestDbContext(OutboxTestDbContext.Options(nameof(Create_When_SyncEvent_Then_EventTypeFitsColumn)));
        var maxLength = context.Model.FindEntityType(typeof(OutboxMessage))!
            .FindProperty(nameof(OutboxMessage.EventType))!.GetMaxLength();

        // Act
        var message = OutboxMessage.Create(new SyncEvent<ProductData>(Guid.NewGuid(), 1, false, data), null, Now);

        // Assert
        maxLength.ShouldNotBeNull();
        message.EventType.Length.ShouldBeLessThanOrEqualTo(maxLength.Value);
    }
}
