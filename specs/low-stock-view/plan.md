# Low-stock view and store settings: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An admin-only bar chart of every product's stock that marks products below a store-wide
reorder threshold with an icon and a text label, plus a settings page backed by a typed key/value
`settings` table where admins change that threshold.

**Architecture:** `Products.API` gains a `settings` table with two slices (`GetSettings`,
`UpdateSetting`) and one query, `GetStockLevels`, that reads products and the threshold in one
call. The gateway routes `/api/settings` to `Products.API`. The SPA adds two lazy-loaded admin
pages, and lazy-loads the existing products admin page as well, to stay under Vite's 500 kB warning.

**Tech Stack:** .NET 11 minimal APIs, EF Core 10 (Npgsql, snake_case naming), FluentValidation, the
in-house mediator, YARP; React 19 + TypeScript strict + Vite 8, i18next; xUnit + Moq + Shouldly
with the EF Core in-memory provider.

**Spec:** `specs/low-stock-view/spec.md` (approved), with `acceptance-criteria.md` and
`test-plan.md` beside it. Ticket: `.agent/tickets/LOW-STOCK-001/ticket.md`.

## Global Constraints

- Vertical Slice: `DbContext` directly in handlers, no repository, no cross-slice calls. Handlers return `ResultModel<T>`; business errors throw `DataVerificationException` (HTTP 400, `ResultModel<string>` body).
- Every command has a FluentValidation validator.
- No new NuGet or npm packages: no charting library. Use pnpm, never npm.
- TypeScript strict, no `any`. Prefer `@/` imports and `import type`.
- Test names follow `Method_When_Condition_Then_Result`; assertions use Shouldly.
- No new compiler warnings. The baseline is 108 distinct warning lines, 7 of them in `Products.API`, saved at `C:\Users\Dang\AppData\Local\Temp\claude\s\936359577329\scratchpad\baseline-warnings.txt`.
- The setting key is exactly `inventory.reorder_threshold`, seeded `"10"` as `Integer`. The fallback threshold is `10`.
- Low stock means `stock < threshold`, strictly below.
- Parse with `CultureInfo.InvariantCulture` and no thousands separators.
- Do not add `settings` to the Debezium include list in `src/Mango.AppHost/init-configs/products/application.properties`.
- Styling uses theme CSS variables only (`--accent-blue`, `--accent-peach`, `--text-main`, …), so light and dark themes both work. Low stock is never signalled by colour alone.
- Every new UI string exists in both `locales/en/translation.json` and `locales/vi/translation.json`.
- Bundle: the main `index-*.js` stays under the 494.11 kB baseline, and no chunk exceeds 500 kB.
- Commit messages are Conventional Commits ending with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **A decimal typed with a comma.** Vietnamese users write `"2,5"`. It must be rejected, not stored as `25`. Pinned in Task 3: `HandleAsync_When_DecimalUsesCommaSeparator_Then_Throws`.
2. **Threshold 0 with out-of-stock products.** Nothing is flagged, a zero-length bar still shows the value `0`, and nothing divides by zero. Pinned in Task 4 (`HandleAsync_When_ThresholdIsZero_Then_FlagsNothing`); the `scaleMax` rule lives in Task 6.
3. **A new threshold seen within the cache window.** An admin saves a threshold, then opens Inventory within 60 s, and must see the new value. Inventory fetches with `ttl: 0` (Task 6) and has a manual check in Task 8.
4. **Long product names at 375 px.** The name may wrap, but the value and the "Low stock" label stay visible. Manual check in Task 8.
5. **A save that fails without a 400** (network error or 500). The page shows the generic `common.error`, not a type message that wrongly blames the value. Task 7 states the rule; Task 8 checks it manually.

---

### Task 1: `settings` table, seed and migration

