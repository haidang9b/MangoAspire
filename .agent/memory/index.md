# Project Memory Index

Descriptive memory — what is *true* about this project and what we learned the hard way.
Normative rules ("what you must do") live in `.claude/rules/` (path-scoped) and `AGENTS.md`.

Read this index, then read only the file(s) covering the area you are touching. Nothing imports this file; `AGENTS.md` links it.
Domain files also surface automatically through `.claude/rules/memory/`.

## Always useful

- `.agent/memory/architecture.md` — source map of `src/`, project-wide invariants (options
  validated at start-up, shared resource names and migration, where cancellation tokens flow and the
  writes that deliberately ignore them), and the deliberate exceptions (repositories that stay,
  the two ShoppingCart requests kept out of `TxBehavior`).
- `.agent/memory/stack.md` — exact frameworks and versions, package-manager rules, central package
  management, and why a new AppHost database can silently never be created on the shared dev
  Postgres volume.

## Read when touching…

- Identity, auth middleware, the Duende/OpenIddict provider switch, AppHost wiring, token
  revocation and refresh-token rotation per provider, per-API token audiences, JwtBearer's `sub` →
  `NameIdentifier` mapping in the APIs, the Duende licence, vendor advisories that NuGet audit
  misses, the OpenIddict residual and OpenIddict's Quartz token pruning, where seed passwords live,
  sign-in lockout and rate limits, how long a removed role stays in tokens →
  `.agent/memory/domains/identity.md`
- Checkout across services, saga state, compensation, `CorrelationId`, Products stock concurrency
  (`xmin`), the product name and price each order line keeps, the saga's lookup indexes, the queue
  consumer's prefetch and transient-failure retry, consumer health checks, why outbox pruning still
  loads rows →
  `.agent/memory/domains/checkout-saga.md`
- Syncing data between services: `ISyncSource`/`AddSync`, revision and epoch, soft deletes, snapshots and
  the request on every consuming start, the `ExecuteUpdate` blind spot, the migration rule, why
  `wal_level=logical` is still set →
  `.agent/memory/domains/data-sync.md`
- The chat on/off switch (`chat.enabled`), `IChatAvailability`, the 503 `chat_disabled` contract, `GET /api/chat/status`,
  the embedding backfill pause, the `store_settings` replica →
  `.agent/memory/domains/chat-agent.md`
- Tracing across services: trace context through HTTP, RabbitMQ and the outbox, the relay's span,
  span kinds, unit-testing spans and the propagator, finding one trace in Loki, why a logged
  record leaks every property, why SQL and per-command pipeline lines are not logged →
  `.agent/memory/domains/observability.md`
- Razor views in `Identity.API` or `Mango.Web`, Emerald Calm CSS, dark mode, `Mango.Web`
  antiforgery and cookie-session expiry →
  `.agent/memory/domains/ui-web.md`
- `Mango.Web` cart/checkout controller, coupons, `PickupDateTime` →
  `.agent/memory/domains/cart-checkout.md`
- The React SPA `src/UI/mango-ui` — pnpm, i18n pitfalls, contexts, the `@/` alias, where auth
  tokens are stored and how sign-out revokes them, the single API client and one-at-a-time silent
  renewal, error boundaries, `VITE_*` env without a `.env`, deliberate dependency version holds and
  the accepted audit residual →
  `.agent/memory/domains/frontend-spa.md`

## Doing, not knowing

- Build / test / lint command reference → `.agent/memory/ops/commands.md`
- "Am I done?" checklist per change type → `.agent/memory/ops/task-completion.md`
- Delegating a ticket to a subagent: what it sees, why a brief must name the spec step, the
  2026-12-04 lesson → `.agent/memory/ops/delegation.md`
- Serena MCP, dev scripts, harness generation → `.agent/tools/`
- How to write and prune memory → `.agent/memory/MEMORY_GUIDE.md`

## Current and past work

Ticket state lives in `.agent/tickets/<TICKET-ID>/ticket.md` — one file per ticket, `status` in its
front-matter.
