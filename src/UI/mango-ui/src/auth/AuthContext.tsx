import {
    useCallback,
    useEffect,
    useState,
    type ReactNode,
} from 'react';
import type { User } from 'oidc-client-ts';
import { userManager } from './authConfig';
import { userApi } from '@/api/userApi';
import { AuthContext } from './AuthContextObject';
import type { UserInfo } from '@/types';

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<User | null>(null);
    const [userInfo, setUserInfo] = useState<UserInfo | null>(null);
    const [isLoading, setIsLoading] = useState(true);

    const fetchUserInfo = useCallback(async (u: User) => {
        try {
            const info = await userApi.getUserInfo(u.access_token);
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
                    await fetchUserInfo(u);
                }
            } finally {
                setIsLoading(false);
            }
        };

        init();

        // Keep state in sync with token renewals / expirations
        const onUserLoaded = (u: User) => {
            setUser(u);
            fetchUserInfo(u);
        };
        const onUserUnloaded = () => {
            setUser(null);
            setUserInfo(null);
        };
        const onSilentRenewError = async () => {
            try {
                // Drop the stored user too, or its stale tokens come back on the next reload.
                await userManager.removeUser();
            } finally {
                setUser(null);
                setUserInfo(null);
            }
        };

        userManager.events.addUserLoaded(onUserLoaded);
        userManager.events.addUserUnloaded(onUserUnloaded);
        userManager.events.addSilentRenewError(onSilentRenewError);

        return () => {
            userManager.events.removeUserLoaded(onUserLoaded);
            userManager.events.removeUserUnloaded(onUserUnloaded);
            userManager.events.removeSilentRenewError(onSilentRenewError);
        };
    }, [fetchUserInfo]);

    const login = useCallback(() => userManager.signinRedirect(), []);
    const logout = useCallback(async () => {
        try {
            // Revokes the tokens, removes the stored user, then redirects to the end-session endpoint.
            await userManager.signoutRedirect();
        } catch (error) {
            console.error('Sign-out failed:', error);
            // Never leave the tokens in storage. With no stored user the retry skips revocation
            // and still ends the session at the identity provider.
            await userManager.removeUser();
            await userManager.signoutRedirect();
        }
    }, []);

    return (
        <AuthContext.Provider value={{ user, userInfo, isLoading, login, logout }}>
            {children}
        </AuthContext.Provider>
    );
}
