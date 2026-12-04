import { readFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { request, type APIRequestContext, type APIResponse } from '@playwright/test';
import { accounts, env, storageStatePath, type Role } from './env';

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
}

interface Cart {
    cartDetails: CartDetail[];
}

interface OidcUser {
    access_token: string;
    profile: { sub: string };
}

interface StorageState {
    origins: { origin: string; localStorage: { name: string; value: string }[] }[];
}

/** The OIDC user the SPA stored for this role during setup. */
export function oidcUser(role: Role): OidcUser {
    const state = JSON.parse(readFileSync(storageStatePath(role), 'utf8')) as StorageState;
    const entry = state.origins.flatMap(origin => origin.localStorage).find(item => item.name.startsWith('oidc.user:'));
    if (!entry) throw new Error(`No OIDC session for ${role}; the setup project must run first.`);
    return JSON.parse(entry.value) as OidcUser;
}

/** A request context aimed at the gateway, carrying the role's bearer token (or none). */
export function gateway(role?: Role): Promise<APIRequestContext> {
    return request.newContext({
        baseURL: env.gatewayUrl,
        ignoreHTTPSErrors: true,
        extraHTTPHeaders: role ? { Authorization: `Bearer ${oidcUser(role).access_token}` } : {},
    });
}

async function json<T>(response: APIResponse, what: string): Promise<T> {
    if (!response.ok()) throw new Error(`${what} failed: ${response.status()} ${await response.text()}`);
    return (await response.json()) as T;
}

export async function getCheckoutHealth(admin: APIRequestContext): Promise<CheckoutHealth> {
    const result = await json<ResultModel<CheckoutHealth>>(await admin.get('/api/checkout-health'), 'GET /api/checkout-health');
    return result.data;
}

export async function findProductInStock(api: APIRequestContext): Promise<Product> {
    const result = await json<ResultModel<PagedProducts>>(
        await api.get('/api/products', { params: { pageIndex: 1, pageSize: 20 } }), 'GET /api/products');
    const product = result.data.data.find(p => p.stock > 0);
    if (!product) throw new Error('No product in stock to check out.');
    return product;
}

/** Empties the cart, adds `count` of the product and checks out, as the cart page does. */
export async function checkOutThroughCart(customer: APIRequestContext, role: Role, product: Product, count: number): Promise<APIResponse> {
    const userId = oidcUser(role).profile.sub;
    const cart = await customer.get(`/api/carts/${userId}`);
    if (cart.ok()) {
        const body = (await cart.json()) as ResultModel<Cart | null>;
        for (const item of body.data?.cartDetails ?? []) {
            await customer.delete(`/api/carts/item/${item.id}`);
        }
    }

    await json<ResultModel<boolean>>(await customer.post('/api/carts', { data: { productId: product.id, count } }), 'POST /api/carts');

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

/**
 * Publishes the CartCheckedOutEvent that ShoppingCart.API sends on checkout, straight to the
 * broker. Needed only for cases the cart refuses up front, such as more items than in stock;
 * everything after the cart (the saga, Orders, Products, Payments) still runs for real.
 */
export async function publishCartCheckedOut(role: Role, product: Product, count: number): Promise<void> {
    const cartId = randomUUID();
    const event = {
        Id: randomUUID(),
        CreationDate: new Date().toISOString(),
        CartId: cartId,
        UserId: oidcUser(role).profile.sub,
        CouponCode: '',
        DiscountTotal: 0,
        OrderTotal: Number((product.price * count).toFixed(2)),
        FirstName: 'E2E',
        LastName: 'Customer',
        PickupDate: new Date(Date.now() + 86_400_000).toISOString(),
        Phone: '111111111111',
        Email: accounts[role].userName,
        CardNumber: '4111111111111111',
        CVV: '123',
        ExpiryMonthYear: '12/30',
        CartTotalItems: count,
        CartDetails: [{ Id: randomUUID(), CartHeaderId: cartId, Count: count, ProductId: product.id }],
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
