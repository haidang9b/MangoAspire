import type { AxiosInstance } from 'axios';
import type { ResultModel, Coupon } from '@/types';

export interface CreateCouponRequest {
    code: string;
    discountAmount: number;
}

/**
 * The code is not editable: carts hold it, so a rename would break them at checkout. The active
 * flag has its own call, so an edit never writes back a status this page may have loaded stale.
 */
export interface UpdateCouponRequest {
    discountAmount: number;
}

export const couponsApi = (apiClient: AxiosInstance) => ({
    async fetchCoupon(couponCode: string): Promise<ResultModel<Coupon>> {
        const { data } = await apiClient.get<ResultModel<Coupon>>(`/api/coupons/${couponCode}`);
        return data;
    },

    /** Admin only: every coupon, active or not. */
    async fetchCoupons(): Promise<ResultModel<Coupon[]>> {
        const { data } = await apiClient.get<ResultModel<Coupon[]>>('/api/coupons');
        return data;
    },

    async createCoupon(payload: CreateCouponRequest): Promise<ResultModel<string>> {
        const { data } = await apiClient.post<ResultModel<string>>('/api/coupons', payload);
        return data;
    },

    async updateCoupon(id: string, payload: UpdateCouponRequest): Promise<ResultModel<boolean>> {
        const { data } = await apiClient.put<ResultModel<boolean>>(`/api/coupons/${id}`, payload);
        return data;
    },

    async setCouponStatus(id: string, isActive: boolean): Promise<ResultModel<boolean>> {
        const { data } = await apiClient.put<ResultModel<boolean>>(`/api/coupons/${id}/status`, { isActive });
        return data;
    },
});
