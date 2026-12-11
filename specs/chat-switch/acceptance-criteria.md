# Acceptance criteria

Each item is a checkable, observable statement. Number ACs once; after approval, never renumber
them; append new ones instead. Tick an AC (`[x]`) only with cited evidence on an indented
`- Evidence:` sub-item.

## Setting and sync
- [x] AC-1: Given a fresh or migrated productdb, when an admin opens the Settings page, then a "Chat with the assistant" switch shows, on by default, with its label in EN and VI.
  - Evidence: xUnit `Seed_When_ModelBuilt_Then_ChatEnabledIsTrue`, `GetSettings_When_Seeded_Then_ListsChatEnabled`; lead e2e 2026-12-11: `pnpm --dir tests/e2e test` on Duende (a35944c: 115 passed; the 4 low-stock settings-page failures were selector scope after the new row, fixed in dd815a7 and re-run 28 passed with `chat-switch.spec.ts`) and on OpenIddict (dd815a7: 119 passed, 0 failed): `chat-switch.spec.ts` "shows the chat switch label in English and in Vietnamese".
- [x] AC-2: Given chat is on, when an admin turns the switch off and saves, then within 10 seconds ChatAgent.App's `store_settings` row `chat.enabled` holds `false` with a higher source revision, and turning it back on syncs `true` the same way.
  - Evidence: xUnit `UpdateSetting_When_ChatEnabledSetFalse_Then_SyncEventCarriesFalse`, `ApplyAsync_When_SettingArrives_Then_ReplicaHoldsValueAndType`. Lead manual 2026-12-11 (Duende): admin `PUT /api/settings` `chat.enabled` false -> chatagentdb `store_settings` false at source revision 5 after 447 ms; true -> true at revision 6 after 404 ms.
- [x] AC-3: Given ChatAgent.App's database is empty or recreated, when ChatAgent.App starts consuming, then the snapshot fills `store_settings` with every Products.API setting, `chat.enabled` included.
  - Evidence: lead manual 2026-12-11: the branch's first start created an empty `store_settings` (migration `AddStoreSettings`) and ChatAgent.App's start-up snapshot request filled it with every Products.API setting (`chat.enabled` true Boolean, `inventory.reorder_threshold` Integer, both with the source epoch). xUnit `AddIntegrationEvents_When_Built_Then_SyncSubscriptionsRegistered` (requester data types include `SettingData`).

## Enforcement in ChatAgent.App
- [x] AC-4: Given chat is off, when a signed-in shopper sends `POST /api/chat`, then the response is 503 ProblemDetails with `code` `chat_disabled`, and no chat-model or embedding call is made.
  - Evidence: xUnit `InvokeAsync_When_ChatDisabled_Then_Returns503ProblemAndSkipsNext`, `MapChatRoutes_When_Mapped_Then_StatusRequiresApiScopeAndChatHasTheFilter` (agent service never called), `RunPassAsync_When_ChatDisabled_Then_NoEmbeddingCall`; lead e2e 2026-12-11: `pnpm --dir tests/e2e test` on Duende (a35944c: 115 passed; the 4 low-stock settings-page failures were selector scope after the new row, fixed in dd815a7 and re-run 28 passed with `chat-switch.spec.ts`) and on OpenIddict (dd815a7: 119 passed, 0 failed): `chat-switch.spec.ts` "hides the bubble and refuses POST /api/chat with 503 chat_disabled, then shows it again (AC-4, AC-8, AC-9)".
- [x] AC-5: Given chat is on, when a signed-in shopper sends `POST /api/chat`, then the reply streams as today.
  - Evidence: xUnit `InvokeAsync_When_ChatEnabled_Then_CallsNext`; lead e2e 2026-12-11: `pnpm --dir tests/e2e test` on Duende (a35944c: 115 passed; the 4 low-stock settings-page failures were selector scope after the new row, fixed in dd815a7 and re-run 28 passed with `chat-switch.spec.ts`) and on OpenIddict (dd815a7: 119 passed, 0 failed) (the existing chat specs, e.g. `spa-code-quality.spec.ts` opening and using the chat, passed on both providers).
- [x] AC-6: Given chat is off and the embedding queue has rows, when `EmbeddingBackfillService` runs a pass, then it makes no embedding call and the rows stay queued; when chat is turned back on, the next pass embeds them.
  - Evidence: xUnit `RunPassAsync_When_ChatDisabled_Then_NoEmbeddingCall`, `RunPassAsync_When_ReEnabled_Then_EmbedsQueuedRows`, `RunPassAsync_When_StaysDisabled_Then_LogsPausedOnce`. Not observable live on this dev machine: `AIAgent:Embedding:DeploymentName` is empty, so the backfill exits as not configured before any pass.
