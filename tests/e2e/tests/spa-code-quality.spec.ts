import type { Page, Request, Route } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { accounts, env, storageStatePath } from '../support/env';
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
 * revoked one. Calls with any other token, or none, go through. Returns the refused paths.
 */
async function rejectTokenAtGateway(page: Page, token: string): Promise<string[]> {
    const rejected: string[] = [];
    await page.route(isGatewayApi, async route => {
        if (await route.request().headerValue('authorization') === `Bearer ${token}`) {
            rejected.push(new URL(route.request().url()).pathname);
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

/** Answers refresh-token grants with `respond`; other token requests (a sign-in's code exchange) go through. */
async function onRefreshToken(page: Page, respond: (route: Route) => Promise<void>): Promise<void> {
    await page.route(url => url.pathname.endsWith('/connect/token'), async route => {
        if (isRefreshTokenRequest(route.request())) await respond(route);
        else await route.continue();
    });
}

const refusal = (error: string) => ({
    status: 400,
    headers: cors,
    contentType: 'application/json',
    body: JSON.stringify({ error }),
});

const storedUsers = (page: Page) =>
    page.evaluate(() => Object.keys(window.sessionStorage).filter(key => key.startsWith('oidc.user:')));

/**
 * Signs the customer in through the login form, in this test's own empty context, and returns the
 * access token the tab starts with. Tests whose renewal really redeems the refresh token use this
 * instead of the saved session: OpenIddict rotates refresh tokens and treats a second redemption of
 * the one every spec shares as a replay, which revokes it.
 */
async function signInAsCustomer(page: Page): Promise<string> {
    await page.goto('/');
    await page.getByRole('button', { name: /login/i }).click();
    await page.locator('#Username').fill(accounts.customer.userName);
    await page.locator('#Password').fill(accounts.customer.password);
    await page.locator('button[value="login"]').click();
    await expect(page.getByRole('button', { name: /logout/i })).toBeVisible({ timeout: 60_000 });
    return page.evaluate(() => {
        const key = Object.keys(window.sessionStorage).find(name => name.startsWith('oidc.user:'));
        if (!key) throw new Error('No stored OIDC user after signing in.');
        return (JSON.parse(window.sessionStorage.getItem(key) ?? '{}') as { access_token: string }).access_token;
    });
}

async function switchToVietnamese(page: Page): Promise<void> {
    await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');
    await expect(page.getByRole('combobox', { name: 'Ngôn ngữ' })).toBeVisible();
}

/** Client-side navigation, as a link would do, so the selected language survives (a reload resets it). */
async function navigateInApp(page: Page, path: string): Promise<void> {
    await page.evaluate(to => {
        window.history.pushState({}, '', to);
        window.dispatchEvent(new PopStateEvent('popstate'));
    }, path);
}

/**
 * After a renewal that failed without ending the session: the user is still signed in, and the
 * cart's request, refused with the same token after the failure, did not start a second refresh.
 */
async function expectSessionKeptAfterOneRefresh(page: Page, rejected: string[], renewals: Request[]): Promise<void> {
    await expect(page.locator('.products-page__error')).toBeVisible();
    await expect.poll(() => rejected.some(path => path.startsWith('/api/carts/'))).toBe(true);
    // Room for a second refresh-token request to show up, which must not happen.
    await page.waitForTimeout(1_000);
    const navbar = page.locator('nav.navbar');
    await expect(navbar.getByRole('button', { name: 'Logout', exact: true })).toBeVisible();
    await expect(navbar.getByRole('button', { name: 'Login', exact: true })).toHaveCount(0);
    expect(await storedUsers(page)).toHaveLength(1);
    expect(renewals, 'refresh-token requests').toHaveLength(1);
}

test.describe('one renewal for the whole app, each test on its own sign-in (AC-1, AC-2, AC-18)', () => {
    test('parallel 401s renew the session once and retry every call', async ({ page }) => {
        const startToken = await signInAsCustomer(page);
        const rejected = await rejectTokenAtGateway(page, startToken);
        const renewals = recordRefreshTokenRequests(page);

        // The catalogue page loads products and categories at once, both with the starting token.
        await page.reload();

        await expect(page.locator('.product-card').first()).toBeVisible();
        await expect(page.locator('.filter-chip').nth(1)).toBeVisible();
        expect(rejected.length, 'calls refused with the starting token').toBeGreaterThanOrEqual(2);
        expect(renewals, 'refresh-token requests').toHaveLength(1);
    });

    test('the automatic renewal and in-flight 401s share one refresh request', async ({ page }) => {
        const startToken = await signInAsCustomer(page);
        // The stored token now "expires" in 62 s. oidc-client-ts raises accessTokenExpiring 60 s
        // before expiry, so after the reload its automatic renewal starts within about 2 s.
        await page.evaluate(() => {
            const key = Object.keys(window.sessionStorage).find(name => name.startsWith('oidc.user:'));
            if (!key) throw new Error('No stored OIDC user.');
            const user = JSON.parse(window.sessionStorage.getItem(key) ?? '{}') as { expires_at: number };
            user.expires_at = Math.floor(Date.now() / 1000) + 62;
            window.sessionStorage.setItem(key, JSON.stringify(user));
        });

        const renewals: Request[] = [];
        let timerRenewalSent = () => {};
        const timerRenewal = new Promise<void>(resolve => { timerRenewalSent = resolve; });
        page.on('request', request => {
            if (!isRefreshTokenRequest(request)) return;
            renewals.push(request);
            timerRenewalSent();
        });
        // The gateway refuses the starting token, but holds each 401 until a refresh request has
        // gone out. None can come from a 401 before then, so it is the timer's.
        let refusedDuringRenewal = 0;
        await page.route(isGatewayApi, async route => {
            if (await route.request().headerValue('authorization') === `Bearer ${startToken}`) {
                await timerRenewal;
                refusedDuringRenewal++;
                await route.fulfill({ status: 401, headers: cors });
                return;
            }
            await route.continue();
        });
        // Keeps the timer's renewal running for 3 s, so the released 401s arrive while it runs.
        await onRefreshToken(page, async route => {
            await new Promise(resolve => setTimeout(resolve, 3_000));
            await route.continue();
        });

        await page.reload();

        await expect(page.locator('.product-card').first()).toBeVisible();
        expect(refusedDuringRenewal, '401s that arrived during the timer\'s renewal').toBeGreaterThanOrEqual(1);
        expect(renewals, 'refresh-token requests').toHaveLength(1);
    });

    test('an API that refuses every token gets one renewal, not a loop', async ({ page }) => {
        await signInAsCustomer(page);
        // Every gateway call answers 401, whatever the token, as an API with a wrong audience would.
        let cartCalls = 0;
        await page.route(isGatewayApi, async route => {
            if (new URL(route.request().url()).pathname.startsWith('/api/carts/')) cartCalls++;
            await route.fulfill({ status: 401, headers: cors });
        });
        const renewals = recordRefreshTokenRequests(page);

        await page.reload();

        await expect(page.locator('.products-page__error')).toBeVisible();
        // The renewal re-renders the auth state, so the cart is fetched again with the new token and
        // refused again; that 401 must not start another renewal.
        await expect.poll(() => cartCalls).toBeGreaterThanOrEqual(2);
        // Room for a second refresh-token request to show up, which must not happen.
        await page.waitForTimeout(2_000);
        expect(renewals, 'refresh-token requests').toHaveLength(1);
    });
});

test.describe('a refused renewal ends the session (AC-3, AC-19)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('a refused renewal signs the tab out and leaves it on the page', async ({ page }) => {
        const startToken = oidcUser('customer').access_token;
        await rejectTokenAtGateway(page, startToken);
        const renewals = recordRefreshTokenRequests(page);
        // The identity provider refuses the refresh token, as it does an expired or revoked one.
        await onRefreshToken(page, route => route.fulfill(refusal('invalid_grant')));

        await page.goto('/');

        // Signed out in place: no sign-in redirect, and no stored user left behind. The user is
        // removed before the shared renewal settles, so no waiting request resends the refused token.
        await expect(page.locator('nav.navbar').getByRole('button', { name: 'Login', exact: true })).toBeVisible();
        expect(renewals, 'refresh-token requests').toHaveLength(1);
        expect(new URL(page.url()).origin).toBe(spaOrigin);
        expect(new URL(page.url()).pathname).toBe('/');
        expect(await storedUsers(page)).toEqual([]);
    });

    test('a refused renewal on a protected page signs in again and comes back to it', async ({ page }) => {
        await rejectTokenAtGateway(page, oidcUser('customer').access_token);
        await onRefreshToken(page, route => route.fulfill(refusal('invalid_grant')));
        // Waits on the request, not on a navigation: the guard's sign-in redirect aborts the /orders
        // load (and the dev build's StrictMode starts that redirect twice, aborting the first), and
        // an aborted navigation fails a navigation wait.
        const backFromSignIn = page.waitForRequest(
            request => request.url().startsWith(`${spaOrigin}/callback?`), { timeout: 30_000 });

        await page.goto('/orders', { waitUntil: 'commit' });

        // The guard signs in again (silently, through the identity provider's session cookie) and
        // returns to /orders, where the new token, which the gateway accepts, loads the orders.
        await backFromSignIn;
        await expect(page).toHaveURL(/\/orders$/, { timeout: 30_000 });
        await expect(page.getByRole('heading', { name: 'Your Orders' })).toBeVisible();
        await expect(page.locator('.error-banner')).toHaveCount(0);
    });
});

test.describe('a renewal that fails without ending the session (AC-4, AC-19)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('an unreachable identity provider keeps the session and is tried once', async ({ page }) => {
        const rejected = await rejectTokenAtGateway(page, oidcUser('customer').access_token);
        const renewals = recordRefreshTokenRequests(page);
        await onRefreshToken(page, route => route.abort('failed'));

        await page.goto('/');

        await expectSessionKeptAfterOneRefresh(page, rejected, renewals);
    });

    const failures = [
        ['a 503', { status: 503, headers: cors, body: '' }],
        ['server_error', refusal('server_error')],
        ['temporarily_unavailable', refusal('temporarily_unavailable')],
    ] as const;

    for (const [name, response] of failures) {
        test(`${name} from the token endpoint keeps the session and is tried once`, async ({ page }) => {
            const rejected = await rejectTokenAtGateway(page, oidcUser('customer').access_token);
            const renewals = recordRefreshTokenRequests(page);
            await onRefreshToken(page, route => route.fulfill(response));

            await page.goto('/');

            await expectSessionKeptAfterOneRefresh(page, rejected, renewals);
        });
    }
});

