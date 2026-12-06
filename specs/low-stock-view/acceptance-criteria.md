# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

## Settings storage and API

- [x] AC-1: Given a freshly migrated products database, when `GET /api/settings` is called, then it
  returns `inventory.reorder_threshold` with value `10` and type `Integer`.
  - Evidence: throwaway Postgres run on 2026-12-04: `AddSettings` applied, then `psql -c "select key, value, value_type from settings"` -> `inventory.reorder_threshold | 10 | Integer`. `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-05 -> 34 passed. Playwright `settings and stock levels through the gateway › GET /api/settings lists the reorder threshold as an Integer` (admin token). xUnit `EnsureCreated_When_DatabaseIsNew_Then_ContainsReorderThresholdSetting`.
- [x] AC-2: Given settings exist, when `GetSettings` runs, then every setting is returned with its
  key, value and type name, ordered by key.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_SettingsExist_Then_ReturnsAllOrderedByKey`.
- [x] AC-3: Given an `Integer` setting, when `UpdateSetting` receives `" 007 "`, then it stores and
  returns `"7"`.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_IntegerHasWhitespaceAndLeadingZeros_Then_StoresNormalizedValue`. `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-05 -> 34 passed. Playwright `PUT stores an integer in normalised form` (`" 007 "` -> `"7"`).
- [x] AC-4: Given an `Integer` setting, when `UpdateSetting` receives `"abc"` or `"1.5"`, then it
  throws `DataVerificationException` and the stored value is unchanged.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_IntegerIsInvalid_Then_ThrowsAndKeepsValue` (`"abc"`, `"1.5"`, `""`). `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-05 -> 34 passed. Playwright `PUT rejects "abc"` and `PUT rejects "1.5"` (400, value kept).
- [x] AC-5: Given a `Decimal` setting, when `UpdateSetting` receives `"2.50"`, then it is accepted
  and stored in invariant form; `"two"` is rejected with `DataVerificationException`.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_DecimalIsValid_Then_StoresInvariantValue`, `HandleAsync_When_DecimalIsInvalid_Then_Throws`, `HandleAsync_When_DecimalUsesCommaSeparator_Then_Throws`.
- [x] AC-6: Given a `Boolean` setting, when `UpdateSetting` receives `"TRUE"`, then it stores
  `"true"`; `"yes"` is rejected with `DataVerificationException`.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_BooleanIsUpperCase_Then_StoresLowerCase`, `HandleAsync_When_BooleanIsInvalid_Then_Throws`.
- [x] AC-7: Given a `Char` setting, when `UpdateSetting` receives `"x"`, then it is stored; `""` or
  `"xy"` is rejected with `DataVerificationException`.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_CharIsSingleCharacter_Then_Stores`, `HandleAsync_When_CharIsNotSingleCharacter_Then_Throws`.
- [x] AC-8: Given a `Text` setting, when `UpdateSetting` receives any string up to 500 characters,
  then it is stored as given.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_TextIsGiven_Then_StoresAsGiven` (padded string and 500 characters).
- [x] AC-9: Given no setting with the key, when `UpdateSetting` runs, then it throws
  `DataVerificationException`.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_KeyDoesNotExist_Then_Throws`.
- [x] AC-10: Given `inventory.reorder_threshold`, when `UpdateSetting` receives `"-1"`, then it
  throws `DataVerificationException`; `"0"` is accepted.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_ReorderThresholdIsNegative_Then_Throws`, `HandleAsync_When_ReorderThresholdIsZero_Then_Stores`. `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-05 -> 34 passed. Playwright `PUT rejects "-1" for the threshold with a 400 and keeps the stored value`.
- [x] AC-11: Given an `UpdateSetting.Command` with an empty key, a key over 100 characters, a null
  value or a value over 500 characters, when validated, then the validator reports an error.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `Validate_When_KeyIsEmpty_Then_HasError`, `Validate_When_KeyExceeds100Characters_Then_HasError`, `Validate_When_ValueIsNull_Then_HasError`, `Validate_When_ValueExceeds500Characters_Then_HasError`, `Validate_When_KeyAndValueAreValid_Then_IsValid`.

## Stock levels

- [x] AC-12: Given products and a threshold of 10, when `GetStockLevels` runs, then every product is
  returned with `IsLowStock` true exactly when stock is below 10 (stock 9 is low, 10 is not), along
  with `ReorderThreshold` = 10.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_StockIsBelowThreshold_Then_FlagsLowStock`. Live on Postgres: threshold 7, `curl $GATEWAY/api/products/stock-levels` -> stock 5 low, stock 7 not low.
