using Coupons.API.Extensions;
using Coupons.API.IntegrationHandlers;
using EventBus.RabbitMQ;
using Mango.Events.Orders;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();

// A cancelled order gives its checkout's coupon use back (BUG-COUPON-001).
builder.AddRabbitMQEventBus("eventbus")
    .AddSubscription<OrderCancelledEvent, OrderCancelledEventHandler>("orders.events");

var app = builder.Build();

app.UseApiPipeline();
await app.MigrateDatabaseAsync();

app.Run();
