import { request, type APIRequestContext, type Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { env, storageStatePath } from '../support/env';
import {
    countProducts,
    getReorderThreshold,
    getStockLevels,
    oidcUser,
    putSetting,
    reorderThresholdKey,
    setReorderThreshold,
    type ResultModel,
    type Setting,
    type StockLevels,
} from '../support/api';

// LOW-STOCK-001: specs/low-stock-view/acceptance-criteria.md
//
// /api/settings and the stock levels are admin-only (stock levels since SEC-AUTH-002, OQ-3 in
// specs/token-audience/); the product list stays public.
// These tests change the store-wide reorder threshold. Each one restores the value it found, so
// the dev stack keeps whatever threshold it had before the run.

let originalThreshold: string;

test.beforeAll(async () => {
    const admin = await request.newContext({
        baseURL: env.gatewayUrl,
        ignoreHTTPSErrors: true,
        extraHTTPHeaders: { Authorization: `Bearer ${oidcUser('admin').access_token}` },
    });
    try {
        originalThreshold = (await getReorderThreshold(admin)).value;
    } finally {
        await admin.dispose();
    }
});

test.afterEach(async ({ gateway }) => {
    await setReorderThreshold(await gateway('admin'), originalThreshold);
});

/** Sets the threshold one above the lowest stock, so at least one product (never all) is low. */
async function makeSomeProductsLow(api: APIRequestContext): Promise<StockLevels> {
    const lowest = Math.min(...(await getStockLevels(api)).products.map(p => p.stock));
    await setReorderThreshold(api, lowest + 1);
    return getStockLevels(api);
}

function collectErrors(page: Page): string[] {
    const errors: string[] = [];
    page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
    page.on('pageerror', error => errors.push(error.message));
    return errors;
}

test.describe('settings and stock levels through the gateway', () => {
    for (const [method, call] of [
        ['GET', (api: APIRequestContext) => api.get('/api/settings')],
        ['PUT', (api: APIRequestContext) => putSetting(api, reorderThresholdKey, '12')],
    ] as const) {
        test(`${method} /api/settings rejects an anonymous caller with 401`, async ({ gateway }) => {
            expect((await call(await gateway())).status()).toBe(401);
        });

        test(`${method} /api/settings forbids a customer with 403`, async ({ gateway }) => {
            expect((await call(await gateway('customer'))).status()).toBe(403);
        });
    }

    test('GET /api/settings lists the reorder threshold as an Integer', async ({ gateway }) => {
        const setting = await getReorderThreshold(await gateway('admin'));
        expect(setting.valueType).toBe('Integer');
        expect(setting.value).toMatch(/^\d+$/);
    });

    test('stock levels are admin-only, cover the whole catalogue, lowest first, flagging stock strictly below the threshold', async ({ gateway }) => {
        const admin = await gateway('admin');
        const levels = await makeSomeProductsLow(admin);
        const threshold = levels.reorderThreshold;
        const anonymous = await gateway();

        expect((await anonymous.get('/api/products/stock-levels')).status()).toBe(401);
        expect((await (await gateway('customer')).get('/api/products/stock-levels')).status()).toBe(403);
        expect(await getStockLevels(admin)).toEqual(levels);
        expect(levels.products).toHaveLength(await countProducts(anonymous));
        expect(levels.products.map(p => p.isLowStock)).toEqual(levels.products.map(p => p.stock < threshold));
        expect(levels.products.some(p => p.stock === threshold - 1 && p.isLowStock)).toBe(true);
        const stocks = levels.products.map(p => p.stock);
        expect(stocks).toEqual([...stocks].sort((a, b) => a - b));
    });

    for (const value of ['-1', 'abc', '1.5']) {
        test(`PUT rejects "${value}" for the threshold with a 400 and keeps the stored value`, async ({ gateway }) => {
            const api = await gateway('admin');
            const before = (await getReorderThreshold(api)).value;

            const response = await putSetting(api, reorderThresholdKey, value);

            expect(response.status()).toBe(400);
            const body = (await response.json()) as ResultModel<string>;
            expect(body.isError).toBe(true);
            expect(body.errorMessage).toContain(reorderThresholdKey);
            expect((await getReorderThreshold(api)).value).toBe(before);
        });
    }

    test('PUT stores an integer in normalised form', async ({ gateway }) => {
        const response = await putSetting(await gateway('admin'), reorderThresholdKey, ' 007 ');

        expect(response.status()).toBe(200);
        expect(((await response.json()) as ResultModel<Setting>).data.value).toBe('7');
    });
});

test.describe('the inventory page as an admin', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('shows one bar per product, the threshold line and the low-stock count, with no console errors', async ({ page, gateway }) => {
        const errors = collectErrors(page);
        const levels = await makeSomeProductsLow(await gateway('admin'));
        const low = levels.products.filter(p => p.isLowStock).length;
        const total = levels.products.length;

        await page.goto('/admin/inventory');

        await expect(page.getByRole('heading', { name: 'Inventory' })).toBeVisible();
        await expect(page.locator('.admin-page__subtitle')).toHaveText(
            `${low} of ${total} products ${low === 1 ? 'is' : 'are'} below the reorder threshold of ${levels.reorderThreshold}.`);
        await expect(page.getByText(`Reorder at ${levels.reorderThreshold}`, { exact: true })).toBeVisible();
        const rows = page.getByRole('list', { name: 'Stock by product' }).getByRole('listitem');
        await expect(rows).toHaveCount(total);
        await expect(rows.locator('.stock-chart__name')).toHaveText(levels.products.map(p => p.name));
        await expect(rows.locator('.stock-chart__value')).toHaveText(levels.products.map(p => String(p.stock)));

        await page.screenshot({ path: test.info().outputPath('inventory.png'), fullPage: true });
        expect(errors).toEqual([]);
    });

    test('marks every low product with a warning icon and the text "Low stock", and only those', async ({ page, gateway }) => {
        const levels = await makeSomeProductsLow(await gateway('admin'));

        await page.goto('/admin/inventory');

        const rows = page.getByRole('list', { name: 'Stock by product' }).getByRole('listitem');
        await expect(rows.locator('.stock-chart__status')).toHaveText(
            levels.products.map(p => (p.isLowStock ? /^⚠\s*Low stock$/ : /^$/)));

        // The icon is decorative; the row's text is what assistive technology reads.
        const firstLow = rows.nth(levels.products.findIndex(p => p.isLowStock));
        await expect(firstLow.locator('.stock-chart__icon')).toHaveAttribute('aria-hidden', 'true');
        await expect(firstLow.locator('.stock-chart__track')).toHaveAttribute('aria-hidden', 'true');
        await expect(firstLow).toContainText('Low stock');
    });

    // The shared admin styles ship with the (lazy) products page; the inventory page must load them itself.
    test('is styled on a direct visit, without opening the products page first', async ({ page }) => {
        await page.goto('/admin/inventory');
        await expect(page.locator('.admin-page')).toHaveCSS('max-width', '1200px');
    });

    test('stays readable at 375 px: no horizontal scroll, and the low-stock label is shown', async ({ page, gateway }) => {
        await makeSomeProductsLow(await gateway('admin'));
        await page.setViewportSize({ width: 375, height: 812 });

        await page.goto('/admin/inventory');

        const firstLow = page.getByRole('list', { name: 'Stock by product' }).getByRole('listitem')
            .filter({ hasText: 'Low stock' }).first();
        await expect(firstLow.locator('.stock-chart__status')).toBeVisible();
        await expect(firstLow.locator('.stock-chart__value')).toBeVisible();
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
        await page.screenshot({ path: test.info().outputPath('inventory-375.png'), fullPage: true });
    });

    test('shows Vietnamese labels after switching the language', async ({ page, gateway }) => {
        await makeSomeProductsLow(await gateway('admin'));

        await page.goto('/admin/inventory');
        await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');

        await expect(page.getByRole('heading', { name: 'Kho hàng' })).toBeVisible();
        await expect(page.getByRole('list', { name: 'Tồn kho theo sản phẩm' })
            .getByRole('listitem').filter({ hasText: 'Sắp hết hàng' }).first()).toBeVisible();
    });
});