test.describe('chat renewal, on its own sign-in (AC-8)', () => {
    test('a chat message refused with 401 is sent once more after one renewal', async ({ page }) => {
        await signInAsCustomer(page);
        const renewals = recordRefreshTokenRequests(page);
        const sentWith: (string | null)[] = [];
        await page.route(url => url.origin === gatewayOrigin && url.pathname === '/api/chat', async route => {
            sentWith.push(await route.request().headerValue('authorization'));
            if (sentWith.length === 1) {
                await route.fulfill({ status: 401, headers: cors });
                return;
            }
            // A canned streamed reply (one NDJSON line), so the test does not need the language model.
            await route.fulfill({
                status: 200,
                headers: cors,
                contentType: 'application/x-ndjson',
                body: `${JSON.stringify({ content: 'Hello from the e2e test' })}\n`,
            });
        });

        await page.getByTitle('Chat with Assistant').click();
        await page.getByPlaceholder('Type your message...').fill('Hi');
        await page.locator('.chat-input-area button[type="submit"]').click();

        // By text, not position: the chat history (real, possibly with earlier replies) loads in parallel.
        await expect(page.locator('.chat-msg--assistant .chat-msg__bubble', { hasText: 'Hello from the e2e test' })).toBeVisible();
        expect(sentWith, 'chat requests').toHaveLength(2);
        expect(sentWith[1], 'the retry carries the renewed token').not.toBe(sentWith[0]);
        expect(renewals, 'refresh-token requests').toHaveLength(1);
    });
});

