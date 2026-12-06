import { apiClient } from '@/api/apiClient';
import { productsApi } from '@/api/productsApi';
import { cartApi } from '@/api/cartApi';
import { couponsApi } from '@/api/couponsApi';
import { createChatApi } from '@/api/chat';
import { ordersApi } from '@/api/ordersApi';
import { checkoutHealthApi } from '@/api/checkoutHealthApi';
import { settingsApi } from '@/api/settingsApi';

// Built once for the whole app, on the one shared client, so every component sees the same
// objects and every request goes through the same 401 handling.
const api = {
    products: productsApi(apiClient),
    cart: cartApi(apiClient),
    coupons: couponsApi(apiClient),
    chat: createChatApi(apiClient),
    orders: ordersApi(apiClient),
    checkoutHealth: checkoutHealthApi(apiClient),
    settings: settingsApi(apiClient),
};

/** The API services. The object is module-level, so it is stable across renders. */
export function useApi() {
    return api;
}
