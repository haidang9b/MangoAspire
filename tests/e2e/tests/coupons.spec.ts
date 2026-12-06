import type { Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { storageStatePath } from '../support/env';
import {
    addToCart,
    checkOut,
    createCoupon,
    emptyCart,
    findProductInStock,
    lookUpCoupon,
    setCouponStatus,
    uniqueCouponCode,
    type Coupon,
    type ResultModel,
} from '../support/api';

// COUPON-ADMIN-001: specs/coupon-admin/acceptance-criteria.md
//
// Coupons cannot be deleted, so every run creates new E2E* codes. Each test leaves the coupons it
// made inactive, so none of them can be applied to a real cart afterwards.

const someId = '00000000-0000-0000-0000-000000000001';

test.describe('coupon admin endpoints through the gateway', () => {
    test('reject an anonymous caller with 401', async ({ gateway }) => {
        const anonymous = await gateway();

        expect((await anonymous.get('/api/coupons')).status()).toBe(401);
        expect((await anonymous.post('/api/coupons', { data: { code: 'NOPE', discountAmount: 1 } })).status()).toBe(401);
        expect((await anonymous.put(`/api/coupons/${someId}`, { data: { discountAmount: 1 } })).status()).toBe(401);
        expect((await anonymous.put(`/api/coupons/${someId}/status`, { data: { isActive: true } })).status()).toBe(401);
    });

    test('forbid a customer with 403', async ({ gateway }) => {
        const customer = await gateway('customer');

        expect((await customer.get('/api/coupons')).status()).toBe(403);
        expect((await customer.post('/api/coupons', { data: { code: 'NOPE', discountAmount: 1 } })).status()).toBe(403);
        expect((await customer.put(`/api/coupons/${someId}`, { data: { discountAmount: 1 } })).status()).toBe(403);
        expect((await customer.put(`/api/coupons/${someId}/status`, { data: { isActive: true } })).status()).toBe(403);
    });

    // SEC-AUTH-002 OQ-1 (specs/token-audience/): the lookup needs a signed-in caller with the mango
    // scope, so coupon codes cannot be probed anonymously.
    test('refuse an anonymous lookup by code with 401, and answer a signed-in shopper', async ({ gateway }) => {
        const anonymous = await gateway();
        const shopper = await gateway('customer');
        const code = uniqueCouponCode('MISSING');

        expect((await anonymous.get(`/api/coupons/${code}`)).status()).toBe(401);

        const response = await shopper.get(`/api/coupons/${code}`);
        expect(response.status()).toBe(200);
        expect(((await response.json()) as ResultModel<Coupon | null>).data).toBeNull();
    });
});

test.describe('an admin manages a coupon through the API', () => {
    test('create, refuse duplicates and bad codes, change the discount, deactivate and reactivate', async ({ gateway }) => {
        const admin = await gateway('admin');
        const shopper = await gateway('customer');
        const code = uniqueCouponCode('API');

        // Created upper-case, active, with a Location the lookup can resolve.
        const created = await admin.post('/api/coupons', { data: { code: code.toLowerCase(), discountAmount: 2.5 } });
        expect(created.status(), await created.text()).toBe(201);
        expect(created.headers()['location']).toBe(`/api/coupons/${code}`);
        const id = ((await created.json()) as ResultModel<string>).data;

        try {
            expect(await lookUpCoupon(shopper, code)).toMatchObject({ id, code, discountAmount: 2.5, isActive: true });

            const listed = ((await (await admin.get('/api/coupons')).json()) as ResultModel<Coupon[]>).data;
            expect(listed.find(c => c.id === id)).toMatchObject({ code, isActive: true });

            // The same code in another case is a duplicate.
            const duplicate = await admin.post('/api/coupons', { data: { code: code.toLowerCase(), discountAmount: 1 } });
            expect(duplicate.status()).toBe(400);
            expect(((await duplicate.json()) as ResultModel<string>).errorMessage).toContain('already exists');

            // A trailing newline must not sneak past the character rule.
            const malformed = await admin.post('/api/coupons', { data: { code: `${code}X\n`, discountAmount: 1 } });
            expect(malformed.status()).toBe(400);

            const zero = await admin.put(`/api/coupons/${id}`, { data: { discountAmount: 0 } });
            expect(zero.status()).toBe(400);

            // A fraction of a cent would reach the order total at checkout.
            const fractional = await admin.put(`/api/coupons/${id}`, { data: { discountAmount: 2.555 } });
            expect(fractional.status()).toBe(400);

            const updated = await admin.put(`/api/coupons/${id}`, { data: { discountAmount: 4 } });
            expect(updated.status(), await updated.text()).toBe(200);
            expect(await lookUpCoupon(shopper, code)).toMatchObject({ discountAmount: 4, isActive: true });

            // Deactivated: the lookup no longer knows it.
            await setCouponStatus(admin, id, false);
            expect(await lookUpCoupon(shopper, code)).toBeNull();

            // Changing the discount of an inactive coupon leaves it inactive.
            await admin.put(`/api/coupons/${id}`, { data: { discountAmount: 5 } });
            expect(await lookUpCoupon(shopper, code)).toBeNull();

            await setCouponStatus(admin, id, true);
            expect(await lookUpCoupon(shopper, code)).toMatchObject({ discountAmount: 5, isActive: true });
        } finally {
            await setCouponStatus(admin, id, false);
        }
    });
});

test.describe('a deactivated coupon stops working for shoppers', () => {
    test('the cart refuses to apply it, and checkout refuses a cart that already holds it', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const code = uniqueCouponCode('CART');
        const id = await createCoupon(admin, code, 1);
        const product = await findProductInStock(customer);

        try {
            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);

            const applied = await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            expect(applied.status(), await applied.text()).toBe(200);

            // Deactivated after the shopper applied it: checkout re-checks and refuses.
            await setCouponStatus(admin, id, false);
            const checkout = await checkOut(customer, 'customer', product, 1);
            expect(checkout.status()).toBe(400);
            expect(((await checkout.json()) as ResultModel<string>).errorMessage).toContain('no longer available');

            // Applying it again is refused up front.
            await customer.delete('/api/carts/coupon');
            const reapplied = await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            expect(reapplied.status()).toBe(400);
            expect(((await reapplied.json()) as ResultModel<string>).errorMessage).toContain('not valid');
        } finally {
            await setCouponStatus(admin, id, false);
            await emptyCart(customer, 'customer');
        }
    });
});

