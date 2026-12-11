---
id: CHAT-SWITCH-001
kind: feature
status: in_progress
priority: normal
createdUtc: 2026-12-10T22:00:00Z
updatedUtc: 2026-12-10T22:30:00Z
completedUtc: null
tags: [chat-agent, settings, data-sync, mango-ui, mango-web, ai-cost]
---

<!--
kind: feature | bug | chore | security | refactor | spike
status: not_started | in_progress | awaiting_approval | blocked | completed | abandoned
State lives in this file only. A step is done only when every task under it is checked or
struck through as skipped. Do not maintain progress anywhere else.
-->

# CHAT-SWITCH-001 — Settings switch to turn chat with the assistant on or off

## Plan
*Approved by the user before Step 2 starts.*

### Requirement
Spec: `specs/chat-switch/` — problem, design, acceptance criteria and test plan live there.

Owner's request (2026-12-10): "i want to have a feature flag on setting, to turn on/off chat with
agent", "because maybe limit the ai call". Approach A picked ("4. A"): Products.API owns the setting,
ChatAgent.App reads a copy synced by REFACTOR-CDC-001's framework.

### Backend
- **Products.API:** seed `chat.enabled` (Boolean, `true`); `Setting : ISyncSource<SettingData>`;
  migration `AddChatEnabledSetting`. `UpdateSetting` unchanged.
- **Contract:** `SettingData(Key, Value, ValueType)` in `Mango.Events/Settings/`.
- **ChatAgent.App:** `StoreSetting` replica + `StoreSettingSyncMapper` + `AddSync(...)`; migration
  `AddStoreSettings`; `IChatAvailability`; endpoint filter on `POST /api/chat` (503,
  `code: chat_disabled`); `GET /api/chat/status` (`ApiScope`); `EmbeddingBackfillService` pauses.

### Frontend
- **mango-ui:** `chatApi.fetchChatStatus`, `ChatStatus` type, `ChatPopup` hides while off/loading/
  failed and shows `chat.disabled` on a refused send; `settings.items.chat_enabled.label` EN/VI.
- **Mango.Web:** widget shows "Chat is currently turned off." on the 503.

### Touchpoints
See `specs/chat-switch/spec.md` → Design.

### Risks and open questions
- Blocked on REFACTOR-CDC-001 merging (the sync framework).
- No open questions; the owner approved the spec and its *(My call)* items.

## Steps
- [x] **Step 1 — Business analysis and technical planning**
  - [x] Write `specs/chat-switch/` (analyze-requirement)
  - [x] Context search: identify backend and frontend touchpoints
  - [x] Write the technical blueprint above
  - [x] Present clarifying questions to the user — builder check answered from the code; the
    *(My call)* items were listed to the owner for review
  - [x] Blueprint approved by the user — Dang Phan, 2026-12-10: "approve"
- [ ] **Step 2 — Implementation (full-stack)**
  - [ ] Backend slice: command/query, handler, validator, DTOs, route
  - [ ] Persistence: DbContext configuration and EF Core migration
  - [ ] Frontend: React UI and api/ client calls
  - [ ] Sync TypeScript interfaces with backend DTOs
- [ ] **Step 3 — Verification and quality**
  - [ ] Backend tests written and `dotnet test` passing
  - [ ] `pnpm lint` and `pnpm build` passing for the SPA
  - [ ] Zero compiler warnings (fix-warnings)
- [ ] **Step 4 — Documentation, memory and completion**
  - [ ] Sync `/docs` with the implementation
  - [ ] Conventional commit created
  - [ ] Promote Decisions/Gotchas below into `.agent/memory/domains/`

## Links
- Branch: `feat/CHAT-SWITCH-001-chat-switch` (spec only until REFACTOR-CDC-001 merges; then rebase on `master`)
- Commits:
- PRs:
- Files: `src/Services/Products.API` (setting, `SettingData` sync), `src/Shared/Mango.Events/Settings/`,
  `src/Services/ChatAgent.App` (`StoreSetting`, `IChatAvailability`, `ChatAvailabilityFilter`, status route,
  backfill pause), `src/UI/mango-ui` (`ChatPopup`, `api/chat.ts`), `src/UI/Mango.Web` widget,
  `tests/e2e/tests/chat-switch.spec.ts`, `tests/e2e/support/api.ts`
- Docs: `specs/chat-switch/`, `docs/CHAT_AGENT_RAG.md`, `docs/api/endpoints.md`, `docs/DATA_SYNC.md`
- Memory: `.agent/memory/domains/chat-agent.md`, `.agent/memory/domains/data-sync.md`

## Decisions
- Approach A (owner, 2026-12-10). B (ChatAgent owns the setting) splits the Settings page across
  two services; C (ask Products.API per request) puts a synchronous cross-service call on the chat path.

## Gotchas

## Open Questions

## Blockers
### blk-1 — Needs REFACTOR-CDC-001's sync framework on master (severity: medium, opened: 2026-12-10, resolved: 2026-12-11)
`ISyncSource`, `ISyncReplica`, `ISyncMapper` and `AddSync` arrive with REFACTOR-CDC-001. Resolved by merging the finished `refactor/REFACTOR-CDC-001-data-sync` into this branch (61c7598); this branch's PR follows REFACTOR-CDC-001's.

## Session Log
### 2026-12-10
- Spec written from the approved approach A; builder check answered; owner approved ("approve").
  Implementation waits for REFACTOR-CDC-001 to merge (blk-1).

### 2026-12-11
- REFACTOR-CDC-001 finished and verified; merged into this branch (61c7598). Plan written:
  `specs/chat-switch/plan.md` (7 tasks). Executing subagent-driven, as the owner asked for the
  remaining work to be completed without them.
