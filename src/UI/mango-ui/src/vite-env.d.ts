/// <reference types="vite/client" />

// The VITE_* variables the SPA reads (src/constants/urls.ts). Each is optional: unset, the code
// falls back to the local stack's URLs.
interface ImportMetaEnv {
    readonly VITE_GATEWAY_URL?: string;
    readonly VITE_IDENTITY_URL?: string;
    readonly VITE_CHAT_URL?: string;
}

interface ImportMeta {
    readonly env: ImportMetaEnv;
}
