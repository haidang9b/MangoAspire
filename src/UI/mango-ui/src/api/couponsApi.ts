import type { AxiosInstance } from 'axios';
import type { ResultModel, Coupon } from '@/types';

/**
 * A coupon's terms: the discount and its limits. A null limit means none. Create and update both
 * send every term, so an edit replaces them together and never clears one by leaving it out.
 */
export interface CouponTerms {
    discountAmount: number;
    minOrderAmount: number | null;
    /** UTC, ISO 8601. */
    expiresAt: string | null;
    maxUses: number | null;
    maxUsesPerUser: number | null;
}

export interface CreateCouponRequest extends CouponTerms {
    code: string;
}

/**
 * The code is not editable: carts hold it, so a rename would break them at checkout. The active
 * flag has its own call, so an edit never writes back a status this page may have loaded stale.
 */
export type UpdateCouponRequest = CouponTerms;

export const couponsApi = (apiClient: AxiosInstance) => ({
    async fetchCoupon(couponCode: string): Promise<ResultModel<Coupon>> {
        const { data } = await apiClient.get<ResultModel<Coupon>>(`/api/coupons/${encodeURIComponent(couponCode)}`);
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
        const { data } = await apiClient.put<ResultModel<boolean>>(`/api/coupons/${encodeURIComponent(id)}`, payload);
        return data;
    },

    async setCouponStatus(id: string, isActive: boolean): Promise<ResultModel<boolean>> {
        const { data } = await apiClient.put<ResultModel<boolean>>(`/api/coupons/${encodeURIComponent(id)}/status`, { isActive });
        return data;
    },
});
