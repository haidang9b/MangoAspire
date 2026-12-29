# Tech Stack

## Backend

- **.NET 11** (`net11.0`), **C# 15** (compiler default) — extension blocks for route mapping,
  primary constructors, file-scoped namespaces. C# 15 in use: collection-expression `with(...)`
  arguments and labeled `continue` (ChatAgent guards, CS15-001). **Deliberately not adopted:**
  `union` for `ResultModel<T>` (it is the JSON wire contract the SPA and `Mango.Web` read), and
  `closed` for `IntegrationEvent` (subtypes live in other assemblies, which `closed` forbids).
- **Deviation — EF Core stays on 10.0.x while everything else is 11.x.** Npgsql's EF provider had no
  stable 11.x at the .NET 11 move (its `11.0.0-rc.3` pins EF Core to that exact RC), and
  `EFCore.NamingConventions` caps EF Core at `< 11.0.0`. Hold back together: `Microsoft.EntityFrameworkCore.*`,
  `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `MockQueryable.Moq` — their 11.x builds pull
  EF Core 11 transitively. Unblock condition in `.agent/tickets/DOTNET11-001/ticket.md` (blk-1).
  The hold also pins OpenIddict at 7.6.0: `OpenIddict.EntityFrameworkCore` ≥ 7.9.0 has a net11.0
  group requiring EF Core 11, and `OpenIddict.Quartz` ≥ 7.7.0 needs Quartz 4 (SEC-DEPS-004).
- **Two security pins for transitive packages (SEC-DEPS-005).** `Microsoft.Bcl.Cryptography` 10.0.16
  (referenced by `Mango.Infrastructure`) and `YamlDotNet` 18.1.2 (referenced by `Mango.AppHost`) are not
  used directly. Remove the first once `JwtBearer` / `OpenIdConnect` bring `Microsoft.IdentityModel.*`
  8.26.0 or later, the second once Aspire asks for 18.1.2 or later. Central transitive pinning is not an
  option today: it fails restore (NU1109) on `Microsoft.Extensions.AI.Abstractions`, held for Semantic Kernel.
- Nullable reference types **enabled**; implicit usings enabled.
- **.NET Aspire 13.6.5** for orchestration and service discovery (`Mango.AppHost`,
  `Mango.ServiceDefaults`). The `Aspire.AppHost.Sdk` version in `Mango.AppHost.csproj` is a
  separate pin from `Directory.Packages.props` — it sat at 9.5.0 under 13.x packages until
  SEC-DEPS-002; bump both together.
- **Dev Postgres volume gotcha (REL-PAY-001 e2e):** `mango-postgres-data` can carry a `template1`
  collation version (2.41) from an older OS than the current `pgvector/pgvector:pg18` image (2.36).
  Aspire's `CREATE DATABASE` for a new `postgres.AddDatabase(...)` then fails ("template database
  "template1" has a collation version mismatch") and the database is silently never created; a
  project that `WaitFor`s it hangs. Check `docker logs` of the postgres container or run
  `CREATE DATABASE` by hand; fix with `ALTER DATABASE template1 REFRESH COLLATION VERSION` or
  `CREATE DATABASE <name> TEMPLATE template0`. Fresh volumes are unaffected. Human doc:
  `docs/infrastructure/database-schema.md` → New databases on an existing dev volume.
- **Aspire dashboard is versioned through NuGet, deliberately.** The SDK auto-references
  `Aspire.Dashboard.Sdk.<rid>` (and DCP) at the `Aspire.Hosting.AppHost` version because
  `AspireUseCliBundle` stays `false`; that keeps the dashboard inside NuGet audit, which is how its
  critical advisory surfaced. `ASPIRE010` (CLI bundle off) is suppressed in the AppHost for this
  reason; switching to the CLI bundle would take the dashboard out of NuGet audit.
- **.NET 11 package pruning:** `Microsoft.Extensions.Options` (incl. `[ValidateObjectMembers]`) is
  available to plain `net11.0` libraries without a package; referencing it raises NU1510.
  `Microsoft.Extensions.Options.DataAnnotations` is not (EventBus.RabbitMQ references it). A plain
  test project that references a web project does not inherit the web SDK's pruning: NuGet audit then
  flags transitive `System.Security.Cryptography.Xml`/`.Pkcs` 10.0.x (NU1903) unless the test project
  declares `<FrameworkReference Include="Microsoft.AspNetCore.App" />` (OpenIdentity.App.Tests).
- **Shared libraries take ASP.NET Core via `<FrameworkReference Include="Microsoft.AspNetCore.App" />`**
  (`Mango.Infrastructure`). The legacy `Microsoft.AspNetCore.Http*` 2.3.x NuGet packages are a
  trap: even the newest 2.3.14 pulls `Microsoft.AspNetCore.WebUtilities` 2.3.13, below the
  CVE-2026-118750 fix.
- **Minimal APIs** (no MVC controllers) + **Mediator** — a custom `src/Shared/Mediator`,
  MediatR-style — for request handling.
- **EF Core** with **Npgsql** (PostgreSQL). Aspire integrations: `AddNpgsqlDataSource`,
  `EnrichNpgsqlDbContext<T>`.
- **FluentValidation** for command/query validation.
- **Refit 14 ships generated clients only.** A project that declares Refit interfaces needs a
  **direct** `Refit` reference (the source generator is an analyzer; analyzers don't flow through
  `Mango.Infrastructure`) **and** `AddRefitGeneratedClient<T>()`. Miss either and it compiles, then
  throws "needs the reflection request builder" on resolution. ShoppingCart.API (every checkout
  500'd) and Mango.Web (home page 500'd) shipped like that until CHECKOUT-HEALTH-001; guards:
  `RefitClientRegistrationTests` in the ChatAgent and ShoppingCart test projects, plus the e2e suite.
- Messaging: **RabbitMQ** via `EventBus.RabbitMQ` (abstraction `IEventBus`; the unused Azure Service
  Bus implementation was deleted in REFACTOR-VSA-001). Read copies between services use the outbox-based
  data-sync framework (`docs/DATA_SYNC.md`, `.agent/memory/domains/data-sync.md`); Debezium was removed
  in REFACTOR-CDC-001 (`wal_level=logical` stays until REFACTOR-CDC-002).
- Identity: **Duende IdentityServer** (`Identity.API`) and **OpenIddict** (`OpenIdentity.App`, plus
  `OpenIddict.Quartz` and `Quartz`).
- Observability: Grafana + Prometheus + Loki alongside the Aspire dashboard
  (`docs/OBSERVABILITY.md`).

## Frontend (`src/UI/mango-ui`)

- **React 19 + Vite + TypeScript**, strict mode, no `any`.
- **pnpm** (`pnpm-lock.yaml`) — **not** npm.
- ESLint via `eslint.config.js`. **No unit test runner is configured.**
- End-to-end: Playwright in `tests/e2e` (its own pnpm package), run against the running AppHost
  with the installed Edge. It changes the seed customer's data; see `tests/e2e/README.md`.
- Path alias `@/` (Vite + tsconfig).

## Dependency management

**Central Package Management** via `Directory.Packages.props`. Do not pin versions in individual
`.csproj` files. `Directory.Build.props` sets `WarningsAsErrors` for **CS1998 and CS4014 only** —
other warnings do not fail the build, and the solution carries ~100 pre-existing nullable warnings
(mostly `Identity.API`, `Mango.Web`). Judge "no new warnings" against a baseline, not zero.
