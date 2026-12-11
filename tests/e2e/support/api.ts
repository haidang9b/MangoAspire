import { readFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { request, type APIRequestContext, type APIResponse } from '@playwright/test';
import { accounts, env, sessionStoragePath, type Role } from './env';

export interface ResultModel<T> {
    data: T;
    isError: boolean;
    errorMessage?: string;
}

export interface CheckoutHealth {
    checkedOut: number;
    orderCreated: number;
    stockReserved: number;
    paymentSucceeded: number;
    inProgress: number;
    failedAtStockReservation: number;
    failedAtPayment: number;
    failedAtUnknownStep: number;
    failedByTimeout: number;
}

export interface Product {
    id: string;
    name: string;
    price: number;
    stock: number;
}

interface PagedProducts {
    data: Product[];
}

interface CartDetail {
    id: string;
    productId: string;
    count: number;
}

interface Cart {
    cartDetails: CartDetail[];
}

interface OidcUser {
    access_token: string;
    profile: { sub: string };
}

/** The SPA's sessionStorage for this role, saved during setup. */
export function savedSessionStorage(role: Role): Record<string, string> {
    return JSON.parse(readFileSync(sessionStoragePath(role), 'utf8')) as Record<string, string>;
}

/** The OIDC user the SPA stored for this role during setup. */
export function oidcUser(role: Role): OidcUser {
    const entry = Object.entries(savedSessionStorage(role)).find(([name]) => name.startsWith('oidc.user:'));
    if (!entry) throw new Error(`No OIDC session for ${role}; the setup project must run first.`);
    return JSON.parse(entry[1]) as OidcUser;
}

async function json<T>(response: APIResponse, what: string): Promise<T> {
    if (!response.ok()) throw new Error(`${what} failed: ${response.status()} ${await response.text()}`);
    return (await response.json()) as T;
}

export async function getCheckoutHealth(admin: APIRequestContext): Promise<CheckoutHealth> {
    const result = await json<ResultModel<CheckoutHealth>>(await admin.get('/api/checkout-health'), 'GET /api/checkout-health');
    return result.data;
}

/** A product with at least `minStock` units, for tests that check out more than once. */
export async function findProductInStock(api: APIRequestContext, minStock = 1): Promise<Product> {
    const result = await json<ResultModel<PagedProducts>>(
        await api.get('/api/products', { params: { pageIndex: 1, pageSize: 20 } }), 'GET /api/products');
    const product = result.data.data.find(p => p.stock >= minStock);
    if (!product) throw new Error('No product in stock to check out.');
    return product;
}

/** The customer's cart lines; empty when they have no cart. */
export async function getCartLines(customer: APIRequestContext, role: Role): Promise<CartDetail[]> {
    const cart = await customer.get(`/api/carts/${oidcUser(role).profile.sub}`);
    if (!cart.ok()) return [];
    const body = (await cart.json()) as ResultModel<Cart | null>;
    return body.data?.cartDetails ?? [];
}

interface OrderSummary {
    id: string;
}

interface PagedOrders {
    data: OrderSummary[];
}

export interface OrderLine {
    id: string;
    productId: string;
    /** Null on a line stored without product details (BUG-ORDER-001). */
    productName: string | null;
    price: number;
    count: number;
}

export interface OrderDetails {
    id: string;
    status: string;
    orderTotal: number;
    discountTotal: number;
    items: OrderLine[];
}

/** The ids of the caller's 50 newest orders, newest first. */
export async function listOrderIds(customer: APIRequestContext): Promise<string[]> {
    const result = await json<ResultModel<PagedOrders>>(
        await customer.get('/api/orders', { params: { pageIndex: 1, pageSize: 50 } }), 'GET /api/orders');
    return result.data.data.map(order => order.id);
}

export async function getOrder(customer: APIRequestContext, id: string): Promise<OrderDetails> {
    return (await json<ResultModel<OrderDetails>>(await customer.get(`/api/orders/${id}`), `GET /api/orders/${id}`)).data;
}

/** `GET /api/products/{id}`: every field `PUT /api/products` needs back. */
interface ProductDetails extends Product {
    description: string;
    catalogTypeId: number | null;
    imageUrl: string;
}

/**
 * Sets a product's stock through `PUT /api/products` (the admin form's call), keeping every other
 * field. Sent without a version, so it is last-write-wins. Returns the stock it replaced.
 */
export async function setProductStock(api: APIRequestContext, productId: string, stock: number): Promise<number> {
    const current = (await json<ResultModel<ProductDetails>>(await api.get(`/api/products/${productId}`), `GET /api/products/${productId}`)).data;
    await json<ResultModel<boolean>>(await api.put('/api/products', {
        data: {
            id: current.id,
            name: current.name,
            price: current.price,
            description: current.description,
            catalogTypeId: current.catalogTypeId,
            imageUrl: current.imageUrl,
            stock,
        },
    }), 'PUT /api/products');
    return current.stock;
}

/**
 * Sets a product's price through `PUT /api/products` (the admin form's call), keeping every other
 * field. Sent without a version, so it is last-write-wins. Returns the price it replaced.
 */
export async function setProductPrice(api: APIRequestContext, productId: string, price: number): Promise<number> {
    const current = (await json<ResultModel<ProductDetails>>(await api.get(`/api/products/${productId}`), `GET /api/products/${productId}`)).data;
    await json<ResultModel<boolean>>(await api.put('/api/products', {
        data: {
            id: current.id,
            name: current.name,
            price,
            description: current.description,
            catalogTypeId: current.catalogTypeId,
            imageUrl: current.imageUrl,
            stock: current.stock,
        },
    }), 'PUT /api/products');
    return current.price;
}

/** The price the cart service shows for a product in the customer's cart; undefined when it is not there. */
export async function getCartProductPrice(customer: APIRequestContext, role: Role, productId: string): Promise<number | undefined> {
    const cart = await customer.get(`/api/carts/${oidcUser(role).profile.sub}`);
    if (!cart.ok()) return undefined;
    const body = (await cart.json()) as ResultModel<{ cartDetails: { productId: string; product: { price: number } }[] } | null>;
    return body.data?.cartDetails.find(line => line.productId === productId)?.product.price;
}

/** Removes every item; removing the last one deletes the cart, and any coupon on it, too. */
export async function emptyCart(customer: APIRequestContext, role: Role): Promise<void> {
    const userId = oidcUser(role).profile.sub;
    const cart = await customer.get(`/api/carts/${userId}`);
    if (cart.ok()) {
        const body = (await cart.json()) as ResultModel<Cart | null>;
        for (const item of body.data?.cartDetails ?? []) {
            await customer.delete(`/api/carts/item/${item.id}`);
        }
    }
}

export async function addToCart(customer: APIRequestContext, product: Product, count: number): Promise<void> {
    await json<ResultModel<boolean>>(await customer.post('/api/carts', { data: { productId: product.id, count } }), 'POST /api/carts');
}

/** Empties the cart, adds `count` of the product and checks out, as the cart page does. */
export async function checkOutThroughCart(customer: APIRequestContext, role: Role, product: Product, count: number): Promise<APIResponse> {
    await emptyCart(customer, role);
    await addToCart(customer, product, count);
    return checkOut(customer, role, product, count);
}

/** Checks out whatever the cart holds; `product` and `count` only fill the client-side totals. */
export async function checkOut(customer: APIRequestContext, role: Role, product: Product, count: number): Promise<APIResponse> {
    return customer.post('/api/carts/checkout', {
        data: {
            discountTotal: 0,
            orderTotal: Number((product.price * count).toFixed(2)),
            firstName: 'E2E',
            lastName: 'Customer',
            pickupDate: new Date(Date.now() + 86_400_000).toISOString(),
            phone: '111111111111',
            email: accounts[role].userName,
            cardNumber: '4111111111111111',
            cvv: '123',
            expiryMonthYear: '12/30',
            cartTotalItems: count,
        },
    });
}

export interface Coupon {
    id: string;
    code: string;
    discountAmount: number;
    isActive: boolean;
    minOrderAmount?: number | null;
    expiresAt?: string | null;
    maxUses?: number | null;
    maxUsesPerUser?: number | null;
    usedCount?: number | null;
}

/** BUG-COUPON-001's optional limits; omitted means none. */
export interface CouponLimits {
    minOrderAmount?: number;
    expiresAt?: string;
    maxUses?: number;
    maxUsesPerUser?: number;
}

/**
 * A code no earlier run has used: coupons cannot be deleted, so each run makes new ones.
 * Upper-case letters and digits only, as Coupons.API stores them.
 */
export function uniqueCouponCode(label: string): string {
    return `E2E${label}${Date.now().toString(36)}${Math.floor(Math.random() * 1296).toString(36)}`.toUpperCase();
}

/** The public lookup the cart and checkout use; `null` for an unknown or inactive code. */
export async function lookUpCoupon(api: APIRequestContext, code: string): Promise<Coupon | null> {
    const result = await json<ResultModel<Coupon | null>>(await api.get(`/api/coupons/${code}`), `GET /api/coupons/${code}`);
    return result.data;
}

export async function createCoupon(admin: APIRequestContext, code: string, discountAmount: number, limits: CouponLimits = {}): Promise<string> {
    const result = await json<ResultModel<string>>(
        await admin.post('/api/coupons', { data: { code, discountAmount, ...limits } }), 'POST /api/coupons');
    return result.data;
}

/** The admin list's view of one coupon, with its counted uses. */
export async function getAdminCoupon(admin: APIRequestContext, id: string): Promise<Coupon> {
    const result = await json<ResultModel<Coupon[]>>(await admin.get('/api/coupons'), 'GET /api/coupons');
    const coupon = result.data.find(c => c.id === id);
    if (!coupon) throw new Error(`Coupon ${id} is not in the admin list.`);
    return coupon;
}

/** How many lines the customer's cart holds; 0 when there is no cart. */
export async function countCartLines(customer: APIRequestContext, role: Role): Promise<number> {
    const userId = oidcUser(role).profile.sub;
    const body = await json<ResultModel<Cart | null>>(await customer.get(`/api/carts/${userId}`), `GET /api/carts/${userId}`);
    return body.data?.cartDetails.length ?? 0;
}

export async function setCouponStatus(admin: APIRequestContext, id: string, isActive: boolean): Promise<void> {
    await json<ResultModel<boolean>>(
        await admin.put(`/api/coupons/${id}/status`, { data: { isActive } }), `PUT /api/coupons/${id}/status`);
}

/**
 * Publishes the CartCheckedOutEvent that ShoppingCart.API sends on checkout, straight to the
 * broker. Needed only for cases the cart refuses up front, such as more items than in stock or a
 * zero total; everything after the cart (the saga, Orders, Products, Payments) still runs for real.
 * Each line carries the product's name and unit price, as since BUG-ORDER-001; pass
 * `withProductDetails: false` for the shape a ShoppingCart from before that fix sent.
 */
export async function publishCartCheckedOut(
    role: Role,
    product: Product,
    count: number,
    orderTotal?: number,
    { withProductDetails = true }: { withProductDetails?: boolean } = {},
): Promise<void> {
    const cartId = randomUUID();
    const line = { Id: randomUUID(), CartHeaderId: cartId, Count: count, ProductId: product.id };
    const event = {
        Id: randomUUID(),
        CreationDate: new Date().toISOString(),
        CartId: cartId,
        UserId: oidcUser(role).profile.sub,
        CouponCode: '',
        DiscountTotal: 0,
        OrderTotal: orderTotal ?? Number((product.price * count).toFixed(2)),
        FirstName: 'E2E',
        LastName: 'Customer',
        PickupDate: new Date(Date.now() + 86_400_000).toISOString(),
        Phone: '111111111111',
        Email: accounts[role].userName,
        // The event carries a payment token, never the card (SEC-PCI-001).
        PaymentToken: `tok_${randomUUID().replaceAll('-', '')}`,
        CardLast4: '1111',
        CartTotalItems: count,
        CartDetails: [withProductDetails ? { ...line, ProductName: product.name, Price: product.price } : line],
    };

    const broker = await request.newContext({
        baseURL: env.rabbitMqManagementUrl,
        httpCredentials: { username: env.rabbitMqUser, password: env.rabbitMqPassword, send: 'always' },
    });
    try {
        // Exchange = ShoppingCart.API's EventBus DomainName; routing key = the event type name.
        const result = await json<{ routed: boolean }>(await broker.post('/api/exchanges/%2F/carts.events/publish', {
            data: {
                properties: { delivery_mode: 2 },
                routing_key: 'CartCheckedOutEvent',
                payload: JSON.stringify(event),
                payload_encoding: 'string',
            },
        }), 'RabbitMQ publish');
        if (!result.routed) throw new Error('CartCheckedOutEvent was not routed: is the orchestrator subscribed?');
    } finally {
        await broker.dispose();
    }
}

// ── LOW-STOCK-001: store settings and stock levels (Products.API has no auth) ──────────────

export const reorderThresholdKey = 'inventory.reorder_threshold';
/** CHAT-SWITCH-001: the Boolean setting that turns chat with the assistant on or off. */
export const chatEnabledKey = 'chat.enabled';

export interface Setting {
    key: string;
    value: string;
    valueType: 'Text' | 'Char' | 'Integer' | 'Decimal' | 'Boolean';
}

export interface StockLevel {
    id: string;
    name: string;
    stock: number;
    isLowStock: boolean;
}

export interface StockLevels {
    reorderThreshold: number;
    products: StockLevel[];
}

export async function getSettings(api: APIRequestContext): Promise<Setting[]> {
    return (await json<ResultModel<Setting[]>>(await api.get('/api/settings'), 'GET /api/settings')).data;
}

export async function getReorderThreshold(api: APIRequestContext): Promise<Setting> {
    const setting = (await getSettings(api)).find(s => s.key === reorderThresholdKey);
    if (!setting) throw new Error(`${reorderThresholdKey} is missing: has the AddSettings migration run?`);
    return setting;
}

/** Raw PUT, so callers can assert on rejections as well as successes. */
export function putSetting(api: APIRequestContext, key: string, value: string): Promise<APIResponse> {
    return api.put('/api/settings', { data: { key, value } });
}

export async function setReorderThreshold(api: APIRequestContext, value: number | string): Promise<void> {
    await json<ResultModel<Setting>>(await putSetting(api, reorderThresholdKey, String(value)), 'PUT /api/settings');
}

export async function getStockLevels(api: APIRequestContext): Promise<StockLevels> {
    return (await json<ResultModel<StockLevels>>(await api.get('/api/products/stock-levels'), 'GET /api/products/stock-levels')).data;
}

/** The catalogue size the paged products endpoint reports, to show stock levels are not paged. */
export async function countProducts(api: APIRequestContext): Promise<number> {
    const result = await json<ResultModel<{ count: number }>>(
        await api.get('/api/products', { params: { pageIndex: 1, pageSize: 10 } }), 'GET /api/products');
    return result.data.count;
}

/** `GET /api/chat/status` as the caller; a raw response, so callers can assert on 401 as well as 200. */
export function getChatStatus(api: APIRequestContext): Promise<APIResponse> {
    return api.get('/api/chat/status');
}

/** Whether ChatAgent.App currently reports chat as on, as the signed-in caller; undefined when the call fails. */
export async function isChatEnabled(api: APIRequestContext): Promise<boolean | undefined> {
    const response = await getChatStatus(api);
    if (!response.ok()) return undefined;
    return ((await response.json()) as ResultModel<{ enabled: boolean }>).data.enabled;
}
