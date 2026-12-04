import { isAxiosError, type AxiosInstance } from 'axios';
import type { ResultModel, Setting, UpdateSettingResult } from '@/types';

export const settingsApi = (apiClient: AxiosInstance) => ({
    async fetchSettings(): Promise<ResultModel<Setting[]>> {
        const { data } = await apiClient.get<ResultModel<Setting[]>>('/api/settings');
        return data;
    },

    /**
     * Saves a setting. The server answers an invalid value with HTTP 400 and a
     * `ResultModel<string>` body; that comes back as `{ ok: false }`. Any other failure
     * (network, 5xx) still throws, so callers can tell "your value is wrong" from "it broke".
     */
    async updateSetting(key: string, value: string): Promise<UpdateSettingResult> {
        try {
            const { data } = await apiClient.put<ResultModel<Setting>>('/api/settings', { key, value });
            return data.isError || !data.data
                ? { ok: false, errorMessage: data.errorMessage }
                : { ok: true, setting: data.data };
        } catch (err) {
            if (isAxiosError<ResultModel<string>>(err) && err.response?.status === 400) {
                return { ok: false, errorMessage: err.response.data?.errorMessage };
            }
            throw err;
        }
    },
});
