import { randomUUID } from 'node:crypto';
import type { APIRequestContext, Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { storageStatePath, type Role } from '../support/env';
import {
    addToCart,
    checkOut,
    countCartLines,
    createCoupon,
    emptyCart,
    findProductInStock,
    getAdminCoupon,
    getCheckoutHealth,
    getStockLevels,
    lookUpCoupon,
    publishCartCheckedOut,
    setCouponStatus,
    setProductStock,
    uniqueCouponCode,
    type ResultModel,
} from '../support/api';

// BUG-COUPON-001: specs/coupon-limits/acceptance-criteria.md
//
// Like coupons.spec.ts, every test creates its own E2E* coupons and leaves them inactive.

const errorOf = async (response: { json(): Promise<unknown> }) =>
    ((await response.json()) as ResultModel<string>).errorMessage ?? '';

test.describe('checkout refuses what it cannot charge', () => {
    test('a coupon worth the whole cart is refused and the cart is kept (AC-9)', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const product = await findProductInStock(customer);
        const code = uniqueCouponCode('FULL');
        const id = await createCoupon(admin, code, Math.ceil(product.price) + 1);

        try {
            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);
            const applied = await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            expect(applied.status(), await applied.text()).toBe(200);

            const checkout = await checkOut(customer, 'customer', product, 1);
            expect(checkout.status()).toBe(400);
            expect(await errorOf(checkout)).toContain('covers the whole order');

            // Nothing was checked out: the cart is still there and no use was counted.
            expect(await countCartLines(customer, 'customer')).toBe(1);
            expect((await getAdminCoupon(admin, id)).usedCount).toBe(0);
        } finally {
            await setCouponStatus(admin, id, false);
            await emptyCart(customer, 'customer');
        }
    });

    test('a zero-total payment is declined and the saga gives the stock back (AC-3)', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const product = await findProductInStock(customer);
        const stockOf = async () => (await getStockLevels(customer)).products.find(p => p.id === product.id)?.stock;
        const stockBefore = await stockOf();
        const before = await getCheckoutHealth(admin);

        // The cart now refuses a zero total, so send the event an older cart would have published.
        await publishCartCheckedOut('customer', product, 1, 0);

        // Payments declines it with PaymentFailedEvent instead of dead-lettering it...
        await expect.poll(async () => (await getCheckoutHealth(admin)).failedAtPayment, { timeout: 90_000 })
            .toBe(before.failedAtPayment + 1);

        // ...so the compensation releases what was reserved.
        await expect.poll(stockOf, { timeout: 60_000 }).toBe(stockBefore);
    });
});

