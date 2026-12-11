using Mango.AppHost;
using Mango.Core.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Grafana + Prometheus + Loki, fronted by an OpenTelemetry Collector. Returns null
// (and starts nothing) when "UseGrafanaStack" is false, leaving the Aspire dashboard
// as the only telemetry sink.
var observability = builder.AddGrafanaObservability();

// Resolved from the "Parameters" section of appsettings.json, or overridden
// with user-secrets / environment variables (Parameters__postgres-password).
var postgresPassword = builder.AddParameter("postgres-password", secret: true);
var rabbitMqPassword = builder.AddParameter("rabbitmq-password", secret: true);

var postgres = builder.AddPostgres(ResourceNames.Postgres, port: 5435, password: postgresPassword)
    // pgvector/pgvector ships stock PostgreSQL plus the "vector" extension, which
    // chatagentdb needs for its embedding index. The tag must track the same major
    // version Aspire would otherwise start (18): PostgreSQL cannot read a data
    // directory written by a newer major, so an existing volume would fail to mount.
    .WithImage("pgvector/pgvector", "pg18")
    .WithLifetime(ContainerLifetime.Persistent)
    // Explicit volume rather than WithDataVolume(). Aspire derives the mount target from
    // the image tag, and "pg18" is not a parseable version, so it would fall back to the
    // pre-18 target of /var/lib/postgresql/data. PostgreSQL 18 images store data in
    // major-version-specific subdirectories under /var/lib/postgresql (PGDATA is
    // /var/lib/postgresql/18/docker), so the mount has to sit one level up. Mounting it
    // here also stops Docker creating a throwaway anonymous volume for the image's
    // declared VOLUME.
    .WithVolume("mango-postgres-data", "/var/lib/postgresql")
    // Stays until REFACTOR-CDC-002 contracts the schema: dev volumes may still hold the old logical
    // replication slot from the removed CDC pipeline until Products' start-up cleanup drops it, and PostgreSQL
    // refuses to start with a logical slot and a lower wal_level. wal_level cannot be set
    // from SQL and postgresql.conf lives inside the data volume, so pass it as a server argument.
    .WithArgs("-c", "wal_level=logical");

var productdb = postgres.AddDatabase(ResourceNames.Databases.Products);
var orderdb = postgres.AddDatabase(ResourceNames.Databases.Orders);
var paymentdb = postgres.AddDatabase(ResourceNames.Databases.Payments);
var coupondb = postgres.AddDatabase(ResourceNames.Databases.Coupons);
var identitydb = postgres.AddDatabase(ResourceNames.Databases.Identity);
var openidentitydb = postgres.AddDatabase(ResourceNames.Databases.OpenIdentity);
var shoppingcartdb = postgres.AddDatabase(ResourceNames.Databases.ShoppingCart);
var sagaorchestratorsdb = postgres.AddDatabase(ResourceNames.Databases.SagaOrchestrators);
var chatagentdb = postgres.AddDatabase(ResourceNames.Databases.ChatAgent);

var rabbitMq = builder.AddRabbitMQ(ResourceNames.EventBus, password: rabbitMqPassword)
    .WithLifetime(ContainerLifetime.Persistent)
    .WithDataVolume("mango-rabbitmq-data")
    .WithManagementPlugin(port: 15672);

// -----------------------------------------------------------------
//  Identity provider feature switch
//  Allowed values: "Duende" (Identity.API) | "OpenIddict" (OpenIdentity.App)
//  Set via appsettings.json ("IdentityType"), the IdentityType /
//  IDENTITY_TYPE environment variables, or --IdentityType on the CLI.
// -----------------------------------------------------------------
var identityType = (builder.Configuration["IdentityType"]
        ?? builder.Configuration["IDENTITY_TYPE"]
        ?? "Duende")
    .Trim();
var useOpenIddict = identityType.Equals("OpenIddict", StringComparison.OrdinalIgnoreCase);

if (!useOpenIddict && !identityType.Equals("Duende", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException(
        $"Invalid IdentityType '{identityType}'. Allowed values are 'Duende' or 'OpenIddict'.");
}

// Only the selected identity provider is registered/started; every
// consumer resolves the authority through identityRef below.
var identityRef = useOpenIddict
    ? builder.AddProject<Projects.OpenIdentity_App>(ResourceNames.Services.OpenIdentityApp)
        .WaitFor(openidentitydb)
        .WithReference(openidentitydb)
    : builder.AddProject<Projects.Identity_API>(ResourceNames.Services.IdentityApp)
        .WaitFor(identitydb)
        .WithReference(identitydb);

// Get identity endpoint for services that need JWT validation
var launchProfileName = ShouldUseHttpForEndpoints() ? "http" : "https";
var identityEndpoint = identityRef.GetEndpoint(launchProfileName);

// Products and Coupons validate access tokens like every other API: Products for its admin
// writes and /api/settings, Coupons for every lookup and its admin endpoints.
var products = builder.AddProject<Projects.Products_API>(ResourceNames.Services.ProductsApi)
    .WaitFor(productdb).WithReference(productdb)
    .WaitFor(rabbitMq).WithReference(rabbitMq)
    .WithReference(identityRef)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint);

// The event bus brings OrderCancelledEvent, which gives a failed checkout's coupon use back.
var coupon = builder.AddProject<Projects.Coupons_API>(ResourceNames.Services.CouponsApi)
    .WaitFor(coupondb)
    .WithReference(coupondb)
    .WaitFor(rabbitMq).WithReference(rabbitMq)
    .WithReference(identityRef)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint);

