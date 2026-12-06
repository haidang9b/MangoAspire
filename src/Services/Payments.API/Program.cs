using EventBus.RabbitMQ;
using Payments.API.Extensions;
using Payments.API.IntegrationHandlers;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();

builder.AddRabbitMQEventBus("eventbus")
    .AddSubscription<CreatePaymentCommand, CreatePaymentCommandHandler>("orders-domain.events");

var app = builder.Build();

app.UseApiPipeline();

await app.MigrateDatabaseAsync();

app.Run();
