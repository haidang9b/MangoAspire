# API & Endpoints

The API layer acts as a thin wrapper over the MediatR request handlers. Most microservices use a centralized mapping extension to register their endpoints to a WebApplication instance.

## Endpoint Definition
Endpoints are registered using ASP.NET Core Minimal APIs or lightweight API Controllers. The route mapping defines the HTTP verb, path, and security requirements.

### Standard Pattern
1. Validate input parameters and authorize user.
2. Construct the MediatR `Command` or `Query`.
3. Send via `ISender.Send()`.
4. Translate the robust `ResultModel<T>` into a standardized HTTP response.

```csharp
// Example Mapping
app.MapPost("/api/products", async (
    [FromBody] CreateProductDto dto, 
    [FromServices] ISender sender) =>
{
    var command = new CreateProductCommand(dto.Name, dto.Price);
    var result = await sender.Send(command);
    return result.IsSuccess 
        ? Results.Created($"/api/products/{result.Data}", result)
        : Results.BadRequest(result); // Abstracted generally to a ProblemDetails response
});
```

### Modular Routing (OpenIdentity.App Pattern)
For services with multiple distinct API groups, we use a modular routing pattern where endpoints are separated into static classes (e.g., `ClientEndpoints`, `RoleEndpoints`) and registered via extension methods:

```csharp
app.MapGroup("/api")
   .RequireAuthorization("Admin")
   .MapClientsApi()
   .MapResourcesApi();
```

## Security Overview
Every business API validates bearer tokens through one shared extension, `AddMangoJwtAuthentication(configuration, audience)` in `Mango.Infrastructure/Extensions/JwtAuthenticationExtensions.cs`, paired with `UseAuthentication()` / `UseAuthorization()` in the service's `UseApiPipeline()`. Do not configure `AddJwtBearer` or authorization policies per service.

