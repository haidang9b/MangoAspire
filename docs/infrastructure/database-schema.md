# Infrastructure & Database Schema

The infrastructure logic centers heavily around cloud-native orchestration managed locally through **.NET Aspire**.
For production, the Aspire Manifest guarantees smooth Azure Developer CLI (`azd`) deployments across AKS/Container Apps.

## Database-per-Service
The system explicitly abides by the database-per-service pattern. Sharing relational databases across service boundaries is strictly prohibited.
All relational stores are backed by **PostgreSQL** and modeled with Entity Framework Core (EF Core) via Code-First migrations.

- **`identitydb`**: Schema dedicated to user accounts, roles, claims, and OAuth grants.
- **`openidentitydb`**: Independent schema for the OpenIddict-based authentication service. An hourly OpenIddict Quartz job (in-memory scheduler) deletes tokens and authorizations that are no longer valid once they are older than 14 days (PERF-API-001).
- **`productdb`**: Master schema for Products, Catalog Types and store-wide Settings (see [Store settings](#store-settings)).
- **`shoppingcartdb`**: Extremely transient database for storing cart session data.
- **`orderdb`**: Master transaction log managing order states. `order_headers.cart_id` (nullable; empty on orders from before BUG-COUPON-001) records the checkout's cart, which `OrderCancelledEvent` carries back to Coupons.API. `order_details.product_name` and `price` hold each line's product name and unit price as they were at checkout, copied from the `CartCheckedOutEvent` (BUG-ORDER-001); lines stored before that fix have a null name and a price of 0, and were not backfilled.
- **`coupondb`**: Coupons (code, fixed discount amount, active flag, and the optional limits: minimum order, expiry, total and per-customer uses), managed by admins through Coupons.API. Codes are unique. `coupon_redemptions` holds one row per checkout that used a coupon, unique per `(coupon_id, cart_id)`; a row counts toward the limits while `released_at` is null and is released when the checkout's order is cancelled. A partial index on `coupon_id` `WHERE released_at IS NULL` serves the count of a coupon's live uses, which redemption runs under the coupon's row lock (PERF-API-001). `processed_messages` de-duplicates those cancellations.
- **`sagaorchestratorsdb`**: Saga state for `Mango.Orchestrators`.
- **`paymentdb`**: One payment per checkout for `Payments.API`, plus its outbox (see [Payments](#payments)).
- **`chatagentdb`**: Conversation history for `ChatAgent.App`.

Only one of `identitydb` / `openidentitydb` is in use per run, determined by the `IdentityType` switch — see the [Architecture Overview](../architecture/overview.md#identity-provider-switch). Both databases are declared in `Mango.AppHost`, but only the selected provider's project is started and referenced.

### New databases on an existing dev volume

The AppHost's PostgreSQL keeps its data in the persistent volume `mango-postgres-data`, and Aspire
creates each `postgres.AddDatabase(...)` database with `CREATE DATABASE` when that resource starts.
On a volume written under an older image, the statement can fail with
`template database "template1" has a collation version mismatch`: the volume's `template1` records
the collation version of the OS it was created on (for example 2.41), and the current
`pgvector/pgvector:pg18` image provides another (2.36). Aspire does not surface the failure. The
database is never created, and a project that `WaitFor`s it never starts: Payments.API waits for
`paymentdb`, so checkouts stay `StockReserved` with their payment command queued. A fresh volume is
unaffected.

To check, read the PostgreSQL container's log, or run the `CREATE DATABASE` yourself:

```powershell
docker ps --filter "name=postgres" --format "{{.Names}}"
docker logs <postgres-container> 2>&1 | Select-String "collation version"
docker exec -it <postgres-container> psql -U postgres -c "CREATE DATABASE paymentdb"
```

To fix it, either refresh the template's recorded collation version, so Aspire's own creation
succeeds on the next start, or create the missing database from `template0`:

```sql
ALTER DATABASE template1 REFRESH COLLATION VERSION;
-- or
CREATE DATABASE paymentdb TEMPLATE template0;
```

Once the database exists, the waiting project starts, applies its migrations and drains its queue.

### Store settings

`productdb.settings` holds store-wide, typed key/value settings, edited on the SPA's admin settings page (`/admin/settings`).

| Column | Type | Notes |
| :--- | :--- | :--- |
| `key` | `varchar(100)` | Primary key, e.g. `inventory.reorder_threshold`. |
| `value` | `varchar(500)` | Always text, normalised for its type. |
| `value_type` | `varchar(20)` | `Text`, `Char`, `Integer`, `Decimal` or `Boolean`, stored by name. |

The `AddSettings` migration seeds `inventory.reorder_threshold = 10` (`Integer`). New keys arrive with a migration, never from the UI. The table is not a sync source, so no other service sees it.

| Endpoint | Auth | Request | Response |
| :--- | :--- | :--- | :--- |
| `GET /api/settings` | Admin | — | `200`, `ResultModel<SettingDto[]>` ordered by key. |
| `PUT /api/settings` | Admin | `{ "key": "...", "value": "..." }` | `200`, `ResultModel<SettingDto>` with the normalised value. `400`, `ResultModel<string>` for an unknown key, a value that does not parse as the setting's type (invariant culture, no thousands separators), or a negative reorder threshold. |
| `GET /api/products/stock-levels` | AdminOnly | — | `200`, `ResultModel<StockLevelsDto>`: the reorder threshold, and every product's stock with `isLowStock` (stock strictly below the threshold), lowest first. Falls back to a threshold of 10 when the setting is missing or unparsable. |

`SettingDto` is `{ key, value, valueType }`. The gateway routes `/api/settings` to `products-api`.

**Admin** means a bearer token from the active identity provider with the `mango` scope and the
admin role: the shared `Admin` policy in `Mango.Infrastructure`, which also guards checkout health
and coupon admin.
Without a token the endpoint answers `401`, and with a non-admin token `403`. `Products.API`
validates tokens against `ServiceUrls:IdentityApp`, which the AppHost sets from the selected
provider (Docker Compose sets `http://identity.api:8080`). Stock levels are admin-only too
(`AdminOnly`: the `mango` scope and the `Admin` role), through the `/api/products` group's default
policy; only the admin inventory page reads them (SEC-AUTH-002).

The PostgreSQL container still runs with `-c wal_level=logical`, a leftover of Debezium (removed by REFACTOR-CDC-001). PostgreSQL refuses to start with an existing logical replication slot and a lower level, and an older dev volume may still hold one until Products.API's start-up cleanup drops it. REFACTOR-CDC-002 removes the setting. `wal_level` cannot be set from SQL — `postgresql.conf` lives inside the data volume, so it is passed as a server argument.

### Payments

`paymentdb.payments` is Payments.API's idempotency record: one row per checkout, so a redelivered or
re-published `CreatePaymentCommand` returns the recorded result instead of charging again (see
[Checkout Saga → Payments](../CHECKOUT_SAGA.md#payments)). It has no HTTP endpoint and stores no card
data or payment token.

| Column | Type | Notes |
| :--- | :--- | :--- |
| `id` | `uuid` | Primary key; also the `Id` of the payment's result event in `outbox_messages`. |
| `correlation_id` | `uuid` | The saga's id. Unique (`ix_payments_correlation_id`): one payment per checkout. |
| `order_id` | `uuid` | Unique (`ix_payments_order_id`): one payment per order. |
| `amount` | `numeric` | The order total charged, without a fixed scale so a repeat compares exactly. |
| `status` | `integer` | `1` Succeeded, `2` Failed. `0` Pending exists only inside the transaction that claims the payment. |
| `failure_reason` | `varchar(500)` | The decline reason; `NULL` when the payment succeeded. |
| `created_at` | `timestamptz` | When the payment was claimed. |

The `Init` migration creates `payments` and `outbox_messages`; Payments.API applies it on start.
If Payments.API never starts on an existing dev volume, `paymentdb` may not have been created: see
[New databases on an existing dev volume](#new-databases-on-an-existing-dev-volume).

## Caching Tier
Read-heavy paths sit behind `ICacheManager`, backed by `HybridCache`. Today this is an in-process (L1) cache per service instance with no external dependency; adding an `IDistributedCache` (for example Redis) introduces the shared L2 tier without touching handler code. See [Backend Services](../backend/services.md#caching).

Note the operational consequence of the current L1-only setup: cached entries are per-instance, so eviction (including `RemoveByTagAsync`) only affects the instance that handles the call. Scaling a service out means an entry may persist on sibling instances until its TTL expires.

## Data sync
To circumvent direct database joins, the `ShoppingCart` service consumes a local read-model of product details (name, price, imageUrl). When a product changes, Products.API's `SyncInterceptor` bumps the row's `revision` and writes a `SyncEvent<ProductData>` to its outbox in the same save; the event reaches RabbitMQ and the cart's generic handler updates the replica (`source_epoch`, `source_revision`). Synced source tables carry `revision` and `is_deleted` (soft delete), and each source database has a single-row `sync_epoch` table. See [DATA_SYNC.md](../DATA_SYNC.md).

### Handling Replication Lag
Because the product table in `shoppingcartdb` is an eventually-consistent replica, a product can exist in `productdb` before it has been replicated downstream. `UpsertCart` therefore checks the local replica before inserting a cart detail:

```csharp
var productExists = await dbContext.Products
    .AsNoTracking()
    .AnyAsync(p => p.Id == request.Cart.ProductId, cancellationToken);

if (!productExists)
{
    throw new DataVerificationException($"Product '{request.Cart.ProductId}' was not found.");
}
```

This turns a not-yet-replicated product into a business error surfaced as ProblemDetails by the `GlobalExceptionHandler`, rather than a foreign key violation thrown from `SaveChangesAsync`.

## Event Broker
RabbitMQ is the default local event broker, abstracted heavily through a core Event Bus interfaces (e.g., `IMessageBus` or MassTransit configuration).
This allows decoupled microservices to coordinate complex long-running operations (like submitting an order and fulfilling payment) fully asynchronously.
