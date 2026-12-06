using EventBus.RabbitMQ;
using Orders.API.Extensions;
using Orders.API.Intergrations.Handlers;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();

builder.AddRabbitMQEventBus("eventbus")
    .AddSubscription<CancelOrderCommand, CancelOrderCommandHandler>("orders-domain.events")
    .AddSubscription<CompleteOrderCommand, CompleteOrderCommandHandler>("orders-domain.events")
    .AddSubscription<CreateOrderCommand, CreateOrderCommandHandler>("orders-domain.events");

var app = builder.Build();

app.UseApiPipeline();

await app.MigrateDatabaseAsync();

app.Run();
