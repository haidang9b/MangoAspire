import {
    useCallback,
    useEffect,
    useRef,
    useState,
    type ReactNode,
} from 'react';
import type { User } from 'oidc-client-ts';
import { userManager } from './authConfig';
import { userApi } from '@/api/userApi';
import { AuthContext } from './AuthContextObject';
import type { UserInfo } from '@/types';

// Each tab keeps its own session (sessionStorage), so a sign-out is broadcast to the other tabs.
const AUTH_CHANNEL = 'mango-auth';
const SIGNED_OUT = 'signed-out';

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<User | null>(null);
    const [userInfo, setUserInfo] = useState<UserInfo | null>(null);
    const [isLoading, setIsLoading] = useState(true);
    const [isSigningOut, setIsSigningOut] = useState(false);
    const authChannel = useRef<BroadcastChannel | null>(null);

    // Uses the stored user's token, which is the one just loaded: oidc-client-ts stores a user
    // before it raises userLoaded.
    const fetchUserInfo = useCallback(async () => {
        try {
            const info = await userApi.getUserInfo();
            setUserInfo(info);
        } catch (error) {
            console.error('Failed to fetch user info:', error);
            setUserInfo(null);
        }
    }, []);

    useEffect(() => {
        // Load existing session from storage
        const init = async () => {
            try {
                const u = await userManager.getUser();
                setUser(u);
                if (u) {
                    // An expired access token is renewed here (the shared client's 401 handling),
                    // before the route guards see the user.
                    await fetchUserInfo();
                }
            } finally {
                setIsLoading(false);
            }
        };

        init();

        // Keep state in sync with token renewals / expirations
        const onUserLoaded = (u: User) => {
            setUser(u);
            fetchUserInfo();
        };
        const onUserUnloaded = () => {
            setUser(null);
            setUserInfo(null);
        };
        // A failed automatic renewal keeps the session unless the identity provider refused the
        // grant; then authConfig.ts has already removed the stored user, which raised userUnloaded
        // above. Any other failure (network, timeout, server error) is retried by the next renewal,
        // and meanwhile the APIs refuse the expired access token.
        const onSilentRenewError = (error: Error) => {
            console.warn('Automatic token renewal failed:', error);
        };
        // Another tab signed out: revoke and drop this tab's own tokens too.
        const onAuthMessage = async (event: MessageEvent<unknown>) => {
            if (event.data !== SIGNED_OUT || !(await userManager.getUser())) {
                return;
            }
            setIsSigningOut(true);
            userManager.stopSilentRenew();
            // Revoke the refresh token a running renewal brings back, not the one it replaces.
            await userManager.pendingRenewal?.catch(() => undefined);
            try {
                await userManager.revokeTokens();
            } catch (error) {
                console.warn('Revoking this tab\'s tokens failed:', error);
            }
            try {
                await userManager.removeUser();
            } finally {
                setUser(null);
                setUserInfo(null);
            }
        };

        userManager.events.addUserLoaded(onUserLoaded);
        userManager.events.addUserUnloaded(onUserUnloaded);
        userManager.events.addSilentRenewError(onSilentRenewError);
        const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel(AUTH_CHANNEL);
        channel?.addEventListener('message', onAuthMessage);
        authChannel.current = channel;

        return () => {
            userManager.events.removeUserLoaded(onUserLoaded);
            userManager.events.removeUserUnloaded(onUserUnloaded);
            userManager.events.removeSilentRenewError(onSilentRenewError);
            channel?.close();
            authChannel.current = null;
        };
    }, [fetchUserInfo]);

    const login = useCallback(() => {
        // Come back to this page after signing in; AuthCallback only follows a same-origin path.
        const { pathname, search, hash } = window.location;
        return userManager.signinRedirect({ url_state: pathname + search + hash });
    }, []);
    const logout = useCallback(async () => {
        setIsSigningOut(true);
        // A renewal now would rotate the refresh token while the old one is being revoked. This
        // also refuses renewals the API client would start (authConfig.ts).
        userManager.stopSilentRenew();
        authChannel.current?.postMessage(SIGNED_OUT);
        // One already running finishes first, so the refresh token revoked is the one it brings back.
        await userManager.pendingRenewal?.catch(() => undefined);
        // Read up front: signoutRedirect may have removed the user by the time it fails.
        const idToken = (await userManager.getUser())?.id_token;
        try {
            // Revokes the tokens, removes the stored user, then redirects to the end-session endpoint.
            await userManager.signoutRedirect();
        } catch (error) {
            console.error('Sign-out failed:', error);
            try {
                // Never leave the tokens in storage. With no stored user the retry skips revocation
                // and still ends the session at the identity provider.
                await userManager.removeUser();
                await userManager.signoutRedirect({ id_token_hint: idToken });
            } catch (retryError) {
                console.error('Sign-out retry failed:', retryError);
                setIsSigningOut(false);
            }
        }
    }, []);

    return (
        <AuthContext.Provider value={{ user, userInfo, isLoading, isSigningOut, login, logout }}>
            {children}
        </AuthContext.Provider>
    );
}