/** The table row whose code cell is exactly `code`. */
function couponRow(page: Page, code: string) {
    return page.locator('.admin-table tbody tr')
        .filter({ has: page.locator('td.coupon-code', { hasText: new RegExp(`^${code}$`) }) });
}

test.describe('the coupons page as an admin', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('creates, edits, deactivates and reactivates a coupon, with no console errors', async ({ page, gateway }) => {
        const errors: string[] = [];
        page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
        page.on('pageerror', error => errors.push(error.message));

        const shopper = await gateway('customer');
        const code = uniqueCouponCode('UI');

        // Opened directly rather than via the home page: the seeded product images point at a
        // storage account that no longer resolves, which would fill the console with errors that
        // have nothing to do with coupons.
        await page.goto('/admin/coupons');
        await expect(page.getByRole('heading', { name: 'Coupons' })).toBeVisible();
        await expect(page.getByRole('link', { name: 'Coupons' })).toHaveAttribute('href', '/admin/coupons');

        const modal = page.locator('.modal');
        const row = couponRow(page, code);

        try {
            // Create, typing lower case: the form upper-cases what it sends.
            await page.getByRole('button', { name: '+ Create Coupon' }).click();
            await modal.locator('#cm-code').fill(code.toLowerCase());
            await modal.locator('#cm-discount').fill('2.5');
            await modal.getByRole('button', { name: 'Create Coupon' }).click();
            await expect(modal).toBeHidden();

            await expect(row).toHaveCount(1);
            await expect(row.locator('.coupon-status')).toHaveText('Active');
            await expect(row).toContainText('$2.50');

            // Edit: the code is shown but cannot be changed.
            await row.getByRole('button', { name: /edit/i }).click();
            await expect(modal.locator('#cm-code')).toBeDisabled();
            await expect(modal.locator('#cm-code')).toHaveValue(code);
            await modal.locator('#cm-discount').fill('3');
            await modal.getByRole('button', { name: 'Save' }).click();
            await expect(modal).toBeHidden();
            await expect(row).toContainText('$3.00');
            expect(await lookUpCoupon(shopper, code)).toMatchObject({ discountAmount: 3 });

            // Deactivate, then reactivate.
            await row.getByRole('button', { name: 'Deactivate', exact: true }).click();
            await expect(row.locator('.coupon-status')).toHaveText('Inactive');
            expect(await lookUpCoupon(shopper, code)).toBeNull();

            await row.getByRole('button', { name: 'Activate', exact: true }).click();
            await expect(row.locator('.coupon-status')).toHaveText('Active');
            expect(await lookUpCoupon(shopper, code)).not.toBeNull();

            // Leave it inactive, through the page.
            await row.getByRole('button', { name: 'Deactivate', exact: true }).click();
            await expect(row.locator('.coupon-status')).toHaveText('Inactive');
        } finally {
            // Whatever step failed, leave no usable coupon behind.
            const admin = await gateway('admin');
            const listed = (await (await admin.get('/api/coupons')).json()) as ResultModel<Coupon[]>;
            const coupon = listed.data.find(c => c.code === code);
            if (coupon?.isActive) await setCouponStatus(admin, coupon.id, false);
        }

        await page.screenshot({ path: test.info().outputPath('coupons.png'), fullPage: true });
        expect(errors).toEqual([]);
    });

    test('catches a malformed code, extra decimals and a duplicate code without sending anything', async ({ page, gateway }) => {
        const admin = await gateway('admin');
        const code = uniqueCouponCode('DUP');
        const id = await createCoupon(admin, code, 1);

        // Every mistake below is caught in the form, in the page's language, so none may reach
        // the API (whose messages are English only).
        const creates: string[] = [];
        page.on('request', request => {
            if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/coupons') creates.push(request.url());
        });

        try {
            await page.goto('/admin/coupons');
            await page.getByRole('button', { name: '+ Create Coupon' }).click();
            const modal = page.locator('.modal');
            const submit = modal.getByRole('button', { name: 'Create Coupon' });

            await modal.locator('#cm-code').fill('BAD CODE');
            await modal.locator('#cm-discount').fill('1');
            await submit.click();
            await expect(modal).toContainText('Use only letters, digits, - and _.');

            await modal.locator('#cm-code').fill(uniqueCouponCode('DEC'));
            await modal.locator('#cm-discount').fill('2.555');
            await submit.click();
            await expect(modal).toContainText('at most 2 decimal places');

            // Typed in another case: still the same code.
            await modal.locator('#cm-code').fill(code.toLowerCase());
            await modal.locator('#cm-discount').fill('1');
            await submit.click();
            await expect(modal).toContainText('A coupon with this code already exists.');

            await expect(modal).toBeVisible();
            expect(creates).toEqual([]);
        } finally {
            await setCouponStatus(admin, id, false);
        }
    });

    test('says a code is taken in Vietnamese when the page is in Vietnamese', async ({ page, gateway }) => {
        const admin = await gateway('admin');
        const code = uniqueCouponCode('VI');
        const id = await createCoupon(admin, code, 1);

        try {
            await page.goto('/admin/coupons');
            await page.locator('select').filter({ has: page.locator('option[value="vi"]') }).selectOption('vi');
            await page.getByRole('button', { name: '+ Tạo mã giảm giá' }).click();
            const modal = page.locator('.modal');

            await modal.locator('#cm-code').fill(code.toLowerCase());
            await modal.locator('#cm-discount').fill('1');
            await modal.getByRole('button', { name: 'Tạo mã giảm giá' }).click();

            await expect(modal).toContainText('Đã có mã giảm giá dùng mã này.');
        } finally {
            await setCouponStatus(admin, id, false);
        }
    });
});

test.describe('the coupons page as a customer', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('is not linked, and opening it sends the customer home', async ({ page }) => {
        await page.goto('/admin/coupons');
        await expect(page).toHaveURL(/\/$/);
        await expect(page.getByRole('button', { name: /logout/i })).toBeVisible();
        await expect(page.getByRole('link', { name: 'Coupons' })).toHaveCount(0);
    });
});
