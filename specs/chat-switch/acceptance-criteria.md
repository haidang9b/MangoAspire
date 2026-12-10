# Acceptance criteria

Each item is a checkable, observable statement. Number ACs once; after approval, never renumber
them; append new ones instead. Tick an AC (`[x]`) only with cited evidence on an indented
`- Evidence:` sub-item.

## Setting and sync
- [ ] AC-1: Given a fresh or migrated productdb, when an admin opens the Settings page, then a "Chat with the assistant" switch shows, on by default, with its label in EN and VI.
- [ ] AC-2: Given chat is on, when an admin turns the switch off and saves, then within 10 seconds ChatAgent.App's `store_settings` row `chat.enabled` holds `false` with a higher source revision, and turning it back on syncs `true` the same way.
- [ ] AC-3: Given ChatAgent.App's database is empty or recreated, when ChatAgent.App starts consuming, then the snapshot fills `store_settings` with every Products.API setting, `chat.enabled` included.

## Enforcement in ChatAgent.App
- [ ] AC-4: Given chat is off, when a signed-in shopper sends `POST /api/chat`, then the response is 503 ProblemDetails with `code` `chat_disabled`, and no chat-model or embedding call is made.
- [ ] AC-5: Given chat is on, when a signed-in shopper sends `POST /api/chat`, then the reply streams as today.
- [ ] AC-6: Given chat is off and the embedding queue has rows, when `EmbeddingBackfillService` runs a pass, then it makes no embedding call and the rows stay queued; when chat is turned back on, the next pass embeds them.
- [ ] AC-7: Given `store_settings` has no `chat.enabled` row, when availability is checked, then chat counts as on.
- [ ] AC-8: Given a signed-in user, when they call `GET /api/chat/status`, then they get 200 with `ResultModel` data `{ enabled }` matching the synced value; an anonymous call gets 401.

## mango-ui
- [ ] AC-9: Given chat is off, when a signed-in shopper loads any page, then no chat bubble shows; given chat is on, the bubble shows as today.
- [ ] AC-10: Given a shopper's chat window is open and chat has just been turned off, when they send a message, then the window shows "Chat is currently turned off" (VI: the translated text), and the bubble disappears once the status reloads.
- [ ] AC-11: Given the status request is loading or has failed, when a signed-in shopper views a page, then no chat bubble shows.

## Mango.Web
- [ ] AC-12: Given chat is off, when a Mango.Web user sends a chat message, then the widget shows "Chat is currently turned off." instead of the generic error.

## Non-functional
- [ ] Performance: the availability check is one primary-key read per chat turn; `GET /api/chat/status` is not rate limited but is cached 60 s by the SPA.
- [ ] Security: `GET /api/chat/status` requires the `ApiScope` policy; no new anonymous endpoint; settings carry no secrets.
- [ ] Accessibility: the refusal message is text in the chat log (announced like other bot messages); the Settings switch keeps its label.

## Out of scope (reminder)
- Per-user, per-role or budget-based limits; hiding Mango.Web's widget in advance; other AI features.