**Files:**
- Create: `src/Services/Products.API/Entities/Setting.cs`, `src/Services/Products.API/Entities/SettingValueType.cs`, `src/Services/Products.API/Entities/SettingKeys.cs`, `src/Services/Products.API/Data/EntityTypeConfigurations/SettingConfiguration.cs`
- Modify: `src/Services/Products.API/Data/ProductDbContext.cs` (add `DbSet<Setting> Settings`)
- Generate: `src/Services/Products.API/Data/Migrations/<timestamp>_AddSettings.cs` + `.Designer.cs`, updated `ProductDbContextModelSnapshot.cs`
- Test: `tests/Services/Products.API.Tests/Data/SettingConfigurationTests.cs`

**Interfaces:**
- Produces:
  - `public enum SettingValueType { Text, Char, Integer, Decimal, Boolean }`
  - `public class Setting { required string Key; required string Value; SettingValueType ValueType; }` (properties with `get; set;`; it does **not** derive from `EntityBase<T>`)
  - `public static class SettingKeys { const string ReorderThreshold = "inventory.reorder_threshold"; const int DefaultReorderThreshold = 10; }`
  - `ProductDbContext.Settings`

- [ ] **Step 1: Write the failing test** `Model_When_Built_Then_SeedsReorderThresholdSetting`. It builds an in-memory `ProductDbContext`, then reads `context.Model.FindEntityType(typeof(Setting))!.GetSeedData()` and asserts one entry with `Key == "inventory.reorder_threshold"`, `Value == "10"` and `ValueType == SettingValueType.Integer`.
- [ ] **Step 2: Run** `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj --filter "FullyQualifiedName~SettingConfigurationTests"`. Expected: build FAIL (`Setting` does not exist).
- [ ] **Step 3: Implement the entity, enum, keys and configuration.**
  - Table `settings`; key `Key`, max length 100; `Value` required, max 500.
  - `ValueType` uses `.HasConversion<string>()`, max 20.
  - `HasData(new Setting { Key = SettingKeys.ReorderThreshold, Value = "10", ValueType = SettingValueType.Integer })`.
  - Snake-case naming yields the columns `key`, `value`, `value_type`.
- [ ] **Step 4: Run the test.** Expected: PASS.
- [ ] **Step 5: Generate the migration** with `dotnet ef migrations add AddSettings --project src/Services/Products.API --output-dir Data/Migrations`. Read the generated `Up`. It must create only `settings` (`key varchar(100)` PK, `value varchar(500)`, `value_type varchar(20)`) and insert the seed row. If it touches any other table, stop: the model has drifted, so report it rather than ship it.
- [ ] **Step 6: Build** with `dotnet build src/Services/Products.API/Products.API.csproj`. Expected: success and no warnings beyond the 7 baseline `Products.API` lines.
- [ ] **Step 7: Commit:** `feat(products): add typed settings table seeded with reorder threshold (LOW-STOCK-001)`.

### Task 2: Read settings (`GET /api/settings`) and gateway route

**Files:**
- Create: `src/Services/Products.API/Dtos/SettingDto.cs`, `src/Services/Products.API/Features/Settings/GetSettings.cs`, `src/Services/Products.API/Routes/SettingEndpoints.cs`
- Modify: `src/Services/Products.API/Extensions/WebApplicationExtensions.cs` (add `app.MapSettingsApi();` after `app.MapCatalogTypesApi();`), `src/Gateway/Mango.Gateway/appsettings.json`, `tests/Services/Products.API.Tests/GlobalUsings.cs` (add `global using Products.API.Features.Settings;`)
- Test: `tests/Services/Products.API.Tests/Features/Settings/GetSettingsTests.cs`

**Interfaces:**
- Consumes: Task 1's `Setting`, `ProductDbContext.Settings`.
- Produces:
  - `public record SettingDto { required string Key; required string Value; required string ValueType; }`, where `ValueType` holds the enum's name, set after materialising.
  - `GetSettings.Query : IQuery<List<SettingDto>>` with `internal class Handler(ProductDbContext)`.
  - `SettingEndpoints.MapSettingsApi()`: an `extension(WebApplication)` block like `CatalogTypeEndpoints`, with group `/api/settings`, tag `"Settings"` and `GET /`.

