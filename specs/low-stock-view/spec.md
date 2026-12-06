# Low-stock view and store settings

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-04

## Problem

Products already track stock: `ReserveProductStock` lowers `Product.AvailableStock` when a checkout
reserves items and `ReleaseProductStock` raises it on compensation. Nothing tells an admin which
products are running low. The admin table at `/admin/products` shows a green or red badge that only
distinguishes "above zero" from "zero", one page at a time, so an item is noticed only once it has
already sold out.

## User & outcome

An admin opens one page and sees every product's stock as a bar chart. Products below the store's
reorder threshold stand out by a warning icon, a "Low stock" text label, their position against a
marked threshold line and their sort position at the top, never by colour alone. The admin
changes the threshold on a settings page, and the chart reflects it on the next load.

## Scope

### In
- A general key/value `settings` table in the products database, each row typed
  (`Text`, `Char`, `Integer`, `Decimal`, `Boolean`), seeded with one store-wide setting,
  `inventory.reorder_threshold = 10` (`Integer`).
- `GET /api/settings` and `PUT /api/settings` in `Products.API`, routed through the gateway.
- `GET /api/products/stock-levels`: every product's stock plus the threshold and a low-stock flag,
  in one call.
- SPA: `/admin/settings` (edit existing settings) and `/admin/inventory` (the bar chart), both
  admin-only, linked from the navbar, translated EN + VI.

### Out
- Per-product or per-category thresholds. The threshold is one store-wide number.
- Creating or deleting settings from the UI. New keys arrive with code and a migration.
- Alerts, e-mails, purchase orders or any reorder workflow.
- Stock history or trends.
- Authentication on the catalogue endpoints (`/api/products`, including stock levels), which stay
  public (see Constraints).
  - Superseded for stock levels (2026-12-05): SEC-AUTH-001 protects the `/api/products` group by
    default, and SEC-AUTH-002 decided stock levels are admin-only (`specs/token-audience/`, OQ-3).
- Filtering or paging the chart.

### Anti-goals
- Colour as the only low-stock signal.
- A charting library. The main bundle is ~494 kB against Vite's 500 kB warning
  (`.agent/memory/domains/frontend-spa.md`).
- A new service for one setting.
- The `settings` table entering the Debezium CDC stream.

## Constraints & assumptions
- Vertical Slice in `Products.API`: `DbContext` directly in handlers, `ResultModel<T>` returns,
  a FluentValidation validator on every command, business errors as `DataVerificationException`.
  `GlobalExceptionHandler` answers those, and validator failures, with HTTP 400 and a
  `ResultModel<string>` body (`isError: true`, `errorMessage`), not ProblemDetails, despite what
  `AGENTS.md` says.
- Debezium captures an explicit table list
  (`src/Mango.AppHost/init-configs/products/application.properties`:
  `products`, `catalog_types`, `debezium_signal`), so a new `settings` table stays out of CDC with
  no config change. Keep it that way.
- The gateway routes by path prefix; `/api/catalog-types` already maps a second prefix to
  `products-cluster`, so `/api/settings` follows it.
- `/api/settings` (GET and PUT) requires an admin token: `Products.API` validates JWTs from the
  active identity provider (`ServiceUrls__IdentityApp`, passed in by the AppHost) and applies the
  shared `Admin` policy from `Mango.Infrastructure` (the `mango` scope plus the admin role). The
  same policy guards checkout health and coupon admin, and the SPA already sends the bearer token.
  - Added after the code review on 2026-12-05. The first draft left the endpoint open, matching
    the rest of `Products.API`.
  - The catalogue endpoints stay public. The existing `PUT /api/products` and
    `DELETE /api/products/{id}` are still open; closing them is separate work.
    - Superseded (2026-12-05): SEC-AUTH-001 put `AdminOnly` on the `/api/products` group, which
      closes the product writes and, by SEC-AUTH-002's OQ-3 (`specs/token-audience/`), stock levels.
      Only the catalogue reads stay anonymous.
- 34 seeded products. Returning all products unpaged is fine at this size.

## Approaches

| | Approach | Trade-off | Outcome |
|---|---|---|---|
| A | `settings` table in `Products.API`, gateway prefix `/api/settings` to `products-cluster` | Stock levels and threshold come from one database in one call; a "general" table lives in the products service | **Chosen** (recommended, accepted 2026-12-04) |
| B | New `Settings.API` service with its own database | Truly shared, but a new project, database, AppHost and gateway wiring for one value, and the view must join two services | Rejected: cost far above need |
| C | Shared settings library, one table per service | A new cross-cutting pattern with no second consumer | Dropped |

