import { useEffect } from 'react';
import { useCart } from './useCart';

/**
 * The cart, reloaded when the page opens. It is otherwise loaded once per sign-in, and prices, the
 * coupon or another tab may have changed it since; the server charges the cart as it is now. The
 * cart already loaded stays on screen meanwhile.
 */
export function useFreshCart() {
    const cart = useCart();
    const { refresh } = cart;

    useEffect(() => {
        refresh();
    }, [refresh]);

    return cart;
}