- [ ] **Step 1: Write the failing test** `HandleAsync_When_SettingsExist_Then_ReturnsAllOrderedByKey` (AC-2). Seed `("b.key", "x", Text)` and `("a.key", "1", Integer)`. Assert `Data.Select(s => s.Key)` is `["a.key", "b.key"]` and `Data[0].ValueType == "Integer"`.
- [ ] **Step 2: Run** with `--filter "FullyQualifiedName~GetSettingsTests"`. Expected: build FAIL.
- [ ] **Step 3: Implement** `GetSettings`, `SettingDto` and `SettingEndpoints` (GET only for now), and map it.
- [ ] **Step 4: Add the gateway route** in `src/Gateway/Mango.Gateway/appsettings.json`, next to `catalog-types-route`:
  `"settings-route": { "ClusterId": "products-cluster", "Match": { "Path": "/api/settings/{**catch-all}" } }`
- [ ] **Step 5: Run the test.** Expected: PASS. Then build `Products.API` and `Mango.Gateway`. Expected: success, no new warnings.
- [ ] **Step 6: Commit:** `feat(products): expose settings read endpoint through the gateway (LOW-STOCK-001)`.

### Task 3: Update a setting (`PUT /api/settings`)

**Files:**
- Create: `src/Services/Products.API/Features/Settings/UpdateSetting.cs`
- Modify: `src/Services/Products.API/Routes/SettingEndpoints.cs` (add `PUT /`)
- Test: `tests/Services/Products.API.Tests/Features/Settings/UpdateSettingTests.cs`, `tests/Services/Products.API.Tests/Features/Settings/UpdateSettingValidatorTests.cs`

**Interfaces:**
- Consumes: `Setting`, `SettingValueType`, `SettingKeys.ReorderThreshold`, `SettingDto`.
- Produces:
  - `UpdateSetting.Command : ICommand<SettingDto> { required string Key; string? Value; }` with a nested `Validator` and `internal class Handler(ProductDbContext)`.
  - Route `PUT /api/settings` with body `{ "key": "...", "value": "..." }`, returning `Results.Ok(result)`.

Parsing rules (spec "Design"); on failure, throw `DataVerificationException` naming the key and the type:

| Type | Accept | Store |
|---|---|---|
| `Text` | any | as given |
| `Char` | `Value.Length == 1` | as given |
| `Integer` | `int.TryParse(v, NumberStyles.Integer, Invariant)` | `n.ToString(Invariant)` |
| `Decimal` | `decimal.TryParse(v, NumberStyles.Number & ~NumberStyles.AllowThousands, Invariant)` | `d.ToString(Invariant)` |
| `Boolean` | `bool.TryParse(v)` | `"true"` / `"false"` |

Key rule: when `Key == SettingKeys.ReorderThreshold`, the parsed integer must be `>= 0`. An unknown key throws `DataVerificationException`.

- [ ] **Step 1: Write the failing handler tests.** Each test seeds one row of the type under test.
  - `HandleAsync_When_IntegerHasWhitespaceAndLeadingZeros_Then_StoresNormalizedValue`: `" 007 "` gives `"7"` in `result.Data.Value` and in the DB (AC-3).
  - `[Theory] HandleAsync_When_IntegerIsInvalid_Then_ThrowsAndKeepsValue` with `"abc"` and `"1.5"`: throws `DataVerificationException`, and the DB value is unchanged (AC-4).
  - `HandleAsync_When_DecimalIsValid_Then_StoresInvariantValue`: `"2.50"` gives `"2.50"` (AC-5).
  - `HandleAsync_When_DecimalIsInvalid_Then_Throws`: `"two"` (AC-5).
  - `HandleAsync_When_DecimalUsesCommaSeparator_Then_Throws`: `"2,5"` (Review Focus 1).
  - `HandleAsync_When_BooleanIsUpperCase_Then_StoresLowerCase`: `"TRUE"` gives `"true"` (AC-6).
  - `HandleAsync_When_BooleanIsInvalid_Then_Throws`: `"yes"` (AC-6).
  - `HandleAsync_When_CharIsSingleCharacter_Then_Stores`: `"x"` (AC-7).
  - `[Theory] HandleAsync_When_CharIsNotSingleCharacter_Then_Throws` with `""` and `"xy"` (AC-7).
  - `HandleAsync_When_TextIsGiven_Then_StoresAsGiven`: `"  Hello, world  "` is stored unchanged, and so is a 500-character string (AC-8).
  - `HandleAsync_When_KeyDoesNotExist_Then_Throws` (AC-9).
  - `HandleAsync_When_ReorderThresholdIsNegative_Then_Throws`: `"-1"` (AC-10).
  - `HandleAsync_When_ReorderThresholdIsZero_Then_Stores`: `"0"` (AC-10).
