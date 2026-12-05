import { UserManager, WebStorageStateStore } from 'oidc-client-ts';

const IDENTITY_URL = import.meta.env.VITE_IDENTITY_URL ?? 'https://localhost:8080'; // identity server

// Earlier versions kept the user (with its refresh token) and the sign-in state in localStorage.
// Nothing of oidc-client-ts belongs there any more, so drop every `oidc.` entry they left behind.
for (const key of Object.keys(window.localStorage)) {
    if (key.startsWith('oidc.')) {
        window.localStorage.removeItem(key);
    }
}

export const userManager = new UserManager({
    authority: IDENTITY_URL,
    client_id: 'mango-spa',
    redirect_uri: `${window.location.origin}/callback`,
    silent_redirect_uri: `${window.location.origin}/silent-callback`,
    post_logout_redirect_uri: window.location.origin,
    response_type: 'code',
    scope: 'openid profile email mango offline_access',
    // Tokens live only as long as the tab. The sign-in state (PKCE verifier, nonce) is only needed
    // by the tab that started the redirect, so it goes in sessionStorage too.
    userStore: new WebStorageStateStore({ store: window.sessionStorage }),
    stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
    // Sign-out revokes the tokens before it ends the session. The refresh token goes first: it is
    // the long-lived one, and a failure on the access token must not leave it valid.
    revokeTokensOnSignout: true,
    revokeTokenTypes: ['refresh_token', 'access_token'],
    automaticSilentRenew: true,
    loadUserInfo: true,
});
