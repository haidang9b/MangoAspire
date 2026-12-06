# Integration events

Moved from the former API-project-structure convention doc and corrected against `src/Services/Products.API` (in-house mediator in `src/Shared/Mediator`, not MediatR).

## Event-Driven Architecture

The solution uses an abstracted Event Bus (on RabbitMQ) for asynchronous service-to-service communication.

### 1. Publishing Events
Inject `IEventBus` into your mediator handlers to publish integration events.

```csharp
internal class CreateOrderHandler(IEventBus eventBus, MyDbContext db) : IRequestHandler<Command, Result>
{
    public async Task<Result> HandleAsync(Command request, CancellationToken ct)
    {
        // ... save order ...
        await eventBus.PublishAsync(new OrderCreatedEvent(order.Id));
        return Result.Success();
    }
}
```

### 2. Handling Events
Event subscriptions are configured in the service's `AddIntegrationEvents()` extension
(`Extensions/IntegrationEventsExtensions.cs`, called from `Program.cs`) and handlers are implemented
in the `IntegrationEvents/Handlers` folder. Add the subscription to the service's
`IntegrationEventsExtensionsTests` too.

```csharp
// Extensions/IntegrationEventsExtensions.cs
public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
{
    builder.AddRabbitMQEventBus("eventbus")
        .AddSubscription<OrderCreatedEvent, OrderCreatedHandler>("orders.events");

    return builder;
}
```

See [Event Bus Documentation](../../../../docs/EVENT_BUS.md) for detailed configuration and switching instructions.
