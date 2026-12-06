export interface Coupon {
    id: string;
    code: string;
    discountAmount: number;
    isActive: boolean;
    /** Smallest cart subtotal the coupon applies to; null means no minimum. */
    minOrderAmount?: number | null;
    /** When the coupon stops working (UTC, ISO 8601); null means never. */
    expiresAt?: string | null;
    /** Admin list only: total use limit; null means none. */
    maxUses?: number | null;
    /** Admin list only: per-customer use limit; null means none. */
    maxUsesPerUser?: number | null;
    /** Admin list only: uses counted now (uses given back after a failed checkout excluded). */
    usedCount?: number | null;
}