- [ ] **Step 2: Write the failing validator tests** (AC-11), using `new UpdateSetting.Command.Validator().Validate(cmd)`:
  - `Validate_When_KeyIsEmpty_Then_HasError`
  - `Validate_When_KeyExceeds100Characters_Then_HasError`
  - `Validate_When_ValueIsNull_Then_HasError`
  - `Validate_When_ValueExceeds500Characters_Then_HasError`
  - `Validate_When_KeyAndValueAreValid_Then_IsValid`
- [ ] **Step 3: Run** with `--filter "FullyQualifiedName~UpdateSetting"`. Expected: build FAIL.
- [ ] **Step 4: Implement the validator.** `Key`: `NotEmpty().MaximumLength(100)`. `Value`: `NotNull().MaximumLength(500)`.
- [ ] **Step 5: Implement the handler and add the `PUT` route.**
- [ ] **Step 6: Run** with `--filter "FullyQualifiedName~UpdateSetting"`. Expected: all PASS.
- [ ] **Step 7: Commit:** `feat(products): validate and update typed settings (LOW-STOCK-001)`.

### Task 4: Stock levels (`GET /api/products/stock-levels`)

**Files:**
- Create: `src/Services/Products.API/Dtos/StockLevelDto.cs`, `src/Services/Products.API/Dtos/StockLevelsDto.cs`, `src/Services/Products.API/Features/Products/GetStockLevels.cs`
- Modify: `src/Services/Products.API/Routes/ProductEndpoints.cs` (add `GET /stock-levels`)
- Test: `tests/Services/Products.API.Tests/Features/Products/GetStockLevelsTests.cs`

**Interfaces:**
- Consumes: `ProductDbContext.Settings`, `SettingKeys`. It reads the table directly; it does not call the Settings slice.
- Produces:
  - `public record StockLevelDto { Guid Id; required string Name; int Stock; bool IsLowStock; }`
  - `public record StockLevelsDto { int ReorderThreshold; required List<StockLevelDto> Products; }`
  - `GetStockLevels.Query : IQuery<StockLevelsDto>`
  - Route `GET /api/products/stock-levels`

- [ ] **Step 1: Write the failing tests.**
  - `HandleAsync_When_StockIsBelowThreshold_Then_FlagsLowStock`: threshold `"10"`, stock 9 and 10. The 9 is low, the 10 is not, and `ReorderThreshold == 10` (AC-12).
  - `HandleAsync_When_ProductsExist_Then_SortsByStockThenName`: `(B, 5)`, `(A, 5)` and `(C, 1)` come back as `C, A, B` (AC-13).
  - `HandleAsync_When_ThresholdSettingIsMissing_Then_UsesDefaultOfTen` (AC-14).
  - `HandleAsync_When_ThresholdSettingIsUnparsable_Then_UsesDefaultOfTen`: value `"abc"` (AC-14).
  - `HandleAsync_When_ThresholdIsZero_Then_FlagsNothing`: a product with stock 0 is not low (Review Focus 2).
  - `HandleAsync_When_NoProducts_Then_ReturnsEmptyListWithThreshold`.
