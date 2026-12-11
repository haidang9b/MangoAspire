---
id: REFACTOR-CDC-002
kind: refactor
status: not_started
priority: low
createdUtc: 2026-12-11T00:00:00Z
updatedUtc: 2026-12-11T00:00:00Z
completedUtc: null
tags: [cdc, debezium, migrations, postgres, contract]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# REFACTOR-CDC-002 — Contract the schema and settings left behind by Debezium

## Plan
*Approved by the user before Step 2 starts.*

### Motivation
REFACTOR-CDC-001 only expanded the schema so older branches sharing the dev Postgres volume kept working
(`specs/data-sync-events/design.md` §9). Once that branch is merged and no older branch needs Debezium, the
leftovers can go.

### Before / after
- Before: obsolete `[Obsolete]` mappings stay (`debezium_signal`, the consumers' `SourceLsn`/`SourceTimestamp`
  columns, `cdc_stream_offsets`), Products.API runs a start-up slot/publication cleanup, and the AppHost
  passes `wal_level=logical`.
- After: those tables, columns, mappings, the cleanup service and the setting are gone.

### Risk and rollback
Dropping columns breaks any older branch still running on the shared volume; confirm none remain first.
Removing `wal_level=logical` stops PostgreSQL from starting on a volume that still holds a logical slot, so
check that `pg_replication_slots` is empty everywhere before removing it. Roll back by reverting the commit;
dropped data is only the unused CDC watermarks.

### Steps
1. Drop `debezium_signal`, the consumers' LSN and timestamp columns and `cdc_stream_offsets`, with their `[Obsolete]` mappings.
2. Remove the Products.API start-up cleanup step (`DebeziumCleanupService`).
3. Remove `wal_level=logical` from the AppHost, after checking `pg_replication_slots` is empty.
4. Decide whether to drop the roles the init script created (`debezium_user`, and `replication_group` granted to `postgres`).

### Verification
`dotnet build`, `dotnet test`, a full AppHost start on an upgraded volume and on a fresh one, the e2e suite.

## Steps
- [ ] **Step 1 — Scope and plan**
  - [ ] Define motivation and the before/after shape
  - [ ] Identify risk and rollback strategy
  - [ ] Write the plan above
  - [ ] Plan approved by the user
- [ ] **Step 2 — Execute**
  - [ ] Contract the schema: drop `debezium_signal`, the LSN/timestamp columns and `cdc_stream_offsets` with their `[Obsolete]` mappings
  - [ ] Remove the start-up slot and publication cleanup
  - [ ] Remove `wal_level=logical` after checking `pg_replication_slots` is empty
  - [ ] Decide on dropping `debezium_user` and `replication_group`
- [ ] **Step 3 — Verification**
  - [ ] Build/tests green with behavior unchanged
  - [ ] Zero compiler warnings (fix-warnings)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` (`docs/DATA_SYNC.md`, `docs/infrastructure/database-schema.md`), if the refactor changes documented structure
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch:
- Commits:
- PRs:
- Files:
- Docs: `specs/data-sync-events/design.md` §9
- Memory: `.agent/memory/domains/data-sync.md`

## Decisions
## Gotchas
## Open Questions
## Blockers
*One `### blk-N — <one-line summary> (severity: low|medium|high, opened: YYYY-MM-DD, resolved: YYYY-MM-DD|open)` heading per blocker.*

## Session Log
*Append-only, newest last. One `### YYYY-MM-DD` heading per working session.*
