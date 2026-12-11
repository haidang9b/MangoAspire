# Chat on/off switch (CHAT-SWITCH-001) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An admin switch on the Settings page that stops every AI call in ChatAgent.App and hides the
chat bubble.

**Architecture:** Products.API seeds a Boolean setting `chat.enabled`, and `Setting` becomes a sync
source (REFACTOR-CDC-001's framework). ChatAgent.App keeps a `store_settings` replica, reads it through
`IChatAvailability`, refuses `POST /api/chat` with a 503 `chat_disabled` problem, pauses
`EmbeddingBackfillService`, and serves `GET /api/chat/status`. mango-ui hides the bubble from that
status; Mango.Web shows a message on the 503.

**Tech Stack:** .NET 11, EF Core 10 on Npgsql (snake-case naming), the sync framework in
`src/Shared/Mango.Infrastructure/Sync/`, minimal APIs, React 19 + TypeScript strict (pnpm), Razor +
jQuery (Mango.Web), xUnit + Moq + Shouldly with EF InMemory, Playwright.

**Spec:** `specs/chat-switch/spec.md` (Design section is binding), `acceptance-criteria.md` (AC-1…AC-12),
`test-plan.md`. Framework guide: `docs/DATA_SYNC.md`.

## Global Constraints

- Vertical Slice; `DbContext` in handlers; no repository layer; no cross-slice calls; every command has
  a validator (no new command here). No new packages. pnpm only; TypeScript strict, no `any`.
- Add no new compiler warnings (only CS1998/CS4014 fail the build). Migrations add only.
- Tests: xUnit + Moq + Shouldly, `Method_When_Condition_Then_Result`, EF InMemory only.
- **Names fixed by the spec:** setting key `chat.enabled` (Boolean, seeded `"true"`),
  `SettingKeys.ChatEnabled`; `SettingData(string Key, string Value, string ValueType) : ISyncData` in
  `src/Shared/Mango.Events/Settings/` with `SyncKey => Key`; `StoreSetting : ISyncReplica<string>`, table
  `store_settings`; `StoreSettingSyncMapper`; `IChatAvailability.IsEnabledAsync(CancellationToken)`;
  `GET /api/chat/status` (`ApiScope`, no rate limit) → `ResultModel<ChatStatusDto>` `{ enabled }`;
  `POST /api/chat` refused with **503** ProblemDetails, `title: "Chat is turned off"`, extension
  `code: "chat_disabled"`; migrations `AddChatEnabledSetting` (Products) and `AddStoreSettings`
  (ChatAgent); SPA cache key `CHAT_STATUS`, ttl 60 s; i18n `chat.disabled` (EN "Chat is currently turned
  off", VI "Trò chuyện hiện đang tắt") and `settings.items.chat_enabled.label` (EN "Chat with the
  assistant", VI "Trò chuyện với trợ lý"); Mango.Web message "Chat is currently turned off.".
- Availability rule: replica value parsed case-insensitively as a Boolean; `false` → off; a missing,
  tombstoned or unparsable row → **on**. No cache.
- `AddSync` has five type parameters `<TData, TReplica, TKey, TMapper, TDbContext>`; replica keys are
  `ValueGeneratedNever()`; the sync handler sets the replica's `Id` and `IsDeleted` itself.
- EF may scaffold empty `UpdateData` operations for `HasData`-seeded sync entities (invalid SQL):
  delete them by hand and say so in a comment.
- Commits: Conventional Commits ending with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
  Never start the AppHost or run e2e tests (the lead does, one branch at a time). Never open a PR.

## Review Focus

1. **A generic 503 that is not ours** (the gateway answers 503 when ChatAgent.App is down) must not
   show "Chat is currently turned off": only `code === "chat_disabled"` does. (Task 4: the
   `ChatDisabledError` check; Task 5: the controller check; lead e2e asserts the code.)
2. **An unparsable or oddly cased value** (`"True"`, `"maybe"`) must not turn chat off by accident.
   (Task 2: `IsEnabledAsync_When_ValueIsUppercaseFalse_Then_False`, `IsEnabledAsync_When_ValueUnparsable_Then_True`.)
3. **A tombstoned `chat.enabled` row** counts as missing → on. (Task 2:
   `IsEnabledAsync_When_RowTombstoned_Then_True`.)
4. **Backfill staying off for many passes** logs "paused" once per transition, not every interval.
   (Task 3: `RunPassAsync_When_StaysDisabled_Then_LogsPausedOnce`.)
5. **Settings snapshot after a fresh ChatAgent database** brings `chat.enabled` with the products.
   (Task 2: the `AddIntegrationEvents` test asserts the requester's data types include `SettingData`.)

---

### Task 1: Settings as a sync source (Products.API + contract)

**Files:**
- Create: `src/Shared/Mango.Events/Settings/SettingData.cs`
- Modify: `src/Services/Products.API/Entities/Setting.cs` (`: ISyncSource<SettingData>`, `Revision`, `IsDeleted`, `ToSyncData()`),
  `Entities/SettingKeys.cs` (`ChatEnabled = "chat.enabled"`),
  `Data/EntityTypeConfigurations/SettingConfiguration.cs` (second `HasData` row; replace the Debezium remark: settings are synced, ChatAgent.App consumes them)
- Create: migration `AddChatEnabledSetting` (`dotnet ef migrations add AddChatEnabledSetting`, run from `src/Services/Products.API`)
- Test: `tests/Services/Products.API.Tests/Features/Settings/SettingSyncTests.cs` (new)

**Interfaces:**
- Produces: `SettingData(string Key, string Value, string ValueType)`; `Setting.ToSyncData()` → `new SettingData(Key, Value, ValueType.ToString())`; routing key `SyncEvent.SettingData` on `catalog.events`. No wiring change: `AddSyncSource<ProductDbContext>` already discovers every `ISyncSource<>` entity.

- [ ] **Step 1: Failing tests** (InMemory with `SyncInterceptor` + `OutboxInterceptor` and `SyncEpochCache.EnsureAsync`, the way `ProductSyncTests` builds its context):
  - `UpdateSetting_When_ChatEnabledSetFalse_Then_SyncEventCarriesFalse` — run the real `UpdateSetting` handler with `chat.enabled` → `"false"`; one outbox row deserializes to `SyncEvent<SettingData>` with `Data.Key == "chat.enabled"`, `Data.Value == "false"`, `Data.ValueType == "Boolean"`, `Revision == 1` (seed rows start at 0).
  - `Seed_When_ModelBuilt_Then_ChatEnabledIsTrue` — the model's seed data for `Setting` contains `Key "chat.enabled"`, `Value "true"`, `ValueType Boolean`.
  - `GetSettings_When_Seeded_Then_ListsChatEnabled`.
- [ ] **Step 2: Run them; expect compile errors / FAIL.** `dotnet test tests/Services/Products.API.Tests --filter "FullyQualifiedName~SettingSync"`
- [ ] **Step 3: Implement**, generate the migration (adds `revision`, `is_deleted` on `settings`, inserts the seed row; remove any empty `UpdateData`), confirm `dotnet ef migrations has-pending-model-changes` reports none.
- [ ] **Step 4: Run all `tests/Services/Products.API.Tests`.** Expected: PASS (existing settings tests unchanged).
- [ ] **Step 5: Commit** `feat(products): sync store settings and seed chat.enabled (CHAT-SWITCH-001)`

### Task 2: ChatAgent replica and availability

**Files:**
- Create: `src/Services/ChatAgent.App/Data/Entities/StoreSetting.cs`, `Data/EntityTypeConfigurations/StoreSettingConfiguration.cs`,
  `IntegrationHandlers/StoreSettingSyncMapper.cs`, `Services/Interfaces/IChatAvailability.cs`, `Services/ChatAvailability.cs`
- Modify: `Data/ChatAgentDbContext.cs` (DbSet), `Extensions/IntegrationEventsExtensions.cs` (third `AddSync`), `Extensions/IServiceCollectionExtensions.cs` (`IChatAvailability` scoped)
- Create: migration `AddStoreSettings` (run `dotnet ef` from `src/Services/ChatAgent.App`)
- Test: `tests/Services/ChatAgent.App.Tests/IntegrationHandlers/StoreSettingSyncMapperTests.cs`, `Services/ChatAvailabilityTests.cs`, update `Extensions/IntegrationEventsExtensionsTests.cs`

**Interfaces:**
- Consumes: Task 1's `SettingData`.
- Produces: `StoreSetting { string Id; string Value; string ValueType; Guid? SourceEpoch; long? SourceRevision; bool IsDeleted; }` (columns `id` max 100, `value` max 500, `value_type` max 20; `Id` `ValueGeneratedNever()`; query filter `!IsDeleted`); `.AddSync<SettingData, StoreSetting, string, StoreSettingSyncMapper, ChatAgentDbContext>("catalog.events")`; `IChatAvailability.IsEnabledAsync(CancellationToken) : Task<bool>` reading `StoreSettings` with `AsNoTracking()` by `Id == "chat.enabled"` (the filter hides tombstones, so a tombstone reads as missing).

- [ ] **Step 1: Failing tests:**
  - `ApplyAsync_When_SettingArrives_Then_ReplicaHoldsValueAndType` (through the real `SyncEventHandler`, like the product mapper tests);
  - `IsEnabledAsync_When_RowMissing_Then_True`, `IsEnabledAsync_When_False_Then_False`, `IsEnabledAsync_When_True_Then_True`, `IsEnabledAsync_When_ValueIsUppercaseFalse_Then_False` (`"FALSE"`), `IsEnabledAsync_When_ValueUnparsable_Then_True` (`"maybe"`), `IsEnabledAsync_When_RowTombstoned_Then_True`;
  - `AddIntegrationEvents_When_Built_Then_SyncSubscriptionsRegistered` now also asserts the `SyncEvent<SettingData>` subscription and that the snapshot requester's data types are `ProductData`, `CatalogTypeData`, `SettingData`.
- [ ] **Step 2: Run; expect FAIL.** `dotnet test tests/Services/ChatAgent.App.Tests`
- [ ] **Step 3: Implement**; generate the migration (creates `store_settings` only); no pending model changes.
- [ ] **Step 4: Run all `tests/Services/ChatAgent.App.Tests`.** Expected: PASS.
- [ ] **Step 5: Commit** `feat(chat): replicate store settings and read chat availability (CHAT-SWITCH-001)`

### Task 3: ChatAgent enforcement — refuse chat, status endpoint, pause backfill

**Files:**
- Create: `src/Services/ChatAgent.App/Routes/ChatAvailabilityFilter.cs` (`IEndpointFilter`), `Dtos/ChatStatusDto.cs`
- Modify: `Routes/ChatRoute.cs` (`.AddEndpointFilter<ChatAvailabilityFilter>()` on `POST /chat`; `MapGet("/chat/status", …)` with `RequireAuthorization("ApiScope")`), `Services/EmbeddingBackfillService.cs`
- Test: `tests/Services/ChatAgent.App.Tests/Routes/ChatAvailabilityFilterTests.cs`, `Routes/ChatRouteTests.cs` (metadata), `Services/EmbeddingBackfillServiceTests.cs`

**Interfaces:**
- Consumes: Task 2's `IChatAvailability`.
- Produces: `ChatAvailabilityFilter.InvokeAsync` → when off, `Results.Problem(statusCode: 503, title: "Chat is turned off", detail: "An administrator has turned chat with the assistant off.", extensions: { ["code"] = "chat_disabled" })` without calling `next`; `ChatStatusDto { bool Enabled }`; `GET /api/chat/status` → `Results.Ok(ResultModel<ChatStatusDto>.Create(...))` (the gateway's `/api/chat/{**catch-all}` route already covers it). `EmbeddingBackfillService` gains `internal Task<int> RunPassAsync(CancellationToken)`: checks `IChatAvailability` in a new scope first; when off it logs once per on→off transition at Information `"Chat is turned off; embedding backfill paused."` (and once `"Chat is back on; embedding backfill resumed."`) and returns 0 without touching the embedding service; when on it runs the existing batch loop. `ExecuteAsync` calls it each interval.

- [ ] **Step 1: Failing tests:**
  - `InvokeAsync_When_ChatDisabled_Then_Returns503ProblemAndSkipsNext` (status 503, `code` `chat_disabled`, `next` not called — use `DefaultEndpointFilterInvocationContext` and a mocked `IChatAvailability`);
  - `InvokeAsync_When_ChatEnabled_Then_CallsNext`;
  - `MapChatRoutes_When_Mapped_Then_StatusRequiresApiScopeAndChatHasTheFilter` (endpoint metadata);
  - `GetChatStatus_When_Called_Then_ReturnsSyncedValue`;
  - `RunPassAsync_When_ChatDisabled_Then_NoEmbeddingCall` (mocked `IEmbeddingService` never called; queued rows keep `EmbeddedAt == null`);
  - `RunPassAsync_When_ReEnabled_Then_EmbedsQueuedRows`;
  - `RunPassAsync_When_StaysDisabled_Then_LogsPausedOnce` (three passes → one "paused" line).
- [ ] **Step 2: Run; expect FAIL.**
- [ ] **Step 3: Implement.** The rate limiter stays as it is (a refused send still uses a permit — spec call).
- [ ] **Step 4: Run all `tests/Services/ChatAgent.App.Tests`.** Expected: PASS.
- [ ] **Step 5: Commit** `feat(chat): refuse chat and pause embeddings while chat is off (CHAT-SWITCH-001)`

### Task 4: mango-ui — hide the bubble, refusal message, Settings label

**Files:**
- Modify: `src/UI/mango-ui/src/api/chat.ts` (`fetchChatStatus`, `ChatDisabledError`), `src/types/` (`ChatStatus`), `src/constants/cacheKeys.ts` (`CHAT_STATUS: 'chat-status'`),
  `src/components/ChatPopup/ChatPopup.tsx`, `src/locales/en/translation.json`, `src/locales/vi/translation.json`

**Interfaces:**
- Consumes: Task 3's `GET /api/chat/status` (`ResultModel<{ enabled: boolean }>`) and the 503 problem.
- Produces: `chatApi.fetchChatStatus(): Promise<ResultModel<ChatStatus>>` on the existing axios instance; `export class ChatDisabledError extends Error`, thrown by `sendMessage` when `response.status === 503` and the JSON body's `code === 'chat_disabled'` (any other non-OK response keeps today's error). `ChatPopup`: when authenticated, `useFetch<ChatStatus>(CACHE_KEYS.CHAT_STATUS, …, { ttl: 60_000 })`; render nothing while loading, on error, or when `enabled` is false; on `ChatDisabledError` append a bot message `t('chat.disabled')` and call the fetch's `reload()`.

- [ ] **Step 1: Implement** the files above (no frontend test runner; e2e covers behaviour in Task 6).
- [ ] **Step 2: Verify** `pnpm --dir src/UI/mango-ui lint` and `pnpm --dir src/UI/mango-ui build` (both exit 0; no `any`).
- [ ] **Step 3: Commit** `feat(mango-ui): hide chat while it is turned off (CHAT-SWITCH-001)`

### Task 5: Mango.Web — refusal message

**Files:**
- Modify: `src/UI/Mango.Web/Services/ChatService.cs` (throw `ChatDisabledException` — new file `Services/ChatDisabledException.cs` — when the upstream answers 503 with problem `code == "chat_disabled"`, before `EnsureSuccessStatusCode`), `Controllers/ChatController.cs` (catch it before writing the stream; answer `StatusCode(503, new { code = "chat_disabled" })`), `wwwroot/js/site.js` (`/Chat/SendMessage`: on `response.status === 503` read JSON; if `code === 'chat_disabled'` append "Chat is currently turned off." as a bot message and stop; otherwise keep today's path)

- [ ] **Step 1: Implement.** The first item read from the async enumerable must surface the exception before the controller sets the event-stream header (peek with the enumerator's first `MoveNextAsync`).
- [ ] **Step 2: Verify** `dotnet build src/UI/Mango.Web/Mango.Web.csproj` with no new warnings.
- [ ] **Step 3: Commit** `feat(mango-web): tell the user when chat is turned off (CHAT-SWITCH-001)`

### Task 6: Docs, memory, e2e spec

**Files:**
- Modify: `docs/CHAT_AGENT_RAG.md` (the switch: what stops, the 503, the status endpoint, the backfill pause), `docs/api/endpoints.md` (`GET /api/chat/status`, the 503 on `POST /api/chat`), `docs/DATA_SYNC.md` (settings are the second synced object, as the worked example), `.agent/memory/domains/` (the chat-agent domain file the index points to: the switch and its default-on rule), the ticket's Links/Decisions
- Create: `tests/e2e/tests/chat-switch.spec.ts`, helpers in `tests/e2e/support/api.ts` (`chatEnabledKey = 'chat.enabled'`, reuse `putSetting`)

- [ ] **Step 1: e2e spec** (fixtures like `product-sync.spec.ts`; restore `chat.enabled = "true"` in `finally`; poll up to 15 s for sync):
  - admin sets `chat.enabled` `false` → a signed-in shopper's page shows no `getByTitle('Chat with Assistant')`; `POST /api/chat` as the customer → 503 with body `code` `chat_disabled`; admin sets `true` → the bubble shows again (AC-4, AC-8, AC-9);
  - `GET /api/chat/status` anonymous → 401 (AC-8);
  - with the chat window open, chat turned off, a sent message shows "Chat is currently turned off" (AC-10);
  - the Settings page shows "Chat with the assistant"; after switching to VI, "Trò chuyện với trợ lý" (AC-1).
- [ ] **Step 2: Verify** `pnpm --dir tests/e2e typecheck` (exit 0) and `scripts/sync-agent-harness.ps1 -Check` ("harness check: OK").
- [ ] **Step 3: Commit** `docs(chat): document the chat switch and add its e2e spec (CHAT-SWITCH-001)`

### Task 7: Lead verification (not an implementer's)

- [ ] `dotnet build` (0 new warnings), `dotnet test MangoAspire.sln`, `dotnet format --verify-no-changes` on changed files, `-Check`.
- [ ] Whole-branch review of the CHAT-SWITCH-001 commits; one fix wave.
- [ ] Serial e2e: full suite + `chat-switch.spec.ts` on Duende and OpenIddict; DLX before/after.
- [ ] Manual: AC-2 timing (psql `store_settings` within 10 s), AC-3 (empty `store_settings` → snapshot fills it), AC-6 (backfill paused/resumed log lines in Loki), AC-11 (block `/api/chat/status` → no bubble), AC-12 (Mango.Web message).
- [ ] Tick ACs with evidence; ticket `awaiting_approval`; push.