// The settings page has one row per setting; target the reorder-threshold row only.
const thresholdRow = (page: Page, label: string) =>
    page.locator('.settings-list').getByRole('listitem').filter({ has: page.getByLabel(label) });

test.describe('the settings page as an admin', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('saving a new threshold shows "Saved", and Inventory shows it straight away', async ({ page, gateway }) => {
        const next = Number((await getReorderThreshold(await gateway('admin'))).value) + 3;

        await page.goto('/admin/settings');
        await page.getByLabel('Reorder threshold').fill(String(next));
        await thresholdRow(page, 'Reorder threshold').getByRole('button', { name: 'Save' }).click();

        await expect(thresholdRow(page, 'Reorder threshold').getByRole('status')).toHaveText(/Saved/);
        expect((await getReorderThreshold(await gateway('admin'))).value).toBe(String(next));

        // Within the old 60-second cache window: the inventory page must not show a stale copy.
        await page.getByRole('link', { name: 'Inventory' }).click();
        await expect(page.getByText(`Reorder at ${next}`, { exact: true })).toBeVisible();
    });

    test('an invalid threshold shows the rule inline and saves nothing', async ({ page, gateway }) => {
        const before = (await getReorderThreshold(await gateway('admin'))).value;

        await page.goto('/admin/settings');
        await page.getByLabel('Reorder threshold').fill('-1');
        await thresholdRow(page, 'Reorder threshold').getByRole('button', { name: 'Save' }).click();

        await expect(thresholdRow(page, 'Reorder threshold').getByRole('alert')).toHaveText('Must be a whole number, 0 or more.');
        expect((await getReorderThreshold(await gateway('admin'))).value).toBe(before);
    });

    test('the rule is shown in Vietnamese when Vietnamese is selected', async ({ page }) => {
        await page.goto('/admin/settings');
        await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');

        await page.getByLabel('Ngưỡng đặt hàng lại').fill('-1');
        await thresholdRow(page, 'Ngưỡng đặt hàng lại').getByRole('button', { name: 'Lưu' }).click();

        await expect(thresholdRow(page, 'Ngưỡng đặt hàng lại').getByRole('alert')).toHaveText('Phải là số nguyên từ 0 trở lên.');
    });

    // A save that fails for another reason (network, 5xx) must not blame the value.
    test('a save that fails without a 400 shows the generic error, not the rule', async ({ page, gateway }) => {
        const next = Number((await getReorderThreshold(await gateway('admin'))).value) + 1;
        await page.route(/\/api\/settings$/, route =>
            route.request().method() === 'PUT' ? route.abort() : route.fallback());

        await page.goto('/admin/settings');
        await page.getByLabel('Reorder threshold').fill(String(next));
        await thresholdRow(page, 'Reorder threshold').getByRole('button', { name: 'Save' }).click();

        await expect(thresholdRow(page, 'Reorder threshold').getByRole('alert')).toHaveText('An error occurred');
    });
});

test.describe('the new admin pages as a customer', () => {
    test.use({ storageState: storageStatePath('customer') });

    for (const path of ['/admin/inventory', '/admin/settings']) {
        test(`${path} is not linked, and opening it sends the customer home`, async ({ page }) => {
            await page.goto(path);
            await expect(page).toHaveURL(/\/$/);
            await expect(page.getByRole('button', { name: /logout/i })).toBeVisible();
            await expect(page.getByRole('link', { name: 'Inventory' })).toHaveCount(0);
            await expect(page.getByRole('link', { name: 'Settings' })).toHaveCount(0);
        });
    }
});
