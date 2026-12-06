// Where the SPA finds the backend. Vite bakes the VITE_* values in at build time. Under the AppHost
// only VITE_IDENTITY_URL is set (src/Mango.AppHost/AppHost.cs); the other two use these fallbacks,
// which match the gateway's launch profile. See .env.example to point the SPA elsewhere.

/** The YARP gateway, which fronts every API. */
export const GATEWAY_URL = import.meta.env.VITE_GATEWAY_URL ?? 'https://localhost:7000';

/** The identity provider. The fallback is Duende's Identity.API, the AppHost's default provider. */
export const IDENTITY_URL = import.meta.env.VITE_IDENTITY_URL ?? 'https://localhost:8080';

/** Base URL of the chat endpoint (`POST {CHAT_URL}/chat`), routed through the gateway. */
export const CHAT_URL = import.meta.env.VITE_CHAT_URL ?? `${GATEWAY_URL}/api`;
