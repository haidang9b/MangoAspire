import type { UserInfo } from '@/types';
import { IDENTITY_URL } from '@/constants/urls';
import { apiClient } from './apiClient';

export const userApi = {
    /** The signed-in user's claims, through the shared client, so the token is attached and renewed like any API call's. */
    async getUserInfo(): Promise<UserInfo> {
        const { data } = await apiClient.get<UserInfo>(`${IDENTITY_URL}/connect/userinfo`);
        return data;
    },
};
