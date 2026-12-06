import type { Page, Request } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { env, storageStatePath } from '../support/env';
import { addToCart, emptyCart, findProductInStock, oidcUser } from '../support/api';

// SPA-DEBT-001: specs/spa-code-quality/acceptance-criteria.md
//
// The gateway and the identity provider are other origins than the SPA, so every faked response
// carries the SPA's origin in access-control-allow-origin for the page to read it. Playwright answers
// the CORS preflight of an intercepted request itself (204), so route handlers never see OPTIONS.

const spaOrigin = new URL(env.spaUrl).origin;
const gatewayOrigin = new URL(env.gatewayUrl).origin;
const cors = { 'access-control-allow-origin': spaOrigin };

const isGatewayApi = (url: URL) => url.origin === gatewayOrigin && url.pathname.startsWith('/api/');

/**
 * Makes the gateway answer 401 to every API call that carries `token`, as it would an expired or
 * revoked one. Calls with any other token, or none, go through. Returns how many were refused.
 */
async function rejectTokenAtGateway(page: Page, token: string): Promise<{ count: number }> {
    const rejected = { count: 0 };
    await page.route(isGatewayApi, async route => {
        if (await route.request().headerValue('authorization') === `Bearer ${token}`) {
            rejected.count++;
            await route.fulfill({ status: 401, headers: cors });
            return;
        }
        await route.continue();
    });
    return rejected;
}

const isRefreshTokenRequest = (request: Request) =>
    request.method() === 'POST'
    && new URL(request.url()).pathname.endsWith('/connect/token')
    && (request.postData() ?? '').includes('grant_type=refresh_token');

/** Collects the refresh-token requests the page sends to the identity provider. */
function recordRefreshTokenRequests(page: Page): Request[] {
    const requests: Request[] = [];
    page.on('request', request => { if (isRefreshTokenRequest(request)) requests.push(request); });
    return requests;
}

async function switchToVietnamese(page: Page): Promise<void> {
    await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');
    await expect(page.getByRole('combobox', { name: 'Ngôn ngữ' })).toBeVisible();
}

test.describe('one renewal for the whole app (AC-1, AC-3, AC-18, AC-19)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('parallel 401s renew the session once and retry every call', async ({ page }) => {
        const startToken = oidcUser('customer').access_token;
        const rejected = await rejectTokenAtGateway(page, startToken);
        const renewals = recordRefreshTokenRequests(page);

        // The catalogue page loads products and categories at once, both with the starting token.
        await page.goto('/');

        await expect(page.locator('.product-card').first()).toBeVisible();
        await expect(page.locator('.filter-chip').nth(1)).toBeVisible();
        expect(rejected.count, 'calls refused with the starting token').toBeGreaterThanOrEqual(2);
        expect(renewals, 'refresh-token requests').toHaveLength(1);
    });

    test('a refused renewal signs the tab out and leaves it on the page', async ({ page }) => {
        const startToken = oidcUser('customer').access_token;
        await rejectTokenAtGateway(page, startToken);
        const renewals = recordRefreshTokenRequests(page);
        // The identity provider refuses the refresh token, as it does an expired or revoked one.
        await page.route(url => url.pathname.endsWith('/connect/token'), async route => {
            if (!isRefreshTokenRequest(route.request())) {
                await route.continue();
                return;
            }
            await route.fulfill({
                status: 400,
                headers: cors,
                contentType: 'application/json',
                body: JSON.stringify({ error: 'invalid_grant' }),
            });
        });

        await page.goto('/');

        // Signed out in place: no sign-in redirect, and no stored user left behind. The user is
        // removed before the shared renewal settles, so no waiting request resends the refused token.
        await expect(page.locator('nav.navbar').getByRole('button', { name: 'Login', exact: true })).toBeVisible();
        expect(renewals, 'refresh-token requests').toHaveLength(1);
        expect(new URL(page.url()).origin).toBe(spaOrigin);
        expect(new URL(page.url()).pathname).toBe('/');
        const storedUsers = await page.evaluate(() => Object.keys(window.sessionStorage).filter(key => key.startsWith('oidc.user:')));
        expect(storedUsers).toEqual([]);
    });

    test('an API that refuses every token gets one renewal, not a loop', async ({ page }) => {
        // Every gateway call answers 401, whatever the token, as an API with a wrong audience would.
        let cartCalls = 0;
        await page.route(isGatewayApi, async route => {
            if (new URL(route.request().url()).pathname.startsWith('/api/carts/')) cartCalls++;
            await route.fulfill({ status: 401, headers: cors });
        });
        const renewals = recordRefreshTokenRequests(page);

        await page.goto('/');

        await expect(page.locator('.products-page__error')).toBeVisible();
        // The renewal re-renders the auth state, so the cart is fetched again with the new token and
        // refused again; that 401 must not start another renewal.
        await expect.poll(() => cartCalls).toBeGreaterThanOrEqual(2);
        // Room for a second refresh-token request to show up, which must not happen.
        await page.waitForTimeout(2_000);
        expect(renewals, 'refresh-token requests').toHaveLength(1);
    });
});

test.describe('chat placeholder (AC-11)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('the chat input asks for a message, in English and in Vietnamese', async ({ page }) => {
        await page.goto('/');

        await page.getByTitle('Chat with Assistant').click();
        await expect(page.getByPlaceholder('Type your message...')).toBeVisible();

        await switchToVietnamese(page);
        await expect(page.getByPlaceholder('Nhập tin nhắn...')).toBeVisible();
        await expect(page.getByPlaceholder('Thêm')).toHaveCount(0);
    });
});