- [ ] **Step 2: Run** with `--filter "FullyQualifiedName~GetStockLevelsTests"`. Expected: build FAIL.
- [ ] **Step 3: Implement** the handler (two queries: the setting, then the products projection with `AsNoTracking`, ordered by `AvailableStock` then `Name`), the DTOs and the route.
- [ ] **Step 4: Run the tests.** Expected: PASS. Then run all of `Products.API.Tests`. Expected: 13 baseline tests + new tests, 0 failed.
- [ ] **Step 5: Commit:** `feat(products): add stock-levels query flagging products below the reorder threshold (LOW-STOCK-001)`.

### Task 5: Lazy-load the admin products page

**Files:**
- Modify: `src/UI/mango-ui/src/App.tsx`, `src/UI/mango-ui/src/pages/index.ts` (remove `export * from './AdminProductsPage';`)

**Interfaces:**
- Produces: the lazy-route pattern Tasks 6 and 7 copy:
  `const AdminProductsPage = lazy(() => import('@/pages/AdminProductsPage').then(m => ({ default: m.AdminProductsPage })));`
  One `<Suspense fallback={…common.loading…}>` wraps `<Routes>`.

- [ ] **Step 1: Make the change.** Import the other pages from `@/pages` as before. `AdminProductsPage` is no longer reachable through the barrel.
- [ ] **Step 2: Verify.** Run `pnpm --dir src/UI/mango-ui lint`, which must pass. Then run `pnpm --dir src/UI/mango-ui build`. Expected: a separate `AdminProductsPage-*.js` chunk, and a main `index-*.js` below 494.11 kB.
- [ ] **Step 3: Commit:** `perf(mango-ui): lazy-load the admin products page (LOW-STOCK-001)`.

### Task 6: Inventory page with the low-stock bar chart

**Files:**
- Create: `src/UI/mango-ui/src/pages/AdminInventoryPage/AdminInventoryPage.tsx`, `StockBarChart.tsx`, `AdminInventoryPage.css`, `index.ts`
- Modify:
  - `src/UI/mango-ui/src/types/product.ts`
  - `src/UI/mango-ui/src/api/productsApi.ts`
  - `src/UI/mango-ui/src/constants/routes.ts`
  - `src/UI/mango-ui/src/constants/cacheKeys.ts`
  - `src/UI/mango-ui/src/App.tsx`
  - `src/UI/mango-ui/src/components/Navbar/Navbar.tsx` (and its CSS if wrapping needs it)
  - both `translation.json` files

**Interfaces:**
- Consumes: `GET /api/products/stock-levels` (Task 4), the lazy pattern (Task 5).
- Produces:
  - `interface StockLevel { id: string; name: string; stock: number; isLowStock: boolean }`
  - `interface StockLevels { reorderThreshold: number; products: StockLevel[] }`
  - `productsApi.fetchStockLevels(): Promise<ResultModel<StockLevels>>`
  - `ROUTES.ADMIN_INVENTORY = '/admin/inventory'`
  - `ROUTES.ADMIN_SETTINGS = '/admin/settings'` (added here so the "Change threshold" link compiles; Task 7 adds the page)
  - `CACHE_KEYS.STOCK_LEVELS = 'stock-levels'`
  - `StockBarChart({ products, threshold }: { products: StockLevel[]; threshold: number })`
- i18n keys:
  - `nav.inventory` "Inventory"
  - `inventory.title` "Inventory"
  - `inventory.summary_one` / `inventory.summary_other`: "{{count}} of {{total}} products is/are below the reorder threshold of {{threshold}}."
  - `inventory.reorderAt` "Reorder at {{threshold}}"
  - `inventory.lowStock` "Low stock"
  - `inventory.changeThreshold` "Change threshold"
  - `inventory.empty` "No products yet."
  - `inventory.chartLabel` "Stock by product"
  - plus Vietnamese for each

