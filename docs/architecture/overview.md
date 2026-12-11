# Architecture Overview

**MangoAspire** is a modern, high-performance microservices-based e-commerce platform built using the latest **.NET 11** features and **.NET Aspire** for cloud-native orchestration.

## High-Level Flow
The system is composed of several autonomous microservices, each managing its own data store. Frontend applications reach the backend through `Mango.Gateway`, while the services collaborate mainly through asynchronous integration events over RabbitMQ.

- **Frontend Applications**: 
  - `mango-ui`: A modern React SPA built with Vite and TypeScript.
  - `Mango.Web`: A traditional ASP.NET Core MVC application.
- **Gateway**: `Mango.Gateway` uses YARP (Yet Another Reverse Proxy) to route incoming traffic to the backend microservices.
- **Orchestration**: `Mango.AppHost` is the .NET Aspire project responsible for spinning up the microservices, message brokers, and databases locally, and it wires the saga workflow service `Mango.Orchestrators` into RabbitMQ and its own saga database.

## Core Microservices
The backend features the following primary services:
- **Identity.API**: Handles AuthN/AuthZ using Duende IdentityServer.
- **OpenIdentity.App**: Alternative identity service utilizing **OpenIddict**, MVC controllers for the interactive OIDC flows, and Minimal APIs for administration.
- **Products.API**: Manages the product catalog.
- **ShoppingCart.API**: Manages user carts and items.
- **Orders.API**: Handles the order lifecycle.
- **Coupons.API**: Manages discount codes.
- **Payments.API**: Simulates payment processing and records one payment per checkout, so a repeated payment command never charges twice.
- **ChatAgent.App**: An AI assistant powered by Semantic Kernel.

## Identity Provider Switch

The two identity providers are **mutually exclusive** — exactly one is registered and started per run. `Mango.AppHost` reads an `IdentityType` setting and resolves a single `identityRef` that every consumer is wired against:

| `IdentityType` | Project started | Database |
| :--- | :--- | :--- |
| `Duende` (default) | `Identity.API` | `identitydb` |
| `OpenIddict` | `OpenIdentity.App` | `openidentitydb` |

The value is read from `appsettings.json` (`IdentityType`), the `IdentityType` / `IDENTITY_TYPE` environment variables, or `--IdentityType` on the CLI. Any other value fails fast at startup with an `InvalidOperationException`.

Because only one provider runs, nothing downstream hardcodes an authority. `Mango.AppHost` resolves the selected provider's endpoint once and propagates it:

- Backend services receive `ServiceUrls__IdentityApp`, which becomes the JWT `Authority`.
- `Mango.Web` additionally receives `OpenIdConnect__Authority`.
- `mango-ui` receives `VITE_IDENTITY_URL`.
- Redirect and post-logout URIs are pushed into whichever provider is active, using that provider's own configuration shape (`OpenIddict__Clients__*` vs `IdentityServer__Clients__*`).

Two consequences worth knowing when switching providers:

- **Scope claim format differs.** Duende emits one `scope` claim per scope; OpenIddict emits a single space-delimited `scope` claim. Authorization policies split on whitespace so both formats satisfy the same policy — see [API & Endpoints](../api/endpoints.md).
- **Both providers issue the same audiences.** Each API accepts only tokens whose `aud` names it, so Duende (API resources) and OpenIddict (token resources, plus the seeded `mango` scope) must both issue every name in `Mango.Core.Auth.ApiAudiences` — see [Token Audience](../api/endpoints.md#token-audience).
- **Seed user IDs must match.** Both providers bind the shared `Mango.Core.Options.SeedUsersOptions` section, and each seed account carries a fixed `Id` that is issued as the OIDC `sub` claim. Carts and orders are keyed by that subject, so a mismatch between the two providers' configured IDs orphans existing user data across a toggle. `SeedUsersOptions.Validate` fails fast on a missing `Id`, `UserName` or `Role`. The password is optional: it lives only in each provider's `appsettings.Development.json`, and a seeder skips an account without one, with a warning.

### Licensing

The licence position below was settled in SEC-DEPS-003.

- **Duende IdentityServer (`Identity.API`) is commercial software, and no licence key is configured.** Duende allows that for development, testing and personal projects; without a key, IdentityServer 7 logs a trial-mode warning at startup and errors after 500 protocol requests, but keeps serving.
- **A production deployment of `Identity.API` needs a licence key.** The free Community Edition covers eligible small organisations after an application. IdentityServer 7 does not bind the key from configuration itself; set `options.LicenseKey` in `AddIdentityServer` from a secret (environment variable, user secrets), or place an uncommitted `Duende_License.key` in the content root. Alternatively, run with `IdentityType=OpenIddict`.
- **OpenIddict (`OpenIdentity.App`)** is Apache-2.0 and needs no key.

## Caching

A shared `ICacheManager` abstraction (`Mango.Core.Caching`) backed by .NET `HybridCache` provides a single caching entry point across services. Registered with `services.AddCacheManager()`, it is an in-process (L1) cache today; registering an `IDistributedCache` such as Redis adds the L2 tier with no change to calling code. See [Backend Services](../backend/services.md#caching) for the contract and current consumers.

## Background Synchronization
A generic sync framework publishes full-state `SyncEvent`s through the transactional outbox whenever a synced entity of `Products` changes, and each consumer keeps a local read copy ordered by revision. This gives eventual consistency across dependent read models without direct synchronous coupling. See [DATA_SYNC.md](../DATA_SYNC.md).

*(For detailed logical diagrams, refer to `docs/ARCHITECTURE.md`.)*
