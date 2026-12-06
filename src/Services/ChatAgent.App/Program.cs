using ChatAgent.App.Extensions;
using ChatAgent.App.Routes;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();
builder.AddIntegrationEvents();

var app = builder.Build();

app.UseApiPipeline();
await app.MigrateDatabaseAsync();
await app.SeedKnowledgeBaseAsync();
app.MapGroup("/api").MapChatRoutes();

app.Run();