test.describe('coupon limits are enforced at checkout', () => {
    test('a once-per-customer coupon works once, then is refused for that customer (AC-12, AC-16)', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        // Two checkouts of one unit each, so the second cart is not refused for stock.
        const product = await findProductInStock(customer, 3);
        const code = uniqueCouponCode('ONCE');
        const id = await createCoupon(admin, code, 0.01, { maxUsesPerUser: 1 });
        const before = await getCheckoutHealth(admin);

        try {
            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);
            await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            const first = await checkOut(customer, 'customer', product, 1);
            expect(first.status(), await first.text()).toBe(200);
            expect((await getAdminCoupon(admin, id)).usedCount).toBe(1);
            // Let the saga finish, so it cannot overlap the next test (and the use stays counted).
            await expect.poll(async () => (await getCheckoutHealth(admin)).paymentSucceeded, { timeout: 90_000 })
                .toBe(before.paymentSucceeded + 1);

            // A new cart: the lookup still knows the coupon, but checkout counts this customer's use.
            await addToCart(customer, product, 1);
            const reapplied = await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            expect(reapplied.status(), await reapplied.text()).toBe(200);
            const second = await checkOut(customer, 'customer', product, 1);
            expect(second.status()).toBe(400);
            expect(await errorOf(second)).toContain('already used');
            expect((await getAdminCoupon(admin, id)).usedCount).toBe(1);
        } finally {
            await setCouponStatus(admin, id, false);
            await emptyCart(customer, 'customer');
        }
    });

    test('two shoppers racing for the last use: exactly one checkout counts it (AC-5)', async ({ gateway }) => {
        // The coupon row lock serialises redemptions; EF InMemory cannot run it, so this is its test.
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const product = await findProductInStock(customer, 3);
        const code = uniqueCouponCode('LAST');
        const id = await createCoupon(admin, code, 0.01, { maxUses: 1 });
        const before = await getCheckoutHealth(admin);
        const shoppers: { api: APIRequestContext; role: Role }[] = [
            { api: customer, role: 'customer' },
            { api: admin, role: 'admin' },
        ];

        try {
            for (const shopper of shoppers) {
                await emptyCart(shopper.api, shopper.role);
                await addToCart(shopper.api, product, 1);
                const applied = await shopper.api.post('/api/carts/coupon', { data: { couponCode: code } });
                expect(applied.status(), await applied.text()).toBe(200);
            }

            const results = await Promise.all(shoppers.map(shopper => checkOut(shopper.api, shopper.role, product, 1)));

            expect(results.map(r => r.status()).sort()).toEqual([200, 400]);
            const refused = results.find(r => r.status() === 400);
            expect(refused && await errorOf(refused)).toContain('fully redeemed');
            expect((await getAdminCoupon(admin, id)).usedCount).toBe(1);
            // The winner's saga runs on; wait for it so it cannot overlap the next test.
            await expect.poll(async () => (await getCheckoutHealth(admin)).paymentSucceeded, { timeout: 90_000 })
                .toBe(before.paymentSucceeded + 1);
        } finally {
            await setCouponStatus(admin, id, false);
            for (const shopper of shoppers) await emptyCart(shopper.api, shopper.role);
        }
    });

    test('a checkout whose saga fails gives the coupon use back (AC-13)', async ({ gateway }) => {
        // The whole loop: checkout counts the use; the reservation fails because the stock is
        // gone; the saga cancels the order; Orders publishes OrderCancelledEvent with the cart id;
        // Coupons.API (over the event bus) gives the use back.
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const product = await findProductInStock(customer);
        const code = uniqueCouponCode('BACK');
        const id = await createCoupon(admin, code, 0.01, { maxUsesPerUser: 1 });
        const before = await getCheckoutHealth(admin);
        let originalStock: number | undefined;

        try {
            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);
            const applied = await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            expect(applied.status(), await applied.text()).toBe(200);

            // The cart does not check stock, so emptying it now makes the reservation fail.
            originalStock = await setProductStock(admin, product.id, 0);

            const checkout = await checkOut(customer, 'customer', product, 1);
            expect(checkout.status(), await checkout.text()).toBe(200);
            expect((await getAdminCoupon(admin, id)).usedCount).toBe(1);

            await expect.poll(async () => (await getCheckoutHealth(admin)).failedAtStockReservation, { timeout: 90_000 })
                .toBe(before.failedAtStockReservation + 1);
            await expect.poll(async () => (await getAdminCoupon(admin, id)).usedCount, { timeout: 60_000 }).toBe(0);
        } finally {
            if (originalStock !== undefined) await setProductStock(admin, product.id, originalStock);
            await setCouponStatus(admin, id, false);
            await emptyCart(customer, 'customer');
        }
    });

    test('an expired coupon is unknown to the lookup and refused by the cart (AC-4)', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const product = await findProductInStock(customer);
        const code = uniqueCouponCode('OLD');
        const id = await createCoupon(admin, code, 1, { expiresAt: new Date(Date.now() - 60_000).toISOString() });

        try {
            // A signed-in shopper: the lookup refuses anonymous callers since SEC-AUTH-002.
            expect(await lookUpCoupon(customer, code)).toBeNull();

            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);
            const applied = await customer.post('/api/carts/coupon', { data: { couponCode: code } });
            expect(applied.status()).toBe(400);
            expect(await errorOf(applied)).toContain('not valid');
        } finally {
            await setCouponStatus(admin, id, false);
            await emptyCart(customer, 'customer');
        }
    });
});