- [ ] **Step 1: Add the types, API call, route constants, cache key and i18n keys** above.
- [ ] **Step 2: Build `StockBarChart`.**
  - An `<ol aria-label={t('inventory.chartLabel')}>`, one `<li>` per product, in server order.
  - Each row has four columns: name, an `aria-hidden` bar track, the value, and the status (`⚠` with `aria-hidden` plus the visible text `inventory.lowStock` on low rows only).
  - Bar width is `stock / scaleMax * 100%`, with `scaleMax = Math.max(maxStock, threshold, 1)`.
  - One `aria-hidden` dashed threshold line at `threshold / scaleMax * 100%` of the track, labelled `inventory.reorderAt`.
  - Low bars use `--accent-peach` and the rest `--accent-blue`.
- [ ] **Step 3: Build `AdminInventoryPage`.**
  - `useFetch(CACHE_KEYS.STOCK_LEVELS, …, { ttl: 0 })`.
  - The summary sentence uses `count` = the low products and `total` = all products.
  - A `Link` to `ROUTES.ADMIN_SETTINGS` with the text `inventory.changeThreshold`.
  - An `inventory.empty` message when the list is empty.
  - Loading, error and retry reuse the `admin-page`, `skeleton-row` and `admin-error` classes from `AdminProductsPage.css`.
- [ ] **Step 4: Wire it up.** Add a lazy `AdminInventoryPage` route wrapped in `AdminRoute` in `App.tsx`. Add a navbar link for admins only, beside the Admin link. The navbar must wrap, not overflow, at 375 px.
- [ ] **Step 5: Verify** with `pnpm --dir src/UI/mango-ui lint` and `build`. Expected: both pass, an `AdminInventoryPage-*.js` chunk, and the main chunk under 494.11 kB.
- [ ] **Step 6: Commit:** `feat(mango-ui): add inventory page with low-stock bar chart (LOW-STOCK-001)`.

### Task 7: Settings page

**Files:**
- Create:
  - `src/UI/mango-ui/src/types/setting.ts`
  - `src/UI/mango-ui/src/api/settingsApi.ts`
  - `src/UI/mango-ui/src/pages/AdminSettingsPage/AdminSettingsPage.tsx`
  - `SettingRow.tsx`, `settingErrorMessage.ts`, `AdminSettingsPage.css`, `index.ts`
- Modify:
  - `src/UI/mango-ui/src/types/index.ts` (if it re-exports types)
  - `src/UI/mango-ui/src/hooks/useApi.ts` (add `settings: settingsApi(apiClient)`)
  - `src/UI/mango-ui/src/constants/cacheKeys.ts`
  - `src/UI/mango-ui/src/App.tsx`
  - `Navbar.tsx`
  - both `translation.json` files

**Interfaces:**
- Consumes: `GET` and `PUT /api/settings` (Tasks 2 and 3), `ROUTES.ADMIN_SETTINGS` (Task 6), the lazy pattern (Task 5).
- Produces:
  - `type SettingValueType = 'Text' | 'Char' | 'Integer' | 'Decimal' | 'Boolean'`
  - `interface Setting { key: string; value: string; valueType: SettingValueType }`
  - `settingsApi(apiClient)` with `fetchSettings(): Promise<ResultModel<Setting[]>>` and `updateSetting(key: string, value: string): Promise<ResultModel<Setting>>`
  - `CACHE_KEYS.SETTINGS = 'settings'`
  - `settingErrorMessage(t: TFunction, exists: (key: string) => boolean, setting: Setting, serverMessage?: string): string`
- i18n keys:
  - `nav.settings` "Settings"
  - `settings.title` "Settings"
  - `settings.saved` "Saved"
  - `settings.items.inventory_reorder_threshold.label` "Reorder threshold"
  - `settings.items.inventory_reorder_threshold.error` "Must be a whole number, 0 or more."
  - `settings.errors.Integer` "Must be a whole number."
  - `settings.errors.Decimal` "Must be a number."
  - `settings.errors.Char` "Must be exactly one character."
  - `settings.errors.Text` "Must be 500 characters or fewer."
  - `settings.errors.Boolean` "Must be true or false."
  - plus Vietnamese for each

  An item key is the setting key with every `.` replaced by `_`.

