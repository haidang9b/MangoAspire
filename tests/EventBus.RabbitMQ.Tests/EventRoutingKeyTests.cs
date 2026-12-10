using EventBus.RabbitMQ;
using Mango.Events.Catalog;
using Mango.Events.Orders;

namespace EventBus.RabbitMQ.Tests;

public class EventRoutingKeyTests
{
    [Fact]
    public void For_When_ClosedGenericSyncEvent_Then_KeyNamesTheDataType()
    {
        EventRoutingKey.For(typeof(SyncEvent<ProductData>)).ShouldBe("SyncEvent.ProductData");
    }

    [Fact]
    public void For_When_TwoDataTypes_Then_KeysDiffer()
    {
        EventRoutingKey.For(typeof(SyncEvent<ProductData>))
            .ShouldNotBe(EventRoutingKey.For(typeof(SyncEvent<CatalogTypeData>)));
    }

    [Fact]
    public void For_When_NonGenericEvent_Then_KeyIsUnchanged()
    {
        EventRoutingKey.For(typeof(StockReservedEvent)).ShouldBe("StockReservedEvent");
        EventRoutingKey.For(typeof(NamedEvent)).ShouldBe("x.y");
    }

    [EventName("x.y")]
    private sealed record NamedEvent : IntegrationEvent;
}