test.describe('the coupon limits through the API', () => {
    test('an admin sets limits; bad ones are refused (AC-6, AC-11)', async ({ gateway }) => {
        const admin = await gateway('admin');
        const post = (data: Record<string, unknown>) => admin.post('/api/coupons', { data: { code: uniqueCouponCode('BAD'), discountAmount: 10, ...data } });

        expect((await post({ minOrderAmount: 10 })).status()).toBe(400);      // not above the discount
        expect((await post({ minOrderAmount: 20.555 })).status()).toBe(400);  // a fraction of a cent
        expect((await post({ maxUses: 0 })).status()).toBe(400);
        expect((await post({ maxUses: 2, maxUsesPerUser: 3 })).status()).toBe(400);

        const code = uniqueCouponCode('LIMITS');
        const expiresAt = new Date(Date.now() + 7 * 86_400_000).toISOString();
        const id = await createCoupon(admin, code, 5, { minOrderAmount: 25, expiresAt, maxUses: 10, maxUsesPerUser: 2 });
        try {
            const listed = await getAdminCoupon(admin, id);
            expect(listed).toMatchObject({ minOrderAmount: 25, maxUses: 10, maxUsesPerUser: 2, usedCount: 0 });
            expect(new Date(listed.expiresAt ?? '').getTime()).toBe(new Date(expiresAt).getTime());
        } finally {
            await setCouponStatus(admin, id, false);
        }
    });

    test('the redemption endpoint is not routed by the gateway (AC-8)', async ({ gateway }) => {
        const customer = await gateway('customer');

        const response = await customer.post('/api/coupon-redemptions', { data: { code: 'X', cartId: randomUUID(), subtotal: 10 } });

        expect(response.status()).toBe(404);
    });
});

/** The table row whose code cell is exactly `code`. */
function couponRow(page: Page, code: string) {
    return page.locator('.admin-table tbody tr')
        .filter({ has: page.locator('td.coupon-code', { hasText: new RegExp(`^${code}$`) }) });
}

test.describe('the coupons page shows and edits the limits', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('creates a coupon with limits, keeps them when editing, catches a bad minimum (AC-17)', async ({ page, gateway }) => {
        const code = uniqueCouponCode('UILIM');
        const modal = page.locator('.modal');
        const row = couponRow(page, code);
        const puts: string[] = [];
        page.on('request', request => { if (request.method() === 'PUT') puts.push(request.url()); });

        try {
            await page.goto('/admin/coupons');
            await page.getByRole('button', { name: '+ Create Coupon' }).click();
            await modal.locator('#cm-code').fill(code);
            await modal.locator('#cm-discount').fill('2.5');
            await modal.locator('#cm-min-order').fill('20');
            await modal.locator('#cm-expires').fill('2030-01-01T10:00');
            await modal.locator('#cm-max-uses').fill('5');
            await modal.locator('#cm-max-uses-per-user').fill('1');
            await modal.getByRole('button', { name: 'Create Coupon' }).click();
            await expect(modal).toBeHidden();

            await expect(row.locator('.coupon-min-order')).toHaveText('$20.00');
            await expect(row.locator('.coupon-uses')).toContainText('0 / 5');
            await expect(row.locator('.coupon-uses')).toContainText('1 per customer');
            await expect(row.locator('.coupon-expires')).toContainText('2030');

            // Editing starts from the saved limits, and a minimum not above the discount is caught here.
            await row.getByRole('button', { name: /edit/i }).click();
            await expect(modal.locator('#cm-min-order')).toHaveValue('20');
            await expect(modal.locator('#cm-max-uses')).toHaveValue('5');
            await expect(modal.locator('#cm-max-uses-per-user')).toHaveValue('1');
            await modal.locator('#cm-min-order').fill('2');
            await modal.getByRole('button', { name: 'Save' }).click();
            await expect(modal).toContainText('above the discount');
            expect(puts).toEqual([]);
        } finally {
            const admin = await gateway('admin');
            const listed = (await (await admin.get('/api/coupons')).json()) as ResultModel<{ id: string; code: string; isActive: boolean }[]>;
            const coupon = listed.data.find(c => c.code === code);
            if (coupon?.isActive) await setCouponStatus(admin, coupon.id, false);
        }
    });

    test('marks an expired coupon, in English and Vietnamese (AC-17)', async ({ page, gateway }) => {
        const admin = await gateway('admin');
        const code = uniqueCouponCode('UIOLD');
        const id = await createCoupon(admin, code, 1, { expiresAt: new Date(Date.now() - 60_000).toISOString() });

        try {
            await page.goto('/admin/coupons');
            await expect(couponRow(page, code).locator('.coupon-status')).toHaveText('Expired');

            await page.locator('select').filter({ has: page.locator('option[value="vi"]') }).selectOption('vi');
            await expect(couponRow(page, code).locator('.coupon-status')).toHaveText('Đã hết hạn');
            await expect(page.getByRole('columnheader', { name: 'Đơn tối thiểu' })).toBeVisible();
        } finally {
            await setCouponStatus(admin, id, false);
        }
    });
});
