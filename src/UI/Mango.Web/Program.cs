using Mango.Core.Options;
using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;
using Mango.Web.Filters;
using Mango.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Refit;
using System.Globalization;
using OpenIdConnectOptions = Mango.Core.Options.OpenIdConnectOptions;

var builder = WebApplication.CreateBuilder(args);


// Add services to the container.
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<RefitExceptionFilter>();
    // Every POST, PUT, PATCH and DELETE must carry the antiforgery token: the cookie session
    // would otherwise let any site post to the cart, checkout or add-to-cart actions (CSRF).
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});
builder.Services.AddCurrentUserContext();
builder.AddServiceDefaults();

// Configure options
builder.Services.Configure<ServiceUrlsOptions>(
    builder.Configuration.GetSection(ServiceUrlsOptions.SectionName));
builder.Services.Configure<OpenIdConnectOptions>(
    builder.Configuration.GetSection(OpenIdConnectOptions.SectionName));

ConfigurationServices(builder.Services, builder.Configuration);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();
app.UseCurrentUserContext();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();


void ConfigurationServices(IServiceCollection services, IConfiguration configuration)
{
    // Get options from configuration
    var serviceUrls = configuration.GetSection(ServiceUrlsOptions.SectionName).Get<ServiceUrlsOptions>()
        ?? new ServiceUrlsOptions();
    var oidcOptions = configuration.GetSection(OpenIdConnectOptions.SectionName).Get<OpenIdConnectOptions>()
        ?? new OpenIdConnectOptions();

    // AddRefitGeneratedClient, not AddRefitClient: Refit 14 makes the reflection request
    // builder an opt-in package, so the plain overload throws at resolution time.
    services.AddRefitGeneratedClient<IProductsApi>()
        .ConfigureHttpClient(c => c.BaseAddress = new Uri(serviceUrls.ProductsApi))
        .AddAuthToken();

    services.AddRefitGeneratedClient<ICartApi>()
        .ConfigureHttpClient(c => c.BaseAddress = new Uri(serviceUrls.ShoppingCartApi))
        .AddAuthToken();

    services.AddRefitGeneratedClient<ICouponsApi>()
        .ConfigureHttpClient(c => c.BaseAddress = new Uri(serviceUrls.CouponsApi))
        .AddAuthToken();

    services.AddRefitGeneratedClient<IOrdersApi>()
        .ConfigureHttpClient(c => c.BaseAddress = new Uri(serviceUrls.OrdersApi))
        .AddAuthToken();
    services.AddHttpClient<ChatService>()
        .ConfigureHttpClient(c => c.BaseAddress = new Uri(serviceUrls.ChatAgentApp))
        .AddAuthToken();


    services.AddAuthentication(options =>
    {
        options.DefaultScheme = "Cookies";
        options.DefaultChallengeScheme = "oidc";
    })
    .AddCookie("Cookies", c =>
    {
        c.ExpireTimeSpan = TimeSpan.FromMinutes(oidcOptions.CookieExpireMinutes);
        // The saved access token goes to the APIs as is and is never refreshed, while sliding
        // expiration keeps this cookie alive. Once the token has expired every API call is
        // refused, so end the session then and let the next request sign in again.
        c.Events.OnValidatePrincipal = async context =>
        {
            var expiresAt = context.Properties.GetTokenValue("expires_at");
            if (DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry)
                && expiry <= DateTimeOffset.UtcNow)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync("Cookies");
            }
        };
    })
    .AddOpenIdConnect("oidc", options =>
    {
        options.Authority = oidcOptions.Authority;
        options.GetClaimsFromUserInfoEndpoint = oidcOptions.GetClaimsFromUserInfoEndpoint;
        options.ClientId = oidcOptions.ClientId;
        options.ClientSecret = oidcOptions.ClientSecret;
        options.ResponseType = oidcOptions.ResponseType;
        options.ClaimActions.MapJsonKey("role", "role", "role");
        options.ClaimActions.MapJsonKey("sub", "sub", "sub");
        options.TokenValidationParameters.NameClaimType = "name";
        options.TokenValidationParameters.RoleClaimType = "role";
        foreach (var scope in oidcOptions.Scopes)
        {
            options.Scope.Add(scope);
        }
        options.SaveTokens = oidcOptions.SaveTokens;
        // [Authorize] on a POST action (remove a cart line, checkout, add to cart) challenges with
        // that action's URL as the return address, which the browser GETs after signing in again:
        // a 405. Return to the page the form was posted from instead, if it is on this site.
        options.Events.OnRedirectToIdentityProvider = context =>
        {
            var request = context.Request;
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            {
                var referer = request.GetTypedHeaders().Referer;
                var returnPath = referer is { IsAbsoluteUri: true }
                    && string.Equals(referer.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(referer.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase)
                        ? referer.PathAndQuery
                        : "/";
                // "//host" or "/\host" would be a protocol-relative redirect to another site.
                context.Properties.RedirectUri =
                    returnPath.StartsWith("//", StringComparison.Ordinal) || returnPath.StartsWith("/\\", StringComparison.Ordinal)
                    ? "/"
                    : returnPath;
            }
            return Task.CompletedTask;
        };
    });
}