Within A, the user chose a **general key/value settings table with a store-wide threshold** over a
per-product threshold table or column, and asked that each row record its value's type.

## Design

### Backend — `src/Services/Products.API`

**Entity** `Entities/Setting.cs`, configured in `Data/EntityTypeConfigurations/SettingConfiguration.cs`:

| Column (snake_case) | Type | Notes |
|---|---|---|
| `key` | `varchar(100)` | primary key, e.g. `inventory.reorder_threshold` |
| `value` | `varchar(500)` | always stored as text, normalised per type |
| `value_type` | `varchar(20)` | enum `SettingValueType` stored as its name |

`SettingValueType` = `Text | Char | Integer | Decimal | Boolean`. Seed through `HasData`:
`("inventory.reorder_threshold", "10", Integer)`. One EF Core migration, `AddSettings`. Key names
live as constants in `Entities/SettingKeys.cs` (shared by both slices, so neither calls the other).

**Slice `Features/Settings/`**
- `GetSettings.Query` → `ResultModel<List<SettingDto>>`, ordered by key.
  `SettingDto { Key, Value, ValueType }` (`ValueType` serialised as its name).
- `UpdateSetting.Command { Key, Value }` → `ResultModel<SettingDto>` (the saved, normalised row).
  - Validator: `Key` not empty, max 100; `Value` not null, max 500.
  - Handler: unknown key → `DataVerificationException`. Parses `Value` against the row's type with
    the invariant culture and stores the normalised form:

    | Type | Accepts | Stored as |
    |---|---|---|
    | `Text` | anything | as given |
    | `Char` | exactly one character | as given |
    | `Integer` | `int` | `int.ToString(InvariantCulture)` (`" 007 "` → `"7"`) |
    | `Decimal` | `decimal` | `decimal.ToString(InvariantCulture)` |
    | `Boolean` | `true` / `false`, any case | `"true"` / `"false"` |

    Failure → `DataVerificationException` naming the key and the expected type.
  - Key-specific rule: `inventory.reorder_threshold` must be ≥ 0.

**Slice `Features/Products/GetStockLevels.cs`**
- `GetStockLevels.Query` → `ResultModel<StockLevelsDto>`:
  `StockLevelsDto { ReorderThreshold, Products: List<StockLevelDto> }`,
  `StockLevelDto { Id, Name, Stock, IsLowStock }`.
- Reads the threshold setting; if the row is missing or does not parse, falls back to 10
  (the seed value).
- `IsLowStock = Stock < ReorderThreshold`, strictly below ("below a reorder threshold"). So a
  threshold of 0 flags nothing.
- All products, sorted by `Stock` ascending, then `Name`.

**Routes**
- `Routes/SettingEndpoints.cs` → `MapSettingsApi()`: `GET /api/settings`, `PUT /api/settings`
  (body `{ key, value }`, mirroring `PUT /api/products`). The group is guarded by
  `.RequireAuthorization(AuthorizationOptionsExtensions.AdminPolicy)`, so it returns 401 without a
  token and 403 for a non-admin. Mapped in `Extensions/WebApplicationExtensions.cs` next to
  `MapCatalogTypesApi()`.
- `ProductEndpoints`: `GET /api/products/stock-levels` (no clash: the id route has a `:guid`
  constraint).
- `src/Gateway/Mango.Gateway/appsettings.json`: `settings-route`, `/api/settings/{**catch-all}` to
  `products-cluster`.

### Frontend — `src/UI/mango-ui/src`
- **Types:** `types/setting.ts` (`SettingValueType` union, `Setting`); `StockLevel` and
  `StockLevels` in `types/product.ts`.
- **API:** `api/settingsApi.ts` (`fetchSettings`, `updateSetting`), registered in `hooks/useApi.ts`;
  `fetchStockLevels` in `api/productsApi.ts`.
- **Routes:** `ROUTES.ADMIN_INVENTORY = '/admin/inventory'` and
  `ROUTES.ADMIN_SETTINGS = '/admin/settings'`, both wrapped in `AdminRoute` in `App.tsx`.
