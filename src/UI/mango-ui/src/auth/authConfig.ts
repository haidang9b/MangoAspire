import { UserManager, WebStorageStateStore, type SigninSilentArgs, type User } from 'oidc-client-ts';
import { IDENTITY_URL } from '@/constants/urls';

// Earlier versions kept the user (with its refresh token) and the sign-in state in localStorage.
// Nothing of oidc-client-ts belongs there any more, so drop every `oidc.` entry they left behind.
for (const key of Object.keys(window.localStorage)) {
    if (key.startsWith('oidc.')) {
        window.localStorage.removeItem(key);
    }
}

/**
 * A UserManager that runs at most one silent renewal at a time.
 *
 * Every renewal goes through `signinSilent`: the automatic renewal timer (oidc-client-ts'
 * SilentRenewService calls it on this object) and the API client's 401 handler
 * (`renewAccessToken` in accessToken.ts). The library sends a new token request on every call, so
 * overlapping calls would each present the same refresh token, and once refresh tokens rotate,
 * every call after the first fails with invalid_grant. Here a call made while a renewal runs gets
 * that renewal's outcome instead of starting another.
 */
class SingleRenewalUserManager extends UserManager {
    private renewal: Promise<User | null> | null = null;
    private stopped = false;

    /** The renewal in flight, or null. Outgoing requests and sign-out wait for it. */
    get pendingRenewal(): Promise<User | null> | null {
        return this.renewal;
    }

    /**
     * Starts a renewal, or joins the one already running. A caller that joins gets the running
     * renewal's result, and its own `args` are ignored; nothing in the app passes any.
     * After `stopSilentRenew()` no new renewal starts, from any caller.
     */
    override signinSilent(args?: SigninSilentArgs): Promise<User | null> {
        if (!this.renewal) {
            if (this.stopped) {
                return Promise.reject(new Error('Silent renewal is stopped: this tab is signing out.'));
            }
            this.renewal = super.signinSilent(args).finally(() => {
                this.renewal = null;
            });
        }
        return this.renewal;
    }

    /**
     * Stops the automatic timer, as the base class does, and also refuses renewals the API client
     * would start. Sign-out calls this before it revokes: a renewal during revocation would bring
     * back a refresh token nobody revokes. Nothing restarts renewals; the page reloads after a
     * sign-out.
     */
    override stopSilentRenew(): void {
        super.stopSilentRenew();
        this.stopped = true;
    }
}

export const userManager = new SingleRenewalUserManager({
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
