using Mango.Orchestrators.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();
builder.AddIntegrationEvents();

var app = builder.Build();

app.UseApiPipeline();
await app.MigrateDatabaseAsync();

app.Run();
