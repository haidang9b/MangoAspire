---
id: REFACTOR-CDC-001
kind: refactor
status: in_progress
priority: normal
createdUtc: 2026-12-10T13:28:46Z
updatedUtc: 2026-12-10T14:25:31Z
completedUtc: null
tags: [cdc, debezium, eventbus, outbox, products, shoppingcart, chatagent, apphost]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REFACTOR-CDC-001 — Replace Debezium CDC with a generic data-sync framework

## Plan
*Approved by the user before Step 2 starts.*

### Motivation
Debezium only keeps ShoppingCart.API's and ChatAgent.App's copies of the catalog in sync (owner,
2026-12-10). The outbox (REL-OUTBOX-001) now gives the same guarantee inside the app, while Debezium
couples consumers to Products' column names and costs two containers, logical replication and a
replication slot. The owner also wants syncing a new object to need no new events or handlers.
Full reasoning: `specs/data-sync-events/spec.md` → Problem.

### Before / after
- Before: Debezium reads productdb's write-ahead log → `mango.cdc.stream` → consumers read from
  stored offsets, ordered by LSN.
- After: a generic sync framework in the shared projects. Source entities implement
  `ISyncSource<TData>`; an EF interceptor bumps the revision, soft-deletes and enqueues
  `SyncEvent<TData>` in the same save → `catalog.events` → consumers' ordinary queues, applied by a
  generic handler with a mapper per object, ordered by revision. Consumers request a snapshot on every
  start; admins can republish. Products and catalog types are the first users.
- Detail: `specs/data-sync-events/design.md`.

### Risk and rollback
Risks are listed in design.md §12. Migrations only expand the schema (design.md §9), so reverting the
branch leaves a database that `master` still runs on. Not undone by a revert: products soft-deleted
while this branch ran look live to older code, and the slot/publications dropped at start-up are
recreated by an older branch's Debezium on its next run (its copies may need a snapshot). The contract
step is the follow-up REFACTOR-CDC-002.

### Steps
In design.md §14's order: contracts and event-bus changes → the framework with its test-only
entity → Products.API → consumers → removals → docs and memory.

### Verification
`dotnet build`, `dotnet test`, `dotnet format --verify-no-changes`, `sync-agent-harness.ps1 -Check`;
then code review; then the lead's serial e2e run (new `product-sync.spec.ts` plus the full suite) and
the manual checks in `specs/data-sync-events/test-plan.md`.

## Steps
- [x] **Step 1 — Scope and plan**
  - [x] Define motivation and the before/after shape — spec.md, design.md
  - [x] Identify risk and rollback strategy — design.md §12, Plan above
  - [x] Write the plan above
  - [x] Write `specs/data-sync-events/` (spec, design, acceptance criteria AC-1 to AC-19, test plan) — admin route changes, so a spec was written
  - [x] Plan and spec approved by the user — Dang Phan (repo owner), 2026-12-10, lead session: "approve" after the second builder check
- [ ] **Step 2 — Execute**
  - [ ] Contracts: `SyncEvent<TData>`, `ISyncData`, `SyncSnapshotRequestedEvent`, `ProductData`, `CatalogTypeData`
  - [ ] EventBus: generic routing keys, outbox round trip of closed generics, `AddSubscription` comment, remove stream support
  - [ ] Framework (Mango.Infrastructure/Sync): `ISyncSource`, interceptor, soft-delete filter, snapshot publisher and request handler, `ISyncReplica`, `ISyncMapper`, generic handler, `AddSync`, start-up request; test-only entity tests
  - [ ] Products.API: implement `ISyncSource` on `Product` and `CatalogType`, `ReleaseProductStock` explicit helper, snapshot route, migration (revision, is_deleted, signal table, publications, slot)
  - [ ] ShoppingCart.API: replica, mapper, `AddSync`, migration, remove CDC code
  - [ ] ChatAgent.App: replicas, mappers (vector indexing), `VectorIndexer` no-op, `AddSync`, migration, remove CDC code
  - [ ] AppHost and Docker Compose: remove Debezium, `cdc-topology`, configs, init script (keep `wal_level=logical`)
  - [ ] Expand-only migrations (`[Obsolete]` mappings kept); idempotent slot/publication cleanup on every Products.API start; source epoch
  - [ ] Create follow-up ticket REFACTOR-CDC-002 (contract step)
- [ ] **Step 3 — Verification**
  - [ ] Build/tests green with behavior unchanged
  - [ ] Zero new compiler warnings (fix-warnings)
  - [ ] Code review, findings fixed
  - [ ] e2e (lead, serial) and manual checks from the test plan; ACs ticked with evidence
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs`: replace `docs/CDC.md` with `docs/DATA_SYNC.md`, update the docs listed in design.md §11
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `refactor/REFACTOR-CDC-001-data-sync`
- Commits:
- PRs:
- Files:
- Docs: `specs/data-sync-events/` (spec.md, design.md, acceptance-criteria.md, test-plan.md)
- Memory:

## Decisions
- 2026-12-10 — Replace Debezium with integration events: owner. Debezium's only purpose here is syncing data.
- 2026-12-10 — Approach A (ordinary queue subscriptions, no stream): owner, from options A/B/C in spec.md → Approaches.
- 2026-12-10 — Missed deletes are repaired by soft-deleting products in Products.API, so snapshots carry tombstones: owner (OQ-1, B).
- 2026-12-10 — A generic sync framework that publishes automatically on save (framework approach A), so a new synced object needs no new events or handlers: owner.
- Designer calls (overrulable): design.md §13.

## Gotchas
- Postgres refuses to start with a logical replication slot and `wal_level` below `logical`, so the
  slot is dropped here and `wal_level=logical` is removed in a follow-up (design.md §7, §8).
- The old `debezium` container is persistent and outlives its removal from the AppHost; remove it
  before the first run, or its connector recreates the slot and publication.
- Event exchanges are not durable: a broker restart drops bindings, so consumers request a snapshot
  on every start (design.md §4).

## Open Questions
- [x] OQ-1 (missed deletes): decided B, soft delete in Products.API — owner, 2026-12-10. `specs/data-sync-events/open-questions.md`.

## Follow-ups
- TEST-INT-001: `ReleaseProductStock` has no unit test (EF InMemory cannot run `ExecuteUpdateAsync`).
  Cover its sync path against Postgres: the `revision + 1` in the update, one `SyncEvent<ProductData>`
  per released product with the read-back stock, and a soft-deleted product updating no row and
  publishing nothing.
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*

### 2026-12-10
- Brainstormed with the owner: Debezium is for data sync only; chose approach A. Wrote the spec;
  builder check found the upgrade order, broker-restart and missed-delete gaps (fixed; OQ-1 = B). The
  owner then asked for a generic framework (approach A); spec renamed to `specs/data-sync-events/`.
- Second builder check: shared dev volumes (expand-only migrations, start-up slot cleanup), source
  epoch, snapshot request on every consuming start, one-source limitation, failed-save discard. The
  owner approved the spec ("approve"); status approved, ticket in progress.