test.describe('error text follows the language (AC-21)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('a page that failed to load shows its error in the selected language', async ({ page }) => {
        // The orders call never gets an answer, as when the gateway is down.
        await page.route(url => isGatewayApi(url) && url.pathname.startsWith('/api/orders'), route => route.abort('failed'));

        await page.goto('/orders');

        const banner = page.locator('.error-banner');
        await expect(banner).toHaveText('Could not connect to the server.');
        await switchToVietnamese(page);
        await expect(banner).toHaveText('Không thể kết nối tới máy chủ.');
    });
});

test.describe('loading what a page or window opens with (CI-GATE-001)', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('opening the chat loads the history once, and reopening it keeps what is there', async ({ page }) => {
        let historyRequests = 0;
        await page.route(url => url.origin === gatewayOrigin && url.pathname === '/api/chat-histories', async route => {
            historyRequests++;
            const message = { id: 'e2e-1', role: 'Assistant', content: 'Earlier reply from the e2e test', createdAt: new Date().toISOString() };
            await route.fulfill({ json: { data: [message], pageIndex: 1, pageSize: 20, count: 1 }, headers: cors });
        });
        const earlierReply = page.locator('.chat-msg__bubble', { hasText: 'Earlier reply from the e2e test' });

        await page.goto('/');
        await expect(page.locator('.chat-toggle-btn')).toBeVisible();
        expect(historyRequests, 'before the window opens').toBe(0);

        await page.locator('.chat-toggle-btn').click();
        await expect(earlierReply).toBeVisible();
        await page.locator('.chat-close-btn').click();
        await page.locator('.chat-toggle-btn').click();
        await expect(earlierReply).toBeVisible();

        expect(historyRequests).toBe(1);
    });

    test('opening the cart page reloads the cart', async ({ page }) => {
        const cartRequests: string[] = [];
        page.on('request', request => {
            const { origin, pathname } = new URL(request.url());
            if (request.method() === 'GET' && origin === gatewayOrigin && pathname.startsWith('/api/carts/')) cartRequests.push(pathname);
        });

        await page.goto('/');
        await expect.poll(() => cartRequests.length).toBeGreaterThan(0);
        await page.waitForLoadState('networkidle');
        const beforeOpening = cartRequests.length;

        await page.locator('a[href="/cart"]').first().click();
        await expect.poll(() => cartRequests.length).toBeGreaterThan(beforeOpening);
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

        test('catalogue, product, cart, checkout, orders, confirmation and chat', async ({ page, gateway }) => {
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

                // Confirmation: reached only after a checkout, so moved to in-app, without a reload.
                await navigateInApp(page, '/confirmation');
                await expect(page.getByRole('heading', { name: 'Đơn hàng đã được xác nhận!' })).toBeVisible();
                await expect(page.getByRole('button', { name: 'Quay lại sản phẩm' })).toBeVisible();
                await expect(page.getByRole('button', { name: 'Xem đơn hàng' })).toBeVisible();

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

        test('product list, form and delete dialog, with no raw keys', async ({ page }) => {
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

            // Delete dialog: opened and cancelled, so nothing is deleted.
            await page.locator('.admin-table tbody tr').first().locator('.action-btn--delete').click();
            await expect(modal).toContainText('Bạn có chắc chắn muốn xóa sản phẩm này?');
            await modal.getByRole('button', { name: 'Hủy' }).click();
            await expect(modal).toHaveCount(0);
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