var shoppingcart = builder.AddProject<Projects.ShoppingCart_API>(ResourceNames.Services.ShoppingCartApi)
    .WaitFor(rabbitMq).WithReference(rabbitMq)
    .WaitFor(shoppingcartdb)
    .WithReference(shoppingcartdb)
    .WithReference(identityRef)
    .WithReference(coupon)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint);

var orders = builder.AddProject<Projects.Orders_API>(ResourceNames.Services.OrdersApi)
    .WaitFor(orderdb)
    .WaitFor(rabbitMq)
    .WithReference(orderdb)
    .WithReference(rabbitMq)
    .WithReference(identityRef)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint);

var payments = builder.AddProject<Projects.Payments_API>(ResourceNames.Services.PaymentsApi)
    .WaitFor(paymentdb).WithReference(paymentdb)
    .WaitFor(rabbitMq)
    .WithReference(rabbitMq);

// Products and categories are replicated into chatagentdb by the sync framework (products-api
// publishes them on catalog.events) rather than fetched from products-api per chat turn, so the
// only reference needed here is the event bus. Carts and coupons stay direct because those are
// transactional writes.
var agentApp = builder.AddProject<Projects.ChatAgent_App>(ResourceNames.Services.ChatAgentApp)
    .WithReference(chatagentdb).WaitFor(chatagentdb)
    .WithReference(rabbitMq).WaitFor(rabbitMq)
    .WithReference(identityRef).WaitFor(identityRef)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint)
    .WithReference(coupon).WaitFor(coupon)
    .WithReference(shoppingcart).WaitFor(shoppingcart);

var webApp = builder.AddProject<Projects.Mango_Web>(ResourceNames.Services.MangoWeb)
    .WithReference(identityRef)
    .WithReference(products)
    .WithReference(shoppingcart)
    .WithReference(orders)
    .WithReference(coupon)
    .WithReference(agentApp)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint)
    .WithEnvironment("OpenIdConnect__Authority", identityEndpoint);

// Feed the Mango.Web redirect URIs to whichever provider is active.
if (useOpenIddict)
{
    identityRef
        .WithEnvironment("OpenIddict__Clients__MangoWeb__RedirectUri", $"{webApp.GetEndpoint("https")}/signin-oidc")
        .WithEnvironment("OpenIddict__Clients__MangoWeb__PostLogoutUri", $"{webApp.GetEndpoint("https")}/signout-callback-oidc");
}
else
{
    identityRef
        .WithEnvironment("IdentityServer__Clients__1__RedirectUris__0", $"{webApp.GetEndpoint("https")}/signin-oidc")
        .WithEnvironment("IdentityServer__Clients__1__PostLogoutRedirectUris__0", $"{webApp.GetEndpoint("https")}/signout-callback-oidc");
}

var sagaOrchestrators = builder.AddProject<Projects.Mango_Orchestrators>(ResourceNames.Services.SagaOrchestrators)
    .WaitFor(rabbitMq).WithReference(rabbitMq)
    .WaitFor(sagaorchestratorsdb).WithReference(sagaorchestratorsdb)
    .WithReference(identityRef)
    .WithEnvironment("ServiceUrls__IdentityApp", identityEndpoint);


var gateway = builder.AddProject<Projects.Mango_Gateway>(ResourceNames.Services.Gateway)
    .WithReference(products)
    .WithReference(orders)
    .WithReference(shoppingcart)
    .WithReference(coupon)
    .WithReference(agentApp)
    .WithReference(sagaOrchestrators);


var mangoUi = builder.AddExecutable("mango-ui", "pnpm", "../UI/mango-ui", "dev")
    .WithHttpEndpoint(port: 5173, env: "PORT")
    .WithExternalHttpEndpoints();

//var gatewayEndpoint = gateway.GetEndpoint(launchProfileName);
var mangoUiUrl = "http://localhost:5173";
//var gatewayUrl = gatewayEndpoint.Url;

mangoUi
    .WithEnvironment("VITE_IDENTITY_URL", identityEndpoint);

// The SPA client is only seeded by OpenIdentity.App; Duende configures
// its clients statically in Identity.API appsettings.
if (useOpenIddict)
{
    identityRef
        .WithEnvironment("OpenIddict__Clients__MangoSpa__RedirectUri", $"{mangoUiUrl}/callback")
        .WithEnvironment("OpenIddict__Clients__MangoSpa__SilentRedirectUri", $"{mangoUiUrl}/silent-callback")
        .WithEnvironment("OpenIddict__Clients__MangoSpa__PostLogoutUri", mangoUiUrl);
}

// Every .NET service also ships its logs and metrics to the collector. Kept in one
// place so a new service only has to be added to this list.
IResourceBuilder<ProjectResource>[] instrumentedProjects =
[
    identityRef, products, coupon, shoppingcart, orders, payments,
    agentApp, webApp, sagaOrchestrators, gateway
];

foreach (var project in instrumentedProjects)
{
    project.WithGrafanaTelemetry(observability);
}

builder.Build().Run();

static bool ShouldUseHttpForEndpoints()
{
    const string envVar = "ASPIRE_USE_HTTP_ENDPOINTS";
    var envValue = Environment.GetEnvironmentVariable(envVar);
    return envValue is "true" or "1";
}
