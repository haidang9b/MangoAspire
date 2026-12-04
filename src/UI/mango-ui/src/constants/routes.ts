export const ROUTES = {
    HOME: '/',
    CART: '/cart',
    PRODUCT_DETAILS: '/product/:id',
    CHECKOUT: '/checkout',
    CONFIRMATION: '/confirmation',
    ORDERS: '/orders',
    ORDER_DETAILS: '/orders/:id',
    ADMIN_PRODUCTS: '/admin/products',
    ADMIN_COUPONS: '/admin/coupons',
    ADMIN_CHECKOUT_HEALTH: '/admin/checkout-health',
    CALLBACK: '/callback',
    SILENT_CALLBACK: '/silent-callback',
} as const;
