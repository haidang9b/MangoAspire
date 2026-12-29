---
id: REFACTOR-CDC-001
kind: refactor
status: completed
priority: normal
createdUtc: 2026-12-10T13:28:46Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-11T01:17:06Z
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
- [x] **Step 2 — Execute**
  - [x] Contracts: `SyncEvent<TData>`, `ISyncData`, `SyncSnapshotRequestedEvent`, `ProductData`, `CatalogTypeData` — `60d12b0`, `2a8e778`
  - [x] EventBus: generic routing keys, outbox round trip of closed generics, `AddSubscription` comment, remove stream support — `60d12b0`, `b7322f4`, `dd2beab`
  - [x] Framework (Mango.Infrastructure/Sync): `ISyncSource`, interceptor, soft-delete filter, snapshot publisher and request handler, `ISyncReplica`, `ISyncMapper`, generic handler, `AddSync`, start-up request; test-only entity tests — `f1a2a6d`, `b7322f4`, `7878213`
  - [x] Products.API: implement `ISyncSource` on `Product` and `CatalogType`, `ReleaseProductStock` explicit helper, snapshot route, migration `AddDataSync` (revision, is_deleted, sync_epoch; drops nothing) and start-up `DebeziumCleanupService` for the slot and publications — `49b4917`, `a0dc1b7`, `d145173`
  - [x] ShoppingCart.API: replica, mapper, `AddSync`, migration, remove CDC code — `4f85a96`
  - [x] ChatAgent.App: replicas, mappers (vector indexing), `VectorIndexer` no-op, `AddSync`, migration, remove CDC code — `0b36d2d`
  - [x] AppHost and Docker Compose: remove Debezium, `cdc-topology`, configs, init script (keep `wal_level=logical`) — `dd2beab`
  - [x] Expand-only migrations (`[Obsolete]` mappings kept); idempotent slot/publication cleanup on every Products.API start; source epoch — `49b4917`, `a0dc1b7`, `4f85a96`, `0b36d2d`
  - [x] Create follow-up ticket REFACTOR-CDC-002 (contract step) — `cbb4c2e`
- [x] **Step 3 — Verification**
  - [x] Build/tests green with behavior unchanged — `dotnet test MangoAspire.sln` 1125 passed, 0 failed (ff3c1fe)
  - [x] Zero new compiler warnings (fix-warnings) — 154 warnings, 0 new vs the 5feab83 baseline; `dotnet format --verify-no-changes` clean on the branch's changed files
  - [x] Code review, findings fixed — a task review per task, one whole-branch review ("with fixes", no Critical), fix wave `e62cc8e`..`ff3c1fe`, scoped re-review clean
  - [x] e2e (lead, serial) and manual checks from the test plan; ACs ticked with evidence — Duende 113 + 7, OpenIddict 114, master on the expanded schema 109; manual AC-3/7/11/15/18 in `specs/data-sync-events/acceptance-criteria.md`
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs`: replace `docs/CDC.md` with `docs/DATA_SYNC.md`, update the docs listed in design.md §11 — `cbb4c2e`, `75f5edb`
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` — `.agent/memory/domains/data-sync.md`

## Links
- Branch: `refactor/REFACTOR-CDC-001-data-sync`
- Commits: `a7a50d3` (spec), `d5a0599` (plan), `60d12b0` `2a8e778` (contracts), `f1a2a6d` (source side), `b7322f4` (snapshots), `7878213` (consumer side), `49b4917` (Products source), `a0dc1b7` `d145173` (snapshot route, cleanup), `4f85a96` (cart), `0b36d2d` (chat), `dd2beab` (removals), `cbb4c2e` (docs), `e62cc8e` `75f5edb` `ff3c1fe` (final fix wave), `8be646d` (e2e assertion)
- PRs: #84 (squash merge `9d110fc`)
- Files:
- Docs: `specs/data-sync-events/` (spec.md, design.md, acceptance-criteria.md, test-plan.md)
- Memory: `.agent/memory/domains/data-sync.md`
- Follow-up: `.agent/tickets/REFACTOR-CDC-002/ticket.md`

## Decisions
- 2026-12-10 — Replace Debezium with integration events: owner. Debezium's only purpose here is syncing data.
- 2026-12-10 — Approach A (ordinary queue subscriptions, no stream): owner, from options A/B/C in spec.md → Approaches.
- 2026-12-10 — Missed deletes are repaired by soft-deleting products in Products.API, so snapshots carry tombstones: owner (OQ-1, B).
- 2026-12-10 — A generic sync framework that publishes automatically on save (framework approach A), so a new synced object needs no new events or handlers: owner.
- Designer calls (overrulable): design.md §13.
- 2026-12-11 — Built subagent-driven (owner: "with your recommend"); the controller's rulings (R1 registry = EF model, R2 five-parameter `AddSync`, R3 `[Obsolete]` without new warnings, R4 `RequestedBy` = application name, R5 route-test format, and per-task rulings) are listed in the PR body.
- 2026-12-11 — The generic handler sets `IsDeleted` before the mapper (and again after it), so a mapper can tell a tombstone; design.md notes the change.
- 2026-12-11 — AC-8's "404": the old route answers 405 like any unknown POST path under `/api/products`; the e2e asserts it answers like an unknown path.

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
- Deferred minors from the reviews (none load-bearing): open-generic routing-key tests; `Stamp` from the original revision; `Mango.Infrastructure` → `EventBus.RabbitMQ` dependency; design.md §3 "named filter" wording.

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

### 2026-12-11
- Built Tasks 1–9 subagent-driven with a task review each (fix rounds: Task 1 constraint, Task 6 cleanup
  logging); master merged twice (#81, #83, then #82, #80). Whole-branch review: with fixes, no
  Critical; one fix wave, re-review clean.
- Lead verification: full test 1125 passed; warnings 0 new; format and `-Check` clean; e2e Duende
  113 (+ product-sync 7) and OpenIddict 114; master's suite 109 on the expanded schema; manual checks
  (broker restart, missed delete, epoch change, slot cleanup after a master run). All ACs ticked.
  Status awaiting_approval for the PR.

### 2026-12-29
- #84 merged on 2026-12-11 as `9d110fc`. Every AC is ticked. Ticket completed, spec shipped. The contract step is REFACTOR-CDC-002.
