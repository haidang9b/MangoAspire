import type { AxiosInstance } from 'axios';
import type { CheckoutHealthDto, ResultModel } from '@/types';

export const checkoutHealthApi = (apiClient: AxiosInstance) => ({
    async fetchCheckoutHealth(): Promise<ResultModel<CheckoutHealthDto>> {
        const { data } = await apiClient.get<ResultModel<CheckoutHealthDto>>('/api/checkout-health');
        return data;
    },
});
