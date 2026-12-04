export const ROUTES = {
    HOME: '/',
    CART: '/cart',
    PRODUCT_DETAILS: '/product/:id',
    CHECKOUT: '/checkout',
    CONFIRMATION: '/confirmation',
    ORDERS: '/orders',
    ORDER_DETAILS: '/orders/:id',
    ADMIN_PRODUCTS: '/admin/products',
    ADMIN_INVENTORY: '/admin/inventory',
    ADMIN_SETTINGS: '/admin/settings',
    CALLBACK: '/callback',
    SILENT_CALLBACK: '/silent-callback',
} as const;