- [x] AC-13: Given products, when `GetStockLevels` runs, then they are sorted by stock ascending,
  then by name.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_ProductsExist_Then_SortsByStockThenName`. Live: first rows `(Samosa, 5)`, `(Paneer Tikka, 7)`, `(Aloo Gobi, 30)`.
- [x] AC-14: Given the threshold setting is missing or unparsable, when `GetStockLevels` runs, then
  it uses 10.
  - Evidence: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj` -> Passed: 43. xUnit `HandleAsync_When_ThresholdSettingIsMissing_Then_UsesDefaultOfTen`, `HandleAsync_When_ThresholdSettingIsUnparsable_Then_UsesDefaultOfTen`.
- [x] AC-15: Given the gateway is running, when the SPA calls `/api/settings` and
  `/api/products/stock-levels`, then both reach `Products.API`.
  - Evidence: `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-05 -> 34 passed. Every `/api/settings` and `/api/products/stock-levels` test calls through `Mango.Gateway` (`https://localhost:7000`), and Playwright `stock levels stay public, cover the whole catalogue, lowest first, flagging stock strictly below the threshold` reaches `Products.API` anonymously. The SPA's axios client targets the same gateway.
  - Superseded in part (2026-12-05): stock levels are now admin-only (`specs/token-audience/`, OQ-3).
    That Playwright test is renamed "stock levels are admin-only, …" and reads them with the admin's
    token; anonymous callers get 401. The gateway route this AC is about is unchanged.

## SPA

