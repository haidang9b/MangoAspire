# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

## Settings storage and API

- [ ] AC-1: Given a freshly migrated products database, when `GET /api/settings` is called, then it
  returns `inventory.reorder_threshold` with value `10` and type `Integer`.
- [ ] AC-2: Given settings exist, when `GetSettings` runs, then every setting is returned with its
  key, value and type name, ordered by key.
- [ ] AC-3: Given an `Integer` setting, when `UpdateSetting` receives `" 007 "`, then it stores and
  returns `"7"`.
- [ ] AC-4: Given an `Integer` setting, when `UpdateSetting` receives `"abc"` or `"1.5"`, then it
  throws `DataVerificationException` and the stored value is unchanged.
- [ ] AC-5: Given a `Decimal` setting, when `UpdateSetting` receives `"2.50"`, then it is accepted
  and stored in invariant form; `"two"` is rejected with `DataVerificationException`.
- [ ] AC-6: Given a `Boolean` setting, when `UpdateSetting` receives `"TRUE"`, then it stores
  `"true"`; `"yes"` is rejected with `DataVerificationException`.
- [ ] AC-7: Given a `Char` setting, when `UpdateSetting` receives `"x"`, then it is stored; `""` or
  `"xy"` is rejected with `DataVerificationException`.
- [ ] AC-8: Given a `Text` setting, when `UpdateSetting` receives any string up to 500 characters,
  then it is stored as given.
- [ ] AC-9: Given no setting with the key, when `UpdateSetting` runs, then it throws
  `DataVerificationException`.
- [ ] AC-10: Given `inventory.reorder_threshold`, when `UpdateSetting` receives `"-1"`, then it
  throws `DataVerificationException`; `"0"` is accepted.
- [ ] AC-11: Given an `UpdateSetting.Command` with an empty key, a key over 100 characters, a null
  value or a value over 500 characters, when validated, then the validator reports an error.

## Stock levels

- [ ] AC-12: Given products and a threshold of 10, when `GetStockLevels` runs, then every product is
  returned with `IsLowStock` true exactly when stock is below 10 (stock 9 is low, 10 is not), along
  with `ReorderThreshold` = 10.
- [ ] AC-13: Given products, when `GetStockLevels` runs, then they are sorted by stock ascending,
  then by name.
- [ ] AC-14: Given the threshold setting is missing or unparsable, when `GetStockLevels` runs, then
  it uses 10.
- [ ] AC-15: Given the gateway is running, when the SPA calls `/api/settings` and
  `/api/products/stock-levels`, then both reach `Products.API`.

## SPA

- [ ] AC-16: Given an admin, when they open `/admin/inventory`, then they see one bar per product,
  a "Reorder at N" threshold line and a summary sentence with the count below the threshold.
- [ ] AC-17: Given a product below the threshold, when the chart renders, then its row shows a
  warning icon and the text "Low stock", and the row's accessible text includes "Low stock".
- [ ] AC-18: Given an admin on `/admin/settings`, when they change the reorder threshold and save,
  then "Saved" is shown and `/admin/inventory` reflects the new threshold on its next load.
- [ ] AC-19: Given an invalid value, when an admin saves it on `/admin/settings`, then a message
  for that setting's key-specific rule or its type is shown inline in the selected language, and
  nothing is saved.
- [ ] AC-20: Given a non-admin user, when they visit `/admin/inventory` or `/admin/settings`, then
  `AdminRoute` keeps them out and the navbar shows neither link.
- [ ] AC-21: Given the Vietnamese language is selected, when either new page renders, then its
  labels come from `locales/vi`.
- [ ] AC-22: Given the change, when `pnpm --dir src/UI/mango-ui lint` and `build` run, then both
  pass and the build reports no chunk over 500 kB.
- [ ] AC-23: Given the change, when `pnpm --dir src/UI/mango-ui build` runs, then the three admin
  pages are emitted as separate chunks and the main `index-*.js` chunk is smaller than the
  494.12 kB baseline.

## Non-functional
- [ ] Performance: `GET /api/products/stock-levels` issues two queries (setting, products) and
  returns the 34-product catalogue unpaged.
- [ ] Security: the `settings` table is not in the Debezium table include list; `PUT /api/settings`
  is no less protected than the existing `PUT /api/products`.
- [ ] Accessibility: the low-stock state is conveyed by icon, text and position, not colour alone;
  both themes keep the label text at WCAG AA contrast.

## Out of scope (reminder)
- Per-product thresholds, settings creation or deletion in the UI, alerts or reorder workflows,
  stock history, authentication on `Products.API`, chart filtering or paging.
