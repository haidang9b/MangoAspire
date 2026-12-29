# API & Endpoints

The API layer acts as a thin wrapper over the in-house mediator's request handlers. Most microservices use a centralized mapping extension to register their endpoints to a WebApplication instance.

## Endpoint Definition
Endpoints are registered using ASP.NET Core Minimal APIs or lightweight API Controllers. The route mapping defines the HTTP verb, path, and security requirements.

### Standard Pattern
1. Authorize the user.
2. Construct the `Command` or `Query`.
3. Send it with `ISender.SendAsync()`; `ValidationBehavior` runs its validator first.
4. Turn the `ResultModel<T>` into a response with `ToHttpResult()` (`Mango.Infrastructure/Extensions`).

```csharp
// Example Mapping
group.MapPost("/", async (CreateProduct.Command command, ISender sender, CancellationToken cancellationToken) =>
{
    var result = await sender.SendAsync(command, cancellationToken);
    return result.ToHttpResult(() => Results.Created($"/api/products/{result.Data}", result));
});
```

### Paging
Paged lists (`GET /api/products`, `GET /api/orders` and the chat history) take `pageIndex` (1-based; a value below 1 reads as 1) and `pageSize`, and page through `Paginate` in `Mango.Core.Pagination`. `pageSize` defaults to 10 when it is missing or below 1; sizes from 1 to 100 are used as given, and a larger one is cut to 100 (BUGHUNT-001). A `pageIndex` past the last page returns an empty page. The response's `pageSize` is the size actually used, not the one requested.

### Error responses
A request that fails its validator throws nothing (REFACTOR-VALIDATION-001). `ValidationBehavior` logs a Warning with the command, the fields and the rules that failed, and returns a failed result. `ToHttpResult()` answers `400` with every error:

```json
{
  "data": "",
  "isError": true,
  "errorMessage": "'Code' must not be empty.",
  "validationErrors": [
    { "field": "code", "message": "'Code' must not be empty." },
    { "field": "discountAmount", "message": "'Discount Amount' must be greater than '0'." }
  ]
}
```

- `errorMessage` is the first error. The other members match a business error's body below, which has no `validationErrors`.
- `field` is the path the client sent, in camelCase, such as `lines[1].quantity`. A route that wraps the request body in its command passes the wrapping property, so it stays out of the path: `result.ToHttpResult(bodyProperty: nameof(UpsertCart.Command.Cart))`.
- `message` can repeat the submitted value. It goes to the caller only, never to logs, spans or dead-letter headers.

`GlobalExceptionHandler` (`Mango.Infrastructure/ExceptionHandlers`) turns exceptions into responses:

| Exception | Status | Body |
|---|---|---|
| `DataVerificationException`, `BadHttpRequestException` | `400` | `ResultModel<string>` whose `errorMessage` is the exception's message |
| `ForbiddenException` | `403` | `ResultModel<string>` whose `errorMessage` is the exception's message |
| Anything else | `500` | ProblemDetails, title `Something went wrong`, with a `traceId` extension |

