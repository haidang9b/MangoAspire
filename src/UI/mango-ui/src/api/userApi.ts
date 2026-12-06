import axios from 'axios';
import type { UserInfo } from '@/types';
import { IDENTITY_URL } from '@/constants/urls';

export const userApi = {
    async getUserInfo(accessToken: string): Promise<UserInfo> {
        const response = await axios.get<UserInfo>(`${IDENTITY_URL}/connect/userinfo`, {
            headers: {
                Authorization: `Bearer ${accessToken}`,
            },
        });
        return response.data;
    },
};
