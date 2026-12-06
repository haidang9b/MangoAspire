import axios, { isAxiosError, type InternalAxiosRequestConfig } from 'axios';
import { getAccessToken, renewAccessToken } from '@/auth/accessToken';
import { GATEWAY_URL } from '@/constants/urls';

interface AuthRequestConfig extends InternalAxiosRequestConfig {
    /** The access token the request went out with, if any. */
    accessToken?: string;
    /** Set on the one retry after a renewal, so a second 401 is final. */
    retried?: boolean;
}

/**
 * The SPA's one HTTP client: relative URLs go to the gateway, and the identity provider's userinfo
 * uses an absolute URL. Every request carries the current access token. A 401 renews the session
 * once, however many requests fail together, and retries each failed request once with the new
 * token. When there is nothing to renew with, the request fails and the auth state decides what
 * comes next; this client never starts a sign-in redirect.
 */
export const apiClient = axios.create({
    baseURL: GATEWAY_URL,
    headers: { 'Content-Type': 'application/json' },
});

apiClient.interceptors.request.use(async (config: AuthRequestConfig) => {
    const token = await getAccessToken();
    config.accessToken = token;
    if (token) {
        config.headers.Authorization = `Bearer ${token}`;
    }
    return config;
});

apiClient.interceptors.response.use(undefined, async (error: unknown) => {
    if (!isAxiosError(error) || error.response?.status !== 401 || !error.config) {
        throw error;
    }
    const config: AuthRequestConfig = error.config;
    if (config.retried) {
        throw error;
    }
    const token = await renewAccessToken(config.accessToken);
    if (!token) {
        throw error;
    }
    // The request interceptor runs again and attaches the renewed token.
    config.retried = true;
    return apiClient(config);
});
