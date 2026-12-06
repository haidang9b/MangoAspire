# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly, in the test project of the code under test:

- **Startup validation** (AC-1 … AC-8, AC-10): each test builds a real host (`Host.CreateApplicationBuilder`
  or `WebApplication.CreateBuilder`) with in-memory configuration, calls the production registration
  method (`AddRabbitMQEventBus`, `AddServiceUrlsOptions` / `AddMangoJwtAuthentication`, ChatAgent's
  `AddServices`, `AddSeedUsersOptions`, OpenIdentity's client-options registration), removes or
  corrupts one setting, and asserts that `StartAsync` throws `OptionsValidationException` whose
  message contains the configuration key. A matching test asserts that the shipped values (each
  `appsettings.json`'s section, the defaults) validate.
  - `tests/EventBus.RabbitMQ.Tests`: AC-1, AC-2.
  - `tests/Mango.Infrastructure.Tests`: AC-3, AC-7, AC-10 (EF InMemory: an `OptionsValidationException`
    rather than InMemory's "relational only" error proves validation ran before the migration),
    AC-11.
  - `tests/Services/ChatAgent.App.Tests`: AC-5, AC-6, part of AC-4; `tests/Services/ShoppingCart.API.Tests`:
    part of AC-4.
  - `tests/Services/OpenIdentity.App.Tests` (new project): AC-8.
- **Cancellation token** (AC-14 … AC-17, AC-19): recording handlers or mocks assert the token that
  arrives.
  - `tests/EventBus.RabbitMQ.Tests`: AC-14, AC-15 (classic consumer through `OnMessageReceived` with a
    mocked channel; stream consumer through its delivery path).
  - Handler tests in Payments, Coupons, Products, Orders, ShoppingCart, ChatAgent and
    Mango.Orchestrators: AC-16 (Moq `Verify` on `SendAsync(…, token)` / orchestrator calls; EF
    handlers with an already-cancelled token throw `OperationCanceledException`).
  - `tests/Services/Mango.Orchestrators.Tests`: AC-17 (mocked repository and outbox verify the token).
  - `tests/Services/ChatAgent.App.Tests`: AC-19.
- **Static checks** (AC-9, AC-12, AC-13, AC-18): `git grep` commands whose expected output is
  empty, run on the branch; the compiler enforces the required token parameters.
- **HTTP routes and outbound calls** (AC-21 … AC-24, added at approval): route lambdas are checked
  statically (`git grep` for route lambdas without a `CancellationToken`, and for the
  `CancellationToken.None` writes); `tests/Mango.Infrastructure.Tests` pins AC-23 through the real
  `UseGlobalExceptionHandler` pipeline with an aborted request; plugin and handler tests verify the
  token handed to Refit (AC-24).
- **No user secrets** (AC-25): the whole suite with `DOTNET_ENVIRONMENT=Testing` and
  `ASPNETCORE_ENVIRONMENT=Testing`, plus `git grep` for `UserSecretsId`/`AddUserSecrets` under `tests/`.
- **Nested validation** (lead's check): AC-8's nested clients
  (`OpenIddict:Clients:MangoWeb:ClientSecret` and the rest) prove that `[ValidateObjectMembers]`
  recurses under `ValidateDataAnnotations` on .NET 11. AC-7's seed accounts are validated by
  `SeedUsersOptions` itself (`IValidatableObject`), so the message names the exact key
  (`SeedUsers:Admin:Password is required.`), which the shared `SeedUserOptions` type cannot know.
- **Running stack** (AC-20): the lead's e2e run against the AppHost from this worktree.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual | e2e |
|-------|--------------|-------------|------------|--------|-----|
| AC-1  |      x       |             |            |        |     |
| AC-2  |      x       |             |            |        |     |
| AC-3  |      x       |             |            |        |     |
| AC-4  |      x       |             |            |        |     |
| AC-5  |      x       |             |            |        |     |
| AC-6  |      x       |             |            |        |     |
| AC-7  |      x       |             |            |        |     |
| AC-8  |      x       |             |            |        |     |
| AC-9  |              |             |     x      |        |     |
| AC-10 |      x       |             |            |        |     |
| AC-11 |      x       |             |            |        |     |
| AC-12 |              |             |     x      |        |     |
| AC-13 |              |             |     x      |        |     |
| AC-14 |      x       |             |            |        |     |
| AC-15 |      x       |             |            |        |     |
| AC-16 |      x       |             |     x      |        |     |
| AC-17 |      x       |             |            |        |     |
| AC-18 |              |             |     x      |        |     |
| AC-19 |      x       |             |            |        |     |
| AC-20 |              |             |            |        |  x  |
| AC-21 |              |             |     x      |        |     |
| AC-22 |              |             |     x      |        |     |
| AC-23 |      x       |             |            |        |     |
| AC-24 |      x       |             |     x      |        |     |
| AC-25 |              |      x      |     x      |        |     |

## Scenarios
- Priority 1 (main flow / required fields): each required key missing → `OptionsValidationException`
  naming it; the shipped configuration validates; the consumer passes its stopping token to the handler.
- Priority 2 (functional / validation): malformed URLs (`identity-app`, `ftp://…`, relative paths);
  zero or negative counts and durations; nested seed-user and client fields; tokens forwarded by every
  handler and by the orchestrator to its repository and outbox.
- Priority 3 (unhappy / edge): shutdown cancels a running handler → no ack, no dead-letter, no
  checkpoint; a ChatAgent request cancelled after the answer still saves it; validation runs before
  the migration.
- Priority 4 (rare): an `AIAgent:ApiUrl` host that does not resolve still validates; values in
  `ResourceNames` never change.

## Risks
- **Config the tests cannot see.** User secrets and environment variables differ per machine; the
  tests use in-memory configuration. The lead's e2e (AC-20) is the check that the real dev stack
  supplies every required value. Docker-compose sets no `AIAgent` values, so ChatAgent fails there
  with the new message, as it already failed (blank `ModelId`) before this change.
- **Shutdown semantics against a real broker** (AC-15) are unit-tested with mocked channels; the
  redelivery itself is RabbitMQ's documented behaviour for unacknowledged messages on a closed channel.
- **EF InMemory ignores some tokens.** Where InMemory does not observe a cancelled token, the evidence
  is the Moq verification of the token one level up plus the static search (AC-18).
- No Postgres-backed tests (TEST-INT-001).
