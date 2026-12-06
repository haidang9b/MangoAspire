import { userManager } from './authConfig';

/**
 * A token the last renewal ended with this recently is not renewed again when an API refuses it:
 * the token it brought back (every renewal re-renders the auth state, which starts fresh requests,
 * so an API that refuses every token, a wrong audience setting say, would loop forever), or the
 * token a failed renewal left in place (the identity provider is down; every refused request would
 * otherwise hammer it).
 */
const RENEWAL_RETRY_WINDOW_MS = 30_000;

// The one source of access tokens for API calls: the axios client (api/apiClient.ts) and the
// streamed chat request (api/chat.ts) both read and renew through these two functions.

/**
 * The access token to send, or undefined when signed out. A request made while a renewal runs
 * waits for it, so it goes out with the new token instead of the one being replaced.
 */
export async function getAccessToken(): Promise<string | undefined> {
    await userManager.pendingRenewal?.catch(() => undefined);
    return (await userManager.getUser())?.access_token;
}

/**
 * Called after a request sent with `rejectedToken` got a 401. Returns the token to retry with, or
 * undefined when there is none, and the caller then fails the request.
 *
 * - Nothing to renew: no token was sent, nobody is signed in, or the stored user has no refresh
 *   token. The last is the case during sign-out, after revocation. Renewing without a refresh
 *   token would fall back to the iframe flow, which third-party cookie blocking breaks; that is
 *   why the SPA asks for `offline_access`.
 * - Already renewed: the stored token is no longer the rejected one, because another request's
 *   renewal replaced it. Retry with that.
 * - Just tried: the last renewal, less than 30 s ago, ended with the rejected token, either bringing
 *   it back (the API refuses fresh tokens too) or failing to replace it. Fail instead of retrying.
 * - Otherwise renew. `userManager.signinSilent` joins a renewal already running, so parallel 401s
 *   cost one refresh-token request.
 *
 * Only a refusal of the grant by the identity provider (invalid_grant for an expired or revoked
 * refresh token) ends the session; authConfig.ts removes the stored user before the renewal
 * settles, and the route guards decide whether to sign in again. A network error, a timeout or a
 * server error keeps the session and only fails this request; a 401 after the 30 s window tries
 * again.
 */
export async function renewAccessToken(rejectedToken: string | undefined): Promise<string | undefined> {
    if (!rejectedToken) return undefined;

    const user = await userManager.getUser();
    if (!user) return undefined;
    if (user.access_token !== rejectedToken) return user.access_token;
    if (!user.refresh_token) return undefined;
    if (userManager.lastRenewalEndedWith(rejectedToken, RENEWAL_RETRY_WINDOW_MS)) return undefined;

    try {
        return (await userManager.signinSilent())?.access_token;
    } catch (error) {
        console.warn('Renewing the access token failed:', error);
        return undefined;
    }
}
