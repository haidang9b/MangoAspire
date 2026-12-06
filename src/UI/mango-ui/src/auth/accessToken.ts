import { ErrorResponse } from 'oidc-client-ts';
import { userManager } from './authConfig';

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
 * - Otherwise renew. `userManager.signinSilent` joins a renewal already running, so parallel 401s
 *   cost one refresh-token request.
 *
 * Only a refusal from the identity provider (an `ErrorResponse`, such as invalid_grant for an
 * expired or revoked refresh token) ends the session: the stored user is removed, as a failed
 * automatic renewal does in AuthContext, and the route guards decide whether to sign in again.
 * A timeout or network error keeps the session.
 */
export async function renewAccessToken(rejectedToken: string | undefined): Promise<string | undefined> {
    if (!rejectedToken) return undefined;

    const user = await userManager.getUser();
    if (!user) return undefined;
    if (user.access_token !== rejectedToken) return user.access_token;
    if (!user.refresh_token) return undefined;

    try {
        return (await userManager.signinSilent())?.access_token;
    } catch (error) {
        console.warn('Renewing the access token failed:', error);
        if (error instanceof ErrorResponse) {
            await userManager.removeUser();
        }
        return undefined;
    }
}
