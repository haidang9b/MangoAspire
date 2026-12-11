# ChatAgent.App — chat switch (CHAT-SWITCH-001)

Docs: `docs/CHAT_AGENT_RAG.md` ("The chat switch"); spec: `specs/chat-switch/`.

## The switch

- Setting `chat.enabled` (Boolean, seeded `"true"`) lives in Products.API; edited via `PUT /api/settings` and the
  Settings page ("Chat with the assistant"). `Setting` is a sync source: `SettingData(Key, Value, ValueType)` on
  `catalog.events`.
- Replica: ChatAgent.App `store_settings` (`StoreSetting`, text key, `StoreSettingSyncMapper`). `IChatAvailability`
  reads it per call, no cache.
- Default-on: only a Boolean-parsable `false` (case-insensitive) is off. Missing, tombstoned or unparsable row = ON
  (an empty replica must never block chat).

## Contract

- `POST /api/chat` off -> 503 ProblemDetails, `title` "Chat is turned off", `code` `chat_disabled`, from
  `ChatAvailabilityFilter` before any model call. The rate limiter runs first, so a refused request still counts.
- `GET /api/chat/status` -> `ResultModel<{ enabled }>`, `ApiScope`, no rate limit. The SPA re-checks it every 60 s while signed in (`CHAT_STATUS`); a page load checks at once.
- `EmbeddingBackfillService` (`RunPassAsync`) skips embedding while off (rows stay queued); logs once per transition.
- Sync itself is not paused; only model calls are.

## Gotchas

- Flip reaches ChatAgent in seconds (outbox + RabbitMQ); the SPA bubble can lag up to 60 s (its re-check interval), the server still refuses.
- The SPA hides the bubble while the status loads or fails (fail closed in the UI, fail open on the server).
- e2e (`tests/e2e/tests/chat-switch.spec.ts`) must restore `chat.enabled` to `"true"` in `finally`.
