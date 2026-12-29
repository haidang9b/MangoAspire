---
id: CHAT-SWITCH-001
kind: feature
status: completed
priority: normal
createdUtc: 2026-12-10T22:00:00Z
updatedUtc: 2026-12-29T13:11:41Z
completedUtc: 2026-12-11T02:28:10Z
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
- [x] **Step 2 — Implementation (full-stack)**
  - [x] Backend slice: command/query, handler, validator, DTOs, route — `GET /api/chat/status`, `ChatAvailabilityFilter` (`ec59733`, `b5955ef`); `UpdateSetting` concurrency guard (`8ac59dc`)
  - [x] Persistence: DbContext configuration and EF Core migration — `AddChatEnabledSetting`, `AddSettingRowVersion` (Products), `AddStoreSettings` (ChatAgent) (`b81fb27`, `07970d0`, `8ac59dc`)
  - [x] Frontend: React UI and api/ client calls — `ChatPopup`, `api/chat.ts` (`0801e9c`, `d819468`, `a35944c`); Mango.Web widget (`045748b`)
  - [x] Sync TypeScript interfaces with backend DTOs — `ChatStatus { enabled }` matches `ChatStatusDto`
- [x] **Step 3 — Verification and quality**
  - [x] Backend tests written and `dotnet test` passing — 1143 passed, 0 failed (dd815a7)
  - [x] `pnpm lint` and `pnpm build` passing for the SPA
  - [x] Zero compiler warnings (fix-warnings) — 154, the baseline; `dotnet format --verify-no-changes` clean on changed files
- [x] **Step 4 — Documentation, memory and completion**
  - [x] Sync `/docs` with the implementation — `docs/CHAT_AGENT_RAG.md`, `docs/api/endpoints.md`, `docs/DATA_SYNC.md` (`1035488`, `73abf5e`)
  - [x] Conventional commit created
  - [x] Promote Decisions/Gotchas below into `.agent/memory/domains/` — `.agent/memory/domains/chat-agent.md`

## Links
- Branch: `feat/CHAT-SWITCH-001-chat-switch` (REFACTOR-CDC-001 merged in, then master after #84)
- Commits: `a1166c6` `72eacd2` (spec), `ce4bb3e` (plan), `b81fb27` (settings source), `07970d0` (replica, availability), `ec59733` `b5955ef` (enforcement), `0801e9c` `d819468` (mango-ui), `045748b` (Mango.Web), `1035488` (docs, e2e), `8ac59dc` `624563a` `73abf5e` `a35944c` (final fix wave), `dd815a7` (low-stock e2e scope)
- PRs: #86 (squash merge `caa5235`)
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
- Built Tasks 1–6 subagent-driven with a task review each (fix rounds: Task 3 xUnit1031 warning,
  Task 4 keeping the "turned off" message visible per AC-10). Whole-branch review: with fixes (SPA
  status refresh, `Setting` concurrency token, BOM); one fix wave, re-review clean.
- Lead verification: full test 1143 passed; warnings at baseline; format and `-Check` clean; e2e
  Duende 115 + re-run 28 (4 low-stock selector fixes) and OpenIddict 119; manual AC-2 (~0.4 s sync),
  AC-3, AC-11, AC-12. All ACs ticked. Status awaiting_approval.

### 2026-12-29
- #86 merged on 2026-12-11 as `caa5235`. Every AC is ticked. Ticket completed, spec shipped.