- **Lazy-loaded admin pages (user decision, 2026-12-04):** the main chunk is 494.12 kB (measured)
  and one admin page costs ~8.6 kB, so two more would cross Vite's 500 kB warning. All three
  admin pages (`AdminProductsPage`, `AdminInventoryPage`, `AdminSettingsPage`) load through
  `React.lazy` + `Suspense` in `App.tsx`, mapping the named export to `default`. They must leave
  the static `@/pages` barrel import path (drop them from `pages/index.ts`); otherwise the static
  import, with its CSS side effects, keeps them in the main chunk. This is the SPA's first lazy
  route, so it gets recorded in `.agent/memory/domains/frontend-spa.md` on completion.
- **Navbar:** for admins, "Inventory" and "Settings" links beside the existing Admin link (the
  existing pattern; no new admin sub-navigation).
- **i18n:** `nav.inventory`, `nav.settings`, and new `inventory.*` and `settings.*` groups, in
  both `locales/en` and `locales/vi`.

**`/admin/settings` (`pages/AdminSettingsPage/`)**: one row per setting: a translated label
(falling back to the raw key), an input chosen by type (`Integer`/`Decimal` number,
`Boolean` checkbox, `Char` text with `maxLength=1`, `Text` text), and a Save button per row,
disabled while unchanged or saving. On success it shows "Saved". `/admin/inventory` fetches with
`useFetch`'s `ttl: 0`, so it never shows a cached copy: stock changes with every checkout, and a
new threshold must show on the next load. On failure (axios throws on the 400) it shows a
**translated** message inline, chosen in
this order:
1. a key-specific message, if one exists for the setting (today only the reorder threshold:
   "must be a whole number, 0 or more");
2. otherwise a message for the setting's type (`Integer` "must be a whole number", `Decimal`
   "must be a number", `Char` "must be exactly one character", `Text` "must be 500 characters or
   fewer", `Boolean` "must be true or false");
3. otherwise the server's `errorMessage` from `err.response.data` (as `api/chat.ts` already reads
   its error body).

Any failure other than a 400 shows the generic `common.error`. The server's English text never
reaches a Vietnamese admin for a known key or type. Number inputs carry no client-side `min`, so
the server stays the single source of truth for the rules. Loading and error states reuse the
admin page's skeleton and retry patterns.

**`/admin/inventory` (`pages/AdminInventoryPage/`)**: hand-built HTML/CSS horizontal bar chart:

```
Inventory
5 of 34 products are below the reorder threshold of 10.          Change threshold →

                   Reorder at 10
                   ┆
Samosa           ▇▇┆                           3   ⚠ Low stock
Paneer Tikka     ▇▇┆▇                          8   ⚠ Low stock
Garlic Naan      ▇▇┆▇▇▇▇▇▇▇▇▇▇▇               30
Mango Lassi      ▇▇┆▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇  100
```

- Horizontal bars, because 34 product names read better as row labels than as rotated axis labels.
- Columns per row: name, bar track, value, status. Status is `⚠` plus the text "Low stock" for
  low rows and empty otherwise.
- Bar length = `stock / scaleMax`, with `scaleMax = max(largest stock, threshold, 1)`, so the
  threshold line always sits inside the track and an all-zero catalogue cannot divide by zero.
- A dashed threshold line spans the track, labelled "Reorder at N".
- Low bars use a warm accent and others `--accent-blue`. Theme variables only, so light and dark
  both work. Colour is redundant here: the icon, the label, the line and the sort order carry the
  meaning.
- The rows are an ordered list whose text reads "Samosa, 3, Low stock". Bars and the line are
  `aria-hidden`; the summary sentence states the threshold in text.
- An empty catalogue shows a message instead of the chart. "Change threshold" links to
  `/admin/settings`.

## Left to the builder
- Exact CSS: column widths, how the row collapses on narrow screens (it must stay readable at
  375 px, and the navbar's extra links must wrap rather than overflow), bar thickness, which warm
  accent.
- Exact translation wording (EN and VI).
- Test-class layout inside `tests/Services/Products.API.Tests/Features/`.

## Open questions
- None open. Resolved by the user on 2026-12-04:
  - threshold scope: one store-wide number;
  - storage: a general typed key/value table in `Products.API`;
  - bundle budget: lazy-load the admin pages;
  - error language: translate in the SPA by key and type, falling back to the server's text.
  - on 2026-12-05, from the code review: `/api/settings` is admin-only.

## Related
- Ticket: `.agent/tickets/LOW-STOCK-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
