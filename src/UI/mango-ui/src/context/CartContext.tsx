import {
    useEffect,
    useMemo,
    useState,
    useCallback,
    type ReactNode,
} from 'react';
import { useTranslation } from 'react-i18next';
import type { Cart } from '@/types';
import { useApi, useAuth } from '@/hooks';
import { CartContext } from './CartContextObject';

export function CartProvider({ children }: { children: ReactNode }) {
    const { user } = useAuth();
    // Every token renewal replaces the user object; only a different user needs another cart.
    const userId = user?.profile.sub;
    const api = useApi();
    const { cart: cartService } = api;
    const [cart, setCart] = useState<Cart | null>(null);
    const [isLoading, setIsLoading] = useState(false);
    const { t } = useTranslation();
    const [loadFailed, setLoadFailed] = useState(false);
    const [tick, setTick] = useState(0);

    const refresh = useCallback(() => setTick((t) => t + 1), []);

    useEffect(() => {
        if (!userId) {
            setCart(null);
            return;
        }

        let cancelled = false;
        const load = async () => {
            setIsLoading(true);
            setLoadFailed(false);
            try {
                const result = await cartService.fetchCart(userId);
                if (cancelled) return;

                if (!result.isError && result.data) {
                    const cartData = result.data;
                    let discountTotal = 0;

                    if (cartData.cartHeader.couponCode) {
                        try {
                            const couponResult = await api.coupons.fetchCoupon(cartData.cartHeader.couponCode);
                            if (!couponResult.isError && couponResult.data) {
                                discountTotal = couponResult.data.discountAmount;
                            }
                        } catch {
                            // Non-fatal: coupon might be invalid or service down
                        }
                        // A newer load (a page's refresh) may have started meanwhile; its cart wins.
                        if (cancelled) return;
                    }

                    let orderTotal = 0;
                    cartData.cartDetails.forEach((item) => {
                        if (item.product) {
                            orderTotal += item.product.price * item.count;
                        }
                    });

                    // Match MVC logic: orderTotal = sum - discount
                    cartData.cartHeader.discountTotal = discountTotal;
                    cartData.cartHeader.orderTotal = orderTotal - discountTotal;

                    setCart(cartData);
                } else {
                    setCart(null);
                }
            } catch {
                if (!cancelled) setLoadFailed(true);
            } finally {
                if (!cancelled) setIsLoading(false);
            }
        };

        load();
        return () => {
            cancelled = true;
        };
    }, [userId, tick, api, cartService]);

    const handleAddToCart = useCallback(async (productId: string, count: number) => {
        try {
            const result = await cartService.addToCart({ productId, count, couponCode: '' });
            if (!result.isError && result.data) {
                refresh();
                return true;
            }
            return false;
        } catch {
            return false;
        }
    }, [cartService, refresh]);

    const handleRemoveItem = useCallback(async (cartDetailsId: string) => {
        try {
            const result = await cartService.removeFromCart(cartDetailsId);
            if (!result.isError && result.data) {
                refresh();
                return true;
            }
            return false;
        } catch {
            return false;
        }
    }, [cartService, refresh]);

    const handleApplyCoupon = useCallback(async (couponCode: string) => {
        try {
            const result = await cartService.applyCoupon({ couponCode });
            if (!result.isError && result.data) {
                refresh();
                return true;
            }
            return false;
        } catch {
            return false;
        }
    }, [cartService, refresh]);

    const handleRemoveCoupon = useCallback(async () => {
        try {
            const result = await cartService.removeCoupon();
            if (!result.isError && result.data) {
                refresh();
                return true;
            }
            return false;
        } catch {
            return false;
        }
    }, [cartService, refresh]);

    const cartCount = cart?.cartDetails.reduce((acc, item) => acc + item.count, 0) ?? 0;
    const error = loadFailed ? t('cart.loadFailed') : null;

    // One object per cart change, so consumers skip the renders of auth changes that keep the user.
    const value = useMemo(() => ({
        cart,
        isLoading,
        error,
        addToCart: handleAddToCart,
        removeItem: handleRemoveItem,
        applyCoupon: handleApplyCoupon,
        removeCoupon: handleRemoveCoupon,
        refresh,
        cartCount,
    }), [cart, isLoading, error, handleAddToCart, handleRemoveItem, handleApplyCoupon, handleRemoveCoupon, refresh, cartCount]);

    return (
        <CartContext.Provider value={value}>
            {children}
        </CartContext.Provider>
    );
}