A `500`'s `detail` is the exception's message only in Development. Elsewhere it is the generic `An unexpected error occurred.`, because the message can name a database host or a query (BUGHUNT-001). The `traceId` (the request's W3C activity id) finds the full error in the logs.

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

The JWT `Authority` is never hardcoded. The extension reads it from `ServiceUrls:IdentityApp` (validated at startup as an absolute `http`/`https` URL, so a malformed value stops the service), which `Mango.AppHost` sets to the endpoint of whichever provider the `IdentityType` switch selected — see the [Architecture Overview](../architecture/overview.md#identity-provider-switch). A service that validates tokens needs `.WithReference(identityRef)` and `ServiceUrls__IdentityApp` in `AppHost.cs`.

JwtBearer's `RequireHttpsMetadata` is off only in Development, so docker-compose's `http://identity.api:8080` authority works there; in any other environment the authority must be `https` (BUGHUNT-001).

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
| Products.API | `GET /api/products`, `GET /api/products/{id}`, `GET /api/catalog-types` (catalog browsing before sign-in) | — | `POST`/`PUT`/`DELETE /api/products`, `GET /api/products/stock-levels`, `POST /api/products/snapshots` (`AdminOnly`, no body, 200 `ResultModel<int>` = events published; 401 anonymous, 403 non-admin); `/api/settings` (`Admin`) |
| Coupons.API | — | `GET /api/coupons/{code}` | list, create, update, set status (`Admin`) |
| ShoppingCart.API, ChatAgent.App | — | all business routes, including `GET /api/chat/status` | — |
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
| `GET` | `/api/coupons/{code}` | `ApiScope` | — | `CouponDto` (limits and uses left empty), or `null` if the code is unknown, inactive **or expired** |
| `GET` | `/api/coupons` | `Admin` | — | `CouponDto[]`, every coupon ordered by code, with its limits and counted uses |
| `POST` | `/api/coupons` | `Admin` | `{ code, discountAmount, minOrderAmount?, expiresAt?, maxUses?, maxUsesPerUser? }` | new coupon id (`201 Created`) |
| `PUT` | `/api/coupons/{id}` | `Admin` | `{ discountAmount, minOrderAmount?, expiresAt?, maxUses?, maxUsesPerUser? }` | `true` |
| `PUT` | `/api/coupons/{id}/status` | `Admin` | `{ isActive }` | `true` |
| `POST` | `/api/coupon-redemptions` | authenticated | `{ code, cartId, subtotal }` | `CouponRedemptionDto` |

```csharp
public record CouponDto
{
    public Guid Id { get; set; }
    public required string Code { get; set; }
    public decimal DiscountAmount { get; set; }
    public bool IsActive { get; set; }
    public decimal? MinOrderAmount { get; set; }   // null: no minimum
    public DateTime? ExpiresAt { get; set; }       // UTC; null: never expires
    public int? MaxUses { get; set; }              // admin list only; null: no total limit
    public int? MaxUsesPerUser { get; set; }       // admin list only; null: no per-customer limit
    public int? UsedCount { get; set; }            // admin list only; uses given back are not counted
}

public record CouponRedemptionDto
{
    public required string Code { get; init; }
    public decimal DiscountAmount { get; init; }
}
```

- **Rules:** a code is 1–50 characters from `[A-Za-z0-9_-]`, is stored upper-case, is unique ignoring case (checked by the handler; the unique index on the stored value catches two admins creating it at once, which also answers `400`), and cannot be changed after creation (carts hold it). `discountAmount` must be greater than 0 with at most 2 decimal places, since checkout subtracts it from the order total as-is. There is no delete: deactivate instead, because orders keep the code as text.
- **Limits** (all optional; empty means none): `minOrderAmount` must be greater than `discountAmount`, with at most 2 decimal places; `maxUses` and `maxUsesPerUser` must be at least 1, and `maxUsesPerUser` no more than `maxUses`; `expiresAt` is any ISO 8601 time and is stored in UTC. An update replaces the discount and every limit together, so a limit left out is cleared.
- **Separate writes:** the terms (discount and limits) and the active flag are changed by different endpoints, so an admin page that loaded one before another admin changed the other never writes it back.
- **Status codes:** `400` with a `ResultModel` whose `errorMessage` explains a validation failure, a duplicate code, an unknown id or a refused redemption; `401` without a token or with a token that does not name `coupons-api`; `403` without the `mango` scope, or without the admin role on an admin endpoint.
- **Lookup:** signed-in callers only (SEC-AUTH-002), so codes cannot be probed anonymously. ShoppingCart, the chat agent and both frontends call it with the user's token.
- **Deactivation and expiry:** an inactive or expired coupon reads as unknown to the lookup by code, so `ShoppingCart.API` refuses to apply it, and checkout refuses a cart that already holds it.
- **Redemptions (internal):** `ShoppingCart.API`'s checkout calls `POST /api/coupon-redemptions` with the shopper's forwarded token, the cart id and the subtotal it computed from the catalogue. The handler locks the coupon row, then refuses (`400`) an unknown or inactive coupon ("no longer available"), an expired one, a subtotal below `minOrderAmount`, a discount that covers the whole subtotal, a coupon with no uses left, and a shopper who has used up `maxUsesPerUser`; otherwise it counts one use for the cart and returns the discount. The same cart counts once: an HTTP retry or double submit returns the counted use, even if the coupon was deactivated or expired in between (the subtotal rules still apply), and a cart whose use was given back is counted again. The shopper is the token's subject, never a body field. The path is outside `/api/coupons/{**catch-all}`, so the gateway does not route it; Coupons.API's own port must not be public, because any shopper token could count uses there (SEC-AUTH-002 checks that the token names `coupons-api` but still forwards the shopper's; a service-only policy is a follow-up, SEC-AUTH-002 OQ-2 / REFACTOR-IDP-001). `ShoppingCart.API` turns a `400` into its own `400` with the same reason, and any other failure (an error status, no connection, a timeout, an open circuit) into `400` "Could not verify that coupon right now." There is no endpoint that gives a use back: Coupons.API does that itself when the checkout's order is cancelled (see [CHECKOUT_SAGA.md](../CHECKOUT_SAGA.md#coupon-uses)).
- **DI:** `AddMangoJwtAuthentication(configuration, ApiAudiences.Coupons)`, which registers JwtBearer (`Authority` from `ServiceUrls:IdentityApp`) and the `ApiScope` and `Admin` policies; `UseAuthentication()` / `UseAuthorization()` run before the routes are mapped. The event bus (`AddRabbitMQEventBus("eventbus")`, subscribed to `OrderCancelledEvent` on `orders.events`), `IdentifiedBehavior` after `TxBehavior`, and `AddProcessedMessages<CouponDbContext>()` serve the give-back.
- **Seeded codes:** `10OFF` to `40OFF` are demo data with a guessable pattern and allow one use per customer. Deactivate them on `/admin/coupons` in any real deployment.

## Orders.API

Base path `/api/orders` (`ApiScope`); each route returns only the caller's own orders, wrapped in a `ResultModel<T>`.

| Method | Path | Response `data` |
|--------|------|-----------------|
| `GET` | `/api/orders?pageIndex=&pageSize=` | the caller's orders, newest first, paged (`OrderDto`) |
| `GET` | `/api/orders/{id}` | `OrderDetailDto` with its lines (`OrderItemDto`); `400` "Order not found" for an unknown id or another customer's order |

Both answer `401` without a token or with one that does not name `orders-api`, and `403` without the `mango` scope.

An `OrderItemDto` carries `productId`, `count`, and the `productName` and unit `price` the line was sold at. `productName` is `null` on a line stored without product details (orders placed before BUG-ORDER-001), whose `price` is then 0 and unknown; clients show their own placeholder rather than a price for it (see [CHECKOUT_SAGA.md](../CHECKOUT_SAGA.md#order-lines)).

## ChatAgent.App

Base path `/api/chat` (`ApiScope`, audience `chatagent-api`). The wire format and guardrails are in [CHAT_AGENT_RAG.md](../CHAT_AGENT_RAG.md).

| Method | Path | Response |
|--------|------|----------|
| `POST` | `/api/chat` | body `{ "content": string }` (`PromptRequest`); streams the reply. Limited per customer (`429` when over the limit). |
| `GET` | `/api/chat-histories` | `200` a page of the signed-in customer's stored messages (`pageSize`, `pageIndex`) |
| `GET` | `/api/chat/status` | `200` `ResultModel<ChatStatusDto>`, `data` = `{ "enabled": bool }`; not rate limited |

- **Chat switch (CHAT-SWITCH-001):** when an admin has turned `chat.enabled` off, `POST /api/chat` answers `503` ProblemDetails with `title` "Chat is turned off" and extension `code` `chat_disabled`, before any model call. The refused request still counts against the rate limit. `GET /api/chat/status` reports the same synced value; a missing setting reads as `enabled: true`.
- **Status codes:** `401` without a token or with one that does not name `chatagent-api` (also for `GET /api/chat/status`); `403` without the `mango` scope.

All routing is funneled through the `Mango.Gateway` (YARP). Front-end clients should strictly call the Gateway URLs, avoiding direct internal microservice ports.