- [ ] **Step 1: Add the types, API client, `useApi` entry, cache key and i18n keys.**
- [ ] **Step 2: Implement `settingErrorMessage`.** Return the first that applies:
  1. `settings.items.<itemKey>.error`, if `exists(...)`;
  2. else `settings.errors.<valueType>`, if it exists;
  3. else `serverMessage`;
  4. else `t('common.error')`.
- [ ] **Step 3: Implement `SettingRow`.**
  - Label: `settings.items.<itemKey>.label`, with `defaultValue` set to the raw key.
  - Input by type: `Integer` is `type="number" step="1"`; `Decimal` is `type="number" step="any"`; `Boolean` is a checkbox sending `"true"` or `"false"`; `Char` is a text input with `maxLength={1}`; `Text` is a text input with `maxLength={500}`. No `min`.
  - Save is disabled while unchanged or saving.
  - On success, show `settings.saved` and adopt the returned value.
  - On failure:
    - If `axios.isAxiosError(err) && err.response?.status === 400`, show `settingErrorMessage(t, i18n.exists, setting, err.response.data?.errorMessage)`.
    - Otherwise show `t('common.error')` (Review Focus 5).
- [ ] **Step 4: Implement `AdminSettingsPage`.** Use `useFetch(CACHE_KEYS.SETTINGS, …)`, render one `SettingRow` per setting, and reuse the loading, error and retry pattern.
- [ ] **Step 5: Wire it up.** Add a lazy `AdminSettingsPage` route in `AdminRoute`, and an admin-only navbar link.
- [ ] **Step 6: Verify** with `pnpm --dir src/UI/mango-ui lint` and `build`. Expected: both pass, three admin chunks, the main chunk under 494.11 kB, and no chunk over 500 kB (AC-22 and AC-23).
- [ ] **Step 7: Commit:** `feat(mango-ui): add settings page for typed store settings (LOW-STOCK-001)`.

### Task 8: End-to-end verification, docs, memory and evidence

**Files:**
- Modify:
  - `docs/infrastructure/database-schema.md` (add the `settings` table under `productdb`)
  - `.agent/memory/domains/frontend-spa.md` (admin routes are lazy-loaded; the `@/pages` barrel no longer exports admin pages)
  - `specs/low-stock-view/acceptance-criteria.md` (tick with evidence)
  - `specs/low-stock-view/spec.md` (status `shipped` only after merge, so leave it `approved` here)
  - `.agent/tickets/LOW-STOCK-001/ticket.md`

- [ ] **Step 1: Full checks.**
  - `dotnet build MangoAspire.sln`: compare its distinct warnings with the baseline file. Expected: no new lines.
  - `dotnet test MangoAspire.sln`: expected 0 failed.
  - `dotnet format --verify-no-changes MangoAspire.sln`: expected a clean exit.
- [ ] **Step 2: Running app.** Start `dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj`, then through the gateway:
  - `GET /api/settings` returns the seeded threshold (AC-1, AC-15).
  - `GET /api/products/stock-levels` returns 34 products (AC-15).
  - In the SPA as an admin:
    - AC-16 to AC-19, AC-21: check Review Focus 3 and 4 along the way (save a threshold, then open Inventory at once; resize to 375 px).
    - Review Focus 5: stop `products-api` and save.
  - As a non-admin: AC-20.
  - If Docker or the AppHost cannot run here, record which ACs remain manual for the user, and do not tick them.
- [ ] **Step 3: Docs and memory.** Update the two files above. Run `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-agent-harness.ps1 -Check`. Expected: `harness check: OK`.
- [ ] **Step 4: Evidence.** Tick each AC that has evidence, using the format in `acceptance-criteria.md`, then re-run the `-Check`.
- [ ] **Step 5: Commit:** `docs(products): document settings table and lazy admin routes (LOW-STOCK-001)`.