The JWT `Authority` is never hardcoded. The extension reads it from `ServiceUrls:IdentityApp`, which `Mango.AppHost` sets to the endpoint of whichever provider the `IdentityType` switch selected — see the [Architecture Overview](../architecture/overview.md#identity-provider-switch). A service that validates tokens needs `.WithReference(identityRef)` and `ServiceUrls__IdentityApp` in `AppHost.cs`.

### Shared policies
Policy names are constants in `Mango.Core.Auth.AuthPolicies`; role names are in `Mango.Core.Auth.AuthRoles`.

| Policy | Requires |
|---|---|
| `AuthPolicies.ApiScope` | An authenticated caller whose token carries the `mango` scope. |
| `AuthPolicies.AdminOnly` | `ApiScope` plus the `Admin` role (ordinal match). |
| `AuthorizationOptionsExtensions.AdminPolicy` (`"Admin"`) | The `mango` scope plus the admin role, in any letter case (see [Admin Policy](#admin-policy)). |

`AddMangoJwtAuthentication()` registers all three.

| Service | Anonymous | `ApiScope` | Admin (`AdminOnly` or `Admin`) |
|---|---|---|---|
| Products.API | `GET /api/products`, `GET /api/products/{id}`, `GET /api/catalog-types` (catalog browsing before sign-in) | — | `POST`/`PUT`/`DELETE /api/products`, `GET /api/products/stock-levels`, `POST /api/products/cdc-snapshots` (`AdminOnly`); `/api/settings` (`Admin`) |
| Coupons.API | — | `GET /api/coupons/{code}` | list, create, update, set status (`Admin`) |
| ShoppingCart.API, ChatAgent.App | — | all business routes | — |
| Orders.API | — | `GET /api/orders`, `GET /api/orders/{id}` | — |
| Mango.Orchestrators | — | — | `/api/checkout-health` (`Admin`) |

Apply the policy to the **route group** and opt individual reads out with `.AllowAnonymous()`, so a route added to the group later is protected by default. `Products.API.Tests/Routes/RouteAuthorizationTests` fails if any route other than the known catalog reads is anonymous.

`Admin` is granted only through the `SeedUsers` configuration. Self-registration in both identity providers always assigns `Customer`.

### Provider-Agnostic Scope Policies
The two providers emit the `scope` claim differently: Duende issues one claim per scope, while OpenIddict issues a single space-delimited claim. Policies must accept both, so the shared `RequireMangoScope()` policy-builder extension splits on whitespace rather than matching a claim value exactly:

```csharp
public AuthorizationPolicyBuilder RequireMangoScope() => policy
    .RequireAuthenticatedUser()
    .RequireAssertion(context => context.User.FindAll("scope")
        .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(MangoScope));
```

Build any new scope-based policy on `RequireMangoScope()`. A plain `policy.RequireClaim("scope", "mango")` silently passes under Duende and fails under OpenIddict.

### Token Audience
Each API accepts only access tokens whose `aud` names that API (`ValidateAudience = true`). A token for another API only, or with no API audience, gets `401` before any policy runs. The audiences are constants in `Mango.Core.Auth.ApiAudiences`, and each service passes its own:

| Service | Audience |
|---|---|
| Products.API | `products-api` |
| Coupons.API | `coupons-api` |
| ShoppingCart.API | `shoppingcart-api` |
| Orders.API | `orders-api` |
| ChatAgent.App | `chatagent-api` |
| Mango.Orchestrators | `orchestrators-api` |

```csharp
services.AddMangoJwtAuthentication(configuration, ApiAudiences.Orders);
```

Both identity providers put **every** API audience in a token granted the `mango` scope, so the SPA's and Mango.Web's tokens work at every API, through the gateway or directly:

- **Duende** (`Identity.API`): one `ApiResource` per audience, each holding the `mango` scope, built from `ApiAudiences` in `IdentityServerExtensions`. Tokens also carry Duende's static `{issuer}/resources` audience, which no API accepts.
- **OpenIddict** (`OpenIdentity.App`): `AuthorizationController` sets `ApiAudiences.All` as the token's resources when its scopes include `mango`, on sign-in and on every code or refresh exchange. A code exchange carries no `scope` parameter, so the exchange reads the scopes granted in the code or refresh token. `DbInitializer` keeps the `mango` scope's resources equal to the same list, updating a database seeded before.

Service-to-service calls (ShoppingCart → Coupons, ChatAgent → ShoppingCart and Coupons) forward the user's token with `AddAuthToken()`, which works because that token names every API. Client-credentials tokens name no API audience, so no API accepts them. A new API needs a constant in `ApiAudiences` (and in `All`); both providers then issue it.

Tokens issued before audiences were validated name no API audience and get `401` until the client signs in again or refreshes its token.

### Admin Policy
Admin-only endpoints use the shared `Admin` policy from `Mango.Infrastructure.Extensions.AuthorizationOptionsExtensions` (register it with `options.AddAdminPolicy()`, require it with `RequireAuthorization(AuthorizationOptionsExtensions.AdminPolicy)`): the `mango` scope (whitespace-split, as above) **and** the admin role. The role arrives as `role`, or as `ClaimTypes.Role` once JwtBearer maps inbound claims, and its letter case differs between providers, so the policy accepts either claim type and compares case-insensitively. Both providers put the role in the access token.

## Coupons.API

Base path `/api/coupons`, routed by the gateway's `coupons-route`. Every endpoint returns a `ResultModel<T>`.

| Method | Path | Auth | Request | Response `data` |
|--------|------|------|---------|-----------------|
| `GET` | `/api/coupons/{code}` | `ApiScope` | — | `CouponDto`, or `null` if the code is unknown **or inactive** |
| `GET` | `/api/coupons` | `Admin` | — | `CouponDto[]`, every coupon ordered by code |
| `POST` | `/api/coupons` | `Admin` | `{ code, discountAmount }` | new coupon id (`201 Created`) |
| `PUT` | `/api/coupons/{id}` | `Admin` | `{ discountAmount }` | `true` |
| `PUT` | `/api/coupons/{id}/status` | `Admin` | `{ isActive }` | `true` |

```csharp
public record CouponDto
{
    public Guid Id { get; set; }
    public required string Code { get; set; }
    public decimal DiscountAmount { get; set; }
    public bool IsActive { get; set; }
}
```

- **Rules:** a code is 1–50 characters from `[A-Za-z0-9_-]`, is stored upper-case, is unique ignoring case (checked by the handler; the unique index on the stored value catches two admins creating it at once, which also answers `400`), and cannot be changed after creation (carts hold it). `discountAmount` must be greater than 0 with at most 2 decimal places, since checkout subtracts it from the order total as-is. There is no delete: deactivate instead, because orders keep the code as text.
- **Separate writes:** the discount and the active flag are changed by different endpoints, so an admin page that loaded one value before another admin changed it never writes it back.
- **Status codes:** `400` with a `ResultModel` whose `errorMessage` explains a validation failure, a duplicate code or an unknown id; `401` without a token or with a token that does not name `coupons-api`; `403` without the `mango` scope, or without the admin role on an admin endpoint.
- **Lookup:** signed-in callers only (SEC-AUTH-002), so codes cannot be probed anonymously. ShoppingCart, the chat agent and both frontends call it with the user's token.
- **Deactivation:** an inactive coupon reads as unknown to the lookup, so `ShoppingCart.API` refuses to apply it and refuses checkout for a cart that already holds it.
- **DI:** `AddMangoJwtAuthentication(configuration, ApiAudiences.Coupons)`, which registers JwtBearer (`Authority` from `ServiceUrls:IdentityApp`) and the `ApiScope` and `Admin` policies; `UseAuthentication()` / `UseAuthorization()` run before the routes are mapped.

All routing is funneled through the `Mango.Gateway` (YARP). Front-end clients should strictly call the Gateway URLs, avoiding direct internal microservice ports.