- [x] AC-7: Given `store_settings` has no `chat.enabled` row, when availability is checked, then chat counts as on.
  - Evidence: xUnit `IsEnabledAsync_When_RowMissing_Then_True`, `IsEnabledAsync_When_RowTombstoned_Then_True`, `IsEnabledAsync_When_ValueUnparsable_Then_True`, `IsEnabledAsync_When_False_Then_False`, `IsEnabledAsync_When_ValueIsUppercaseFalse_Then_False`, `IsEnabledAsync_When_True_Then_True`; `dotnet test MangoAspire.sln` at dd815a7 -> 1143 passed, 0 failed.
- [x] AC-8: Given a signed-in user, when they call `GET /api/chat/status`, then they get 200 with `ResultModel` data `{ enabled }` matching the synced value; an anonymous call gets 401.
  - Evidence: xUnit `GetChatStatus_When_Called_Then_ReturnsSyncedValue`, `MapChatRoutes_When_Mapped_Then_StatusRequiresApiScopeAndChatHasTheFilter`; lead e2e 2026-12-11: `pnpm --dir tests/e2e test` on Duende (a35944c: 115 passed; the 4 low-stock settings-page failures were selector scope after the new row, fixed in dd815a7 and re-run 28 passed with `chat-switch.spec.ts`) and on OpenIddict (dd815a7: 119 passed, 0 failed): `chat-switch.spec.ts` "rejects an anonymous caller with 401" and "answers a signed-in customer with the switch value".

## mango-ui
- [x] AC-9: Given chat is off, when a signed-in shopper loads any page, then no chat bubble shows; given chat is on, the bubble shows as today.
  - Evidence: lead e2e 2026-12-11: `pnpm --dir tests/e2e test` on Duende (a35944c: 115 passed; the 4 low-stock settings-page failures were selector scope after the new row, fixed in dd815a7 and re-run 28 passed with `chat-switch.spec.ts`) and on OpenIddict (dd815a7: 119 passed, 0 failed): `chat-switch.spec.ts` "hides the bubble and refuses POST /api/chat with 503 chat_disabled, then shows it again (AC-4, AC-8, AC-9)"; `pnpm --dir src/UI/mango-ui lint` and `build` exit 0.
- [x] AC-10: Given a shopper's chat window is open and chat has just been turned off, when they send a message, then the window shows "Chat is currently turned off" (VI: the translated text), and the bubble disappears once the status reloads.
  - Evidence: lead e2e 2026-12-11: `pnpm --dir tests/e2e test` on Duende (a35944c: 115 passed; the 4 low-stock settings-page failures were selector scope after the new row, fixed in dd815a7 and re-run 28 passed with `chat-switch.spec.ts`) and on OpenIddict (dd815a7: 119 passed, 0 failed): `chat-switch.spec.ts` "a message sent after chat is turned off shows \"Chat is currently turned off\" in the open window (AC-10)"; `pnpm --dir src/UI/mango-ui lint` and `build` exit 0.
- [x] AC-11: Given the status request is loading or has failed, when a signed-in shopper views a page, then no chat bubble shows.
  - Evidence: lead manual 2026-12-11 (Duende), a temporary Playwright spec (not committed) on the signed-in customer: the bubble shows when `/api/chat/status` answers (control), and is absent when that request is aborted, answers 500, or never answers (4 passed); `pnpm --dir src/UI/mango-ui build` exit 0.

## Mango.Web
- [x] AC-12: Given chat is off, when a Mango.Web user sends a chat message, then the widget shows "Chat is currently turned off." instead of the generic error.
  - Evidence: lead manual 2026-12-11 (Duende), a temporary Playwright spec (not committed): customer signs in to Mango.Web (`https://localhost:7188`), admin sets `chat.enabled` false, the widget's send shows `Chat is currently turned off.` (passed); `chat.enabled` restored to true (checked in productdb).

## Non-functional
- [x] Performance: the availability check is one primary-key read per chat turn; `GET /api/chat/status` is not rate limited but is cached 60 s by the SPA.
  - Evidence: `ChatAvailability` reads one row by primary key with `AsNoTracking` (task 2 review); the SPA re-checks the status every 60 s (fix wave, re-review); AC-2 timings above.
- [x] Security: `GET /api/chat/status` requires the `ApiScope` policy; no new anonymous endpoint; settings carry no secrets.
  - Evidence: `chat-switch.spec.ts` "rejects an anonymous caller with 401" (both providers); `MapChatRoutes_When_Mapped_Then_StatusRequiresApiScopeAndChatHasTheFilter`; settings carry no secrets; the whole-branch review found no anonymous surface and no PII in logs.
- [x] Accessibility: the refusal message is text in the chat log (announced like other bot messages); the Settings switch keeps its label.
  - Evidence: the refusal is appended as a chat-log message (`chat-switch.spec.ts` AC-10 reads it as text); the Settings switch keeps its label (`chat-switch.spec.ts` AC-1 test, EN and VI).

## Out of scope (reminder)
- Per-user, per-role or budget-based limits; hiding Mango.Web's widget in advance; other AI features.