- [x] AC-16: Given an admin, when they open `/admin/inventory`, then they see one bar per product,
  a "Reorder at N" threshold line and a summary sentence with the count below the threshold.
  - Evidence: `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-04 -> 30 passed. Playwright `the inventory page as an admin › shows one bar per product, the threshold line and the low-stock count, with no console errors` (34 rows match the API's names and values; summary "1 of 34 products is below the reorder threshold of 26.").
- [x] AC-17: Given a product below the threshold, when the chart renders, then its row shows a
  warning icon and the text "Low stock", and the row's accessible text includes "Low stock".
  - Evidence: `pnpm --dir tests/e2e test` -> 30 passed. Playwright `the inventory page as an admin › marks every low product with a warning icon and the text "Low stock", and only those`. With the label deleted from `StockBarChart.tsx` that test failed (`expect(locator).toHaveText` on the status column), and it passed again once restored.
- [x] AC-18: Given an admin on `/admin/settings`, when they change the reorder threshold and save,
  then "Saved" is shown and `/admin/inventory` reflects the new threshold on its next load.
  - Evidence: `pnpm --dir tests/e2e test` -> 30 passed. Playwright `the settings page as an admin › saving a new threshold shows "Saved", and Inventory shows it straight away` (navbar link straight after saving, inside the old 60 s cache window).
- [x] AC-19: Given an invalid value, when an admin saves it on `/admin/settings`, then a message
  for that setting's key-specific rule or its type is shown inline in the selected language, and
  nothing is saved.
  - Evidence: `pnpm --dir tests/e2e test` -> 30 passed. Playwright `the settings page as an admin › an invalid threshold shows the rule inline and saves nothing` and `the rule is shown in Vietnamese when Vietnamese is selected` ("Phải là số nguyên từ 0 trở lên."); `a save that fails without a 400 shows the generic error, not the rule`.
- [x] AC-20: Given a non-admin user, when they visit `/admin/inventory` or `/admin/settings`, then
  `AdminRoute` keeps them out and the navbar shows neither link.
  - Evidence: `pnpm --dir tests/e2e test` -> 30 passed. Playwright `the new admin pages as a customer › /admin/inventory is not linked, and opening it sends the customer home` and the same for `/admin/settings`.
- [x] AC-21: Given the Vietnamese language is selected, when either new page renders, then its
  labels come from `locales/vi`.
  - Evidence: `pnpm --dir tests/e2e test` -> 30 passed. Playwright `the inventory page as an admin › shows Vietnamese labels after switching the language` ("Kho hàng", "Sắp hết hàng") and `the settings page as an admin › the rule is shown in Vietnamese when Vietnamese is selected` ("Ngưỡng đặt hàng lại", "Lưu").
- [x] AC-22: Given the change, when `pnpm --dir src/UI/mango-ui lint` and `build` run, then both
  pass and the build reports no chunk over 500 kB.
  - Evidence: `pnpm --dir src/UI/mango-ui lint` -> exit 0. `pnpm --dir src/UI/mango-ui build` -> exit 0, largest chunk `index-*.js` 295.19 kB (after the review fixes), no chunk-size warning.
- [x] AC-23: Given the change, when `pnpm --dir src/UI/mango-ui build` runs, then the three admin
  pages are emitted as separate chunks and the main `index-*.js` chunk is smaller than the
  494.12 kB baseline.
  - Evidence: `pnpm --dir src/UI/mango-ui build` -> `AdminProductsPage-*.js` 8.33 kB, `AdminInventoryPage-*.js` 3.01 kB, `AdminSettingsPage-*.js` 3.35 kB; main `index-*.js` 295.19 kB, below the 494.11 kB baseline.

- [x] AC-24: Given an anonymous caller or a customer, when they call `GET` or `PUT /api/settings`
  through the gateway, then they get 401 or 403 respectively; an admin's token is accepted.
  - Evidence: `pnpm --dir tests/e2e test` against this branch's AppHost, 2026-12-05 -> 34 passed. Playwright `GET /api/settings rejects an anonymous caller with 401`, `GET /api/settings forbids a customer with 403`, `PUT /api/settings rejects an anonymous caller with 401`, `PUT /api/settings forbids a customer with 403`; all four failed against the unprotected stack (200) before the fix. `dotnet test tests/Services/Mango.Orchestrators.Tests/Mango.Orchestrators.Tests.csproj --filter AdminPolicyTests` -> Passed: 6 (the shared `Admin` policy in `Mango.Infrastructure`, which `Products.API` registers). xUnit `AddAdminPolicy_When_AdminWithMangoScope_Then_Allows`, `AddAdminPolicy_When_ScopeSentAsSeparateClaims_Then_Allows`, `AddAdminPolicy_When_CustomerRole_Then_Denies`, `AddAdminPolicy_When_AdminWithoutMangoScope_Then_Denies`, `AddAdminPolicy_When_Anonymous_Then_Denies`.

## Non-functional
- [x] Performance: `GET /api/products/stock-levels` issues two queries (setting, products) and
  returns the 34-product catalogue unpaged.
  - Evidence: throwaway Postgres + `Products.API` + `Mango.Gateway` run locally on 2026-12-04: the API's EF log for one `curl $GATEWAY/api/products/stock-levels` shows exactly two commands, `SELECT s.value FROM settings` and `SELECT ... p.available_stock < @threshold AS "IsLowStock" FROM products`; 34 products returned unpaged.
- [x] Security: the `settings` table is not in the Debezium table include list; `PUT /api/settings`
  is no less protected than the existing `PUT /api/products`.
  - Evidence: `grep -n "table.include.list" src/Mango.AppHost/init-configs/products/application.properties` -> `public.products,public.catalog_types,public.debezium_signal` (no `settings`). `/api/settings` now requires an admin token, which is stronger than `PUT /api/products`; see AC-24.
- [x] Accessibility: the low-stock state is conveyed by icon, text and position, not colour alone;
  both themes keep the label text at WCAG AA contrast.
  - Evidence: `pnpm --dir tests/e2e test` -> 30 passed. Playwright `marks every low product with a warning icon and the text "Low stock", and only those` checks the visible text, the `aria-hidden` icon and the `aria-hidden` bar track. Contrast from `src/UI/mango-ui/src/index.css` (`--text-main` on `--card-bg`): 8.69:1 dark, 6.57:1 light, above the 4.5:1 AA minimum. The threshold line is at least 4.04:1 on bar, track and card in both themes (commit `849053b`).

## Out of scope (reminder)
- Per-product thresholds, settings creation or deletion in the UI, alerts or reorder workflows,
  stock history, authentication on `Products.API`, chart filtering or paging.
