# Test plan

## Coverage strategy
Backend logic → xUnit + Moq + Shouldly with EF InMemory in `tests/Services/Products.API.Tests` and
`tests/Services/ChatAgent.App.Tests`. The sync round trip itself is REFACTOR-CDC-001's framework,
tested there; here only the setting source and the replica mapper are unit-tested. The SPA has no
test runner: its ACs map to Lint/Build plus a Playwright spec (`tests/e2e/tests/chat-switch.spec.ts`)
run by the lead, and Manual where noted.

| AC    | Unit (xUnit) | Integration (e2e) | Lint/Build | Manual |
|-------|--------------|-------------------|------------|--------|
| AC-1  |      x       |         x         |     x      |        |
| AC-2  |      x       |         x         |            |   x    |
| AC-3  |              |                   |            |   x    |
| AC-4  |      x       |         x         |            |        |
| AC-5  |      x       |         x         |            |        |
| AC-6  |      x       |                   |            |        |
| AC-7  |      x       |                   |            |        |
| AC-8  |      x       |         x         |            |        |
| AC-9  |              |         x         |     x      |        |
| AC-10 |              |         x         |     x      |        |
| AC-11 |              |                   |     x      |   x    |
| AC-12 |              |                   |            |   x    |

## Scenarios
- Priority 1 (main flow):
  - `UpdateSetting_When_ChatEnabledSetFalse_Then_SyncEventCarriesFalse` (Products: the sync row has `Key` `chat.enabled`, `Value` `false`, next revision);
  - `Seed_When_Migrated_Then_ChatEnabledIsTrue` (the model's seed data);
  - `ApplyAsync_When_SettingArrives_Then_ReplicaHoldsValueAndType` (ChatAgent mapper);
  - `ChatEndpoint_When_ChatDisabled_Then_Returns503AndAgentNotCalled` (endpoint filter with a mocked `IAgentService` that must not be invoked);
  - `ChatEndpoint_When_ChatEnabled_Then_StreamsReply`;
  - e2e: admin turns chat off → shopper sees no bubble → admin turns it on → bubble back (restores the setting in `finally`).
- Priority 2 (functional):
  - `IsEnabledAsync_When_RowMissing_Then_True`, `IsEnabledAsync_When_False_Then_False`;
  - `ProcessPass_When_ChatDisabled_Then_NoEmbeddingCall` and `ProcessPass_When_ReEnabled_Then_EmbedsQueuedRows` (`EmbeddingBackfillService` with a mocked `IEmbeddingService`);
  - `GetChatStatus_When_Called_Then_ReturnsSyncedValue`.
- Priority 3 (unhappy / permission):
  - `GET /api/chat/status` anonymous → 401 (route authorization test);
  - e2e: chat off while the window is open → send → "Chat is currently turned off" shown.
- Priority 4 (UI / rare):
  - status request failing → no bubble (manual, by blocking `/api/chat/status` in DevTools);
  - VI label and message (e2e language switch);
  - Mango.Web refusal message (manual);
  - AC-3 empty ChatAgent database → snapshot fills `store_settings` (manual, `docker` + `psql`).

## Risks
- Depends on REFACTOR-CDC-001's framework; until it merges nothing here can run.
- The SPA hides the bubble on a status error: a broken status endpoint silently hides chat. The
  server-side 503 is the real enforcement; the bubble is cosmetic.
