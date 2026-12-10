# Chat on/off switch

**Status:** approved
**Owner:** Dang Phan (repo owner)
**Last updated:** 2026-12-10

## Problem

Every chat turn and every product embedding costs Azure OpenAI calls. An admin has no way to stop
them short of changing configuration and redeploying ChatAgent.App. The owner wants a switch on the
admin Settings page "to turn on/off chat with agent, because maybe limit the ai call".

## User & outcome

- **Admin:** flips "Chat with the assistant" off on the Settings page. Within seconds ChatAgent.App
  makes no more AI calls. Flipping it back on restores chat, and the embedding queue catches up.
- **Signed-in shopper:** while chat is off, the chat bubble is gone. A shopper whose chat window is
  open when it goes off gets a clear "Chat is currently turned off" message (EN and VI), not a broken
  stream.

## Scope

### In
- A new seeded store setting `chat.enabled` (Boolean, default `true`) in Products.API's `settings`
  table, edited through the existing `PUT /api/settings` and Settings page.
- Settings become a sync source (REFACTOR-CDC-001's framework), and ChatAgent.App keeps a replica.
- ChatAgent.App, while off:
  - refuses `POST /api/chat` before any model call;
  - pauses `EmbeddingBackfillService`.
- A new `GET /api/chat/status` endpoint in ChatAgent.App.
- mango-ui:
  - hides the chat bubble while chat is off;
  - shows the translated message when a send is refused;
  - shows the Settings row label in EN and VI.
- Mango.Web's chat widget shows the same message when a send is refused.

### Out
- Per-user or per-role chat access, quotas or budgets (the rate limiter stays as it is).
- Hiding Mango.Web's widget ahead of time. It only handles the refusal.
- Turning off other AI features: there are none outside ChatAgent.App.
- Any change to how settings are edited, validated or stored in Products.API.

## Approaches

The owner picked **A** on 2026-12-10 ("4. A").

- **A — Products.API owns the setting; ChatAgent.App reads a synced copy (chosen).** It is one more
  row on the existing Settings page, with no new admin API. Delivery uses the generic sync framework
  from REFACTOR-CDC-001, so this ticket starts after that one merges. ChatAgent.App never calls
  Products.API at request time.
- **B — ChatAgent.App owns the setting.** It would need its own admin GET/PUT endpoints and a second
  settings source in the SPA. It could ship before REFACTOR-CDC-001, but it splits the Settings page
  across two services.
- **C — ChatAgent.App asks Products.API on each request.** This was rejected. It is a synchronous
  cross-service call on the chat path, and chat breaks whenever Products.API is down.

## Design

### Products.API (source)
- Migration `AddChatEnabledSetting`: `HasData` seeds
  `Setting { Key = "chat.enabled", Value = "true", ValueType = Boolean }`. Add
  `SettingKeys.ChatEnabled = "chat.enabled"`. The migration only adds rows and columns.
- `Setting : ISyncSource<SettingData>`. The `revision` and `is_deleted` columns come from
  `ApplySyncSourceConfiguration()`; settings are never deleted. The sync framework discovers every
  `ISyncSource<>` entity type from the `DbContext` model (REFACTOR-CDC-001 ruling R1). So the
  existing `AddSyncSource<ProductDbContext>` covers settings with no new wiring: live changes, the
  admin snapshot, and snapshot requests that name `SettingData`.
- Debezium is gone by the time this ships (REFACTOR-CDC-001), so no publication or include list
  changes.
- `UpdateSetting` is unchanged. The interceptor bumps the revision and writes the outbox row in the
  same save.
- The `SettingConfiguration` remark about Debezium's include list is replaced: settings are now
  synced, and ChatAgent.App is the consumer.

### Contract
- `SettingData(string Key, string Value, string ValueType) : ISyncData` in
  `src/Shared/Mango.Events/Settings/`, with `SyncKey => Key`. The routing key is
  `SyncEvent.SettingData` on `catalog.events`.
- Every setting syncs, not only `chat.enabled`. Settings hold no secrets, and filtering would be the
  only per-key code in the framework. *(My call.)*

### ChatAgent.App (replica and enforcement)
- Entity `StoreSetting : ISyncReplica<string>` (table `store_settings`: `id` = key, `value`,
  `value_type`, `source_epoch`, `source_revision`, `is_deleted`), plus migration
  `AddStoreSettings`. The framework's key type is generic, so a string key (`TKey = string`) needs
  nothing special.
- `StoreSettingSyncMapper : ISyncMapper<SettingData, StoreSetting>` copies the value and type.
- `AddSync<SettingData, StoreSetting, string, StoreSettingSyncMapper, ChatAgentDbContext>("catalog.events")`
  goes in `IntegrationEventsExtensions`. It binds `SyncEvent.SettingData` on ChatAgent.App's queue;
  bindings are declared by each consumer's subscription, not centrally. It also adds `SettingData`
  to the snapshot request ChatAgent.App sends each time it starts consuming, which is how an empty
  `store_settings` fills (AC-3).
- `IChatAvailability.IsEnabledAsync(CancellationToken)` reads `store_settings` for `chat.enabled`
  with `AsNoTracking`:
  - `"true"` → on; `"false"` → off.
  - A missing row → on, the seeded default. *(My call: a fresh ChatAgent database gets its snapshot
    within seconds of starting, and failing closed would hide chat on every new dev machine until
    then.)*
  - No cache. It is one primary-key read per chat turn and per backfill pass.
- `POST /api/chat`: an endpoint filter calls `IsEnabledAsync` before the handler starts the stream.
  When off, it returns **503** ProblemDetails with `title: "Chat is turned off"`, a `detail`, and the
  extension `code: "chat_disabled"`. No model call is made. The rate limiter is middleware and runs
  before endpoint filters, so a refused send still uses one permit. *(My call: that costs nothing
  while chat is off, and moving the check ahead of the limiter would need custom middleware.)*
- `GET /api/chat/status`: `RequireAuthorization("ApiScope")`, no rate limit. It returns
  `ResultModel<ChatStatusDto>` with `{ enabled: bool }`. *(My call: authenticated, not public as
  first proposed. The bubble shows only to signed-in shoppers, so anonymous callers have no use for
  it.)*
- `EmbeddingBackfillService`: each pass checks `IsEnabledAsync` first. When off it logs once at
  Information ("Chat is turned off; embedding backfill paused") and waits for the next interval. When
  it turns back on it resumes, and the queued rows catch up. Product sync still marks rows for
  embedding while off, so nothing is lost.

### mango-ui
- `chatApi.fetchChatStatus()` (`GET /api/chat/status`) and a `ChatStatus` type `{ enabled: boolean }`.
- `ChatPopup`:
  - when authenticated, it fetches the status with `useFetch` (cache key `CHAT_STATUS`, ttl 60 s);
  - it renders nothing while the status is loading, has failed, or is `enabled: false`;
  - a send refused with 503 / `code: "chat_disabled"` shows `chat.disabled` ("Chat is currently
    turned off" / VI) in the window and reloads the status, which then hides the bubble. The send
    already uses `fetch` (`api/chat.ts`), so it reads the status and the JSON body directly.

  *(My calls: hidden while loading, so the bubble never flashes on and then off; hidden on a status
  error, the fail-safe for the purpose.)*
- Settings page: `settings.items.chat_enabled.label`, EN "Chat with the assistant", VI "Trò chuyện
  với trợ lý". The existing Boolean row renders the switch.

### Mango.Web
- `ChatService` / `site.js`: a 503 with `code: "chat_disabled"` shows "Chat is currently turned
  off." in the widget instead of the generic error. `ChatController` passes the upstream 503 and its
  `code` through to `site.js` rather than turning it into a generic failure. *(My call; the builder
  checks how the controller proxies today.)*

## Constraints & assumptions
- **Depends on REFACTOR-CDC-001 being merged.** Implementation branches from `master` after it lands.
  This branch holds only the spec until then.
- Vertical Slice; `DbContext` in handlers; every command has a validator. `ChatStatus` is a query,
  so it needs no validator.
- Migrations only add.
- No new packages. pnpm only; TypeScript strict, no `any`.
- Delay from flipping the switch to enforcement: the outbox relay plus RabbitMQ delivery, normally
  under 5 seconds. The SPA bubble may stay up to its 60 s cache, but a send in that window is still
  refused by the server.
- The e2e spec flips a live setting and restores it in `finally`. Playwright runs one worker with
  `fullyParallel: false`, so no other spec runs while it is off.
- If RabbitMQ or the outbox is down, ChatAgent.App keeps its last known value. It cannot see a flip
  it never received. This is acceptable for a cost switch and is documented.

## Open questions
None. The approach is decided, and the owner approved the spec, including the calls marked
*(My call)*: Dang Phan (repo owner), 2026-12-10, Claude Code lead session: "approve".

## Related
- Ticket: `.agent/tickets/CHAT-SWITCH-001/ticket.md`
- Depends on: `specs/data-sync-events/` (REFACTOR-CDC-001)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