test.describe('Vietnamese on the main screens (AC-14)', () => {
    test.describe('as a customer', () => {
        test.use({ storageState: storageStatePath('customer') });

        test('catalogue, product, cart, checkout, orders and chat', async ({ page, gateway }) => {
            const customer = await gateway('customer');
            const product = await findProductInStock(customer);
            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);

            try {
                await page.goto('/');
                await expect(page.locator('.product-card').first()).toBeVisible();
                // The language is not kept across a reload, so from here on the test moves by links.
                await switchToVietnamese(page);

                // Catalogue and pagination
                await expect(page.locator('.products-page__count')).toHaveText(/^\d+ sản phẩm$/);
                await expect(page.locator('.pagination-info')).toHaveText(/^Trang 1\/\d+$/);
                await expect(page.locator('label[for="page-size"]')).toHaveText('Hiển thị:');
                await expect(page.getByPlaceholder('Tìm kiếm sản phẩm...')).toBeVisible();

                // Product details
                await page.locator('.product-card').first().getByRole('link', { name: 'Chi tiết' }).click();
                await expect(page.getByRole('link', { name: '← Quay lại sản phẩm' })).toBeVisible();
                await expect(page.getByRole('button', { name: 'Thêm vào giỏ' })).toBeVisible();

                // Cart
                await page.locator('.navbar__cart').click();
                await expect(page.getByRole('heading', { name: 'Giỏ hàng của bạn' })).toBeVisible();
                await expect(page.getByPlaceholder('Nhập mã giảm giá')).toBeVisible();
                await expect(page.getByRole('button', { name: 'Áp dụng' })).toBeVisible();

                // Checkout: submitted empty, so validation stops it and no order is placed.
                await page.getByRole('link', { name: 'Tiến hành thanh toán' }).click();
                await expect(page.getByRole('heading', { name: 'Thông tin cá nhân' })).toBeVisible();
                await page.getByRole('button', { name: 'Đặt hàng' }).click();
                await expect(page.locator('.error-msg', { hasText: 'Bắt buộc' }).first()).toBeVisible();
                await expect(page).toHaveURL(/\/checkout$/);

                // Orders
                await page.locator('nav.navbar').getByRole('link', { name: 'Đơn hàng' }).click();
                await expect(page.getByRole('heading', { name: 'Đơn hàng của bạn' })).toBeVisible();
                await expect(page.getByText('Theo dõi và quản lý lịch sử đơn hàng')).toBeVisible();

                // Chat window
                await page.getByTitle('Trò chuyện với trợ lý').click();
                await expect(page.getByRole('heading', { name: 'Trợ lý Mango' })).toBeVisible();
                await expect(page.locator('.chat-header__status')).toHaveText('Trực tuyến');
            } finally {
                await emptyCart(customer, 'customer');
            }
        });
    });

    test.describe('as an admin', () => {
        test.use({ storageState: storageStatePath('admin') });

        test('product list and form, with no raw keys', async ({ page }) => {
            await page.goto('/admin/products');
            await expect(page.locator('.admin-page__title')).toBeVisible();
            await switchToVietnamese(page);

            await expect(page.locator('.admin-page__subtitle')).toHaveText(/^Tổng cộng \d+ sản phẩm$/);
            await expect(page.getByRole('columnheader', { name: 'Hình ảnh' })).toBeVisible();
            await expect(page.getByRole('columnheader', { name: 'Tồn kho' })).toBeVisible();
            await expect(page.getByRole('columnheader', { name: 'Thao tác' })).toBeVisible();

            await page.getByRole('button', { name: '+ Tạo sản phẩm' }).click();
            const modal = page.locator('.modal');
            await expect(modal.getByLabel('Tên *')).toBeVisible();
            await expect(modal.getByLabel('Tồn kho *')).toBeVisible();
            await expect(modal.getByLabel('URL hình ảnh *')).toBeVisible();
            await expect(modal.getByLabel('Mô tả *')).toBeVisible();
            await expect(modal.locator('#pm-type option').first()).toHaveText('— Chọn —');
            // A missing key renders as the key itself, e.g. "admin.stock".
            await expect(modal).not.toContainText(/\b(admin|common|products)\.[a-zA-Z]/);
            await modal.getByRole('button', { name: 'Hủy' }).click();
        });
    });
});

test.describe('app-wide error boundary (AC-10)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('a render error outside the routes shows a reload page instead of a blank one', async ({ page }) => {
        // The navbar renders the user's given_name. An object there makes React throw while
        // rendering the navbar, which sits outside every route's boundary.
        await page.route(url => url.pathname.endsWith('/connect/userinfo'), async route => {
            const response = await route.fetch();
            const claims = (await response.json()) as Record<string, unknown>;
            // A fresh response rather than the fetched one's headers, which may describe an encoded body.
            await route.fulfill({ status: response.status(), headers: cors, json: { ...claims, given_name: { not: 'text' } } });
        });

        await page.goto('/');

        await expect(page.getByRole('alert')).toContainText('Something went wrong. Reload the page to try again.');
        await expect(page.getByRole('button', { name: 'Reload' })).toBeVisible();
        await expect(page.locator('nav.navbar')).toHaveCount(0);
    });
});
