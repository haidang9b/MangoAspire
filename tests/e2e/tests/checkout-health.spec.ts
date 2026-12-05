import { test, expect } from '../support/fixtures';
import { storageStatePath } from '../support/env';
import {
    checkOutThroughCart,
    emptyCart,
    findProductInStock,
    getCartLines,
    getCheckoutHealth,
    publishCartCheckedOut,
    type CheckoutHealth,
    type ResultModel,
} from '../support/api';

// CHECKOUT-HEALTH-001: specs/checkout-health-dashboard/acceptance-criteria.md

type StepCount = 'orderCreated' | 'stockReserved';

/**
 * A step count after this test's own checkout: `expected` more than before, less one for every saga
 * the timeout sweeper moved to TimedOut meanwhile, since a timed-out saga counts as checked out only
 * (REL-SAGA-002). Checked out, payment succeeded and the failure buckets never go down.
 */
function expectStepDelta(before: CheckoutHealth, after: CheckoutHealth, step: StepCount, expected: number): void {
    const timedOutMeanwhile = after.failedByTimeout - before.failedByTimeout;
    expect(after[step]).toBeLessThanOrEqual(before[step] + expected);
    expect(after[step]).toBeGreaterThanOrEqual(before[step] + expected - timedOutMeanwhile);
}

test.describe('GET /api/checkout-health through the gateway', () => {
    test('rejects an anonymous caller with 401', async ({ gateway }) => {
        const anonymous = await gateway();
        expect((await anonymous.get('/api/checkout-health')).status()).toBe(401);
    });

    test('forbids a customer with 403', async ({ gateway }) => {
        const customer = await gateway('customer');
        expect((await customer.get('/api/checkout-health')).status()).toBe(403);
    });

    test('returns the counts to an admin', async ({ gateway }) => {
        const admin = await gateway('admin');
        const response = await admin.get('/api/checkout-health');
        expect(response.status()).toBe(200);
        const body = (await response.json()) as ResultModel<CheckoutHealth>;
        expect(body.isError).toBe(false);
        expect(Object.keys(body.data).sort()).toEqual([
            'checkedOut', 'failedAtPayment', 'failedAtStockReservation', 'failedAtUnknownStep',
            'failedByTimeout', 'inProgress', 'orderCreated', 'paymentSucceeded', 'stockReserved',
        ]);
    });
});

test.describe('the saga records how far each checkout got', () => {
    test('a checkout through the cart completes and counts as payment succeeded', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const before = await getCheckoutHealth(admin);
        const product = await findProductInStock(customer);

        const checkout = await checkOutThroughCart(customer, 'customer', product, 1);
        expect(checkout.status(), await checkout.text()).toBe(200);

        await expect.poll(async () => (await getCheckoutHealth(admin)).paymentSucceeded, { timeout: 90_000 })
            .toBe(before.paymentSucceeded + 1);
        const after = await getCheckoutHealth(admin);
        expect(after.checkedOut).toBe(before.checkedOut + 1);
        expectStepDelta(before, after, 'orderCreated', 1);
        expectStepDelta(before, after, 'stockReserved', 1);
    });

    test('a checkout for more than the stock stops at stock reservation and gives the cart back', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const before = await getCheckoutHealth(admin);
        const product = await findProductInStock(customer);
        await emptyCart(customer, 'customer');

        // The cart refuses more than the stock, so send the event it would have published.
        const count = product.stock + 1000;
        await publishCartCheckedOut('customer', product, count);

        await expect.poll(async () => (await getCheckoutHealth(admin)).failedAtStockReservation, { timeout: 90_000 })
            .toBe(before.failedAtStockReservation + 1);
        const after = await getCheckoutHealth(admin);
        expect(after.checkedOut).toBe(before.checkedOut + 1);
        expectStepDelta(before, after, 'orderCreated', 1);
        expectStepDelta(before, after, 'stockReserved', 0);
        expect(after.failedAtUnknownStep).toBe(before.failedAtUnknownStep);

        // REL-SAGA-002: the failed saga publishes CheckoutFailedEvent and ShoppingCart restores the
        // cart, each line capped at the cart's 100-item limit (specs/saga-compensation AC-10).
        await expect.poll(async () => (await getCartLines(customer, 'customer'))
            .find(line => line.productId === product.id)?.count, { timeout: 90_000 })
            .toBe(Math.min(count, 100));
        await emptyCart(customer, 'customer');
    });
});

test.describe('the dashboard as an admin', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('shows the same counts as the API, with a tooltip per bar and no console errors', async ({ page, gateway }) => {
        const errors: string[] = [];
        page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
        page.on('pageerror', error => errors.push(error.message));

        const health = await getCheckoutHealth(await gateway('admin'));
        test.skip(health.checkedOut === 0, 'No checkouts yet: the page shows its empty state.');

        await page.goto('/admin/checkout-health');
        await expect(page.getByRole('heading', { name: 'Checkout health' })).toBeVisible();
        await expect(page.getByRole('link', { name: 'Checkout health' })).toBeVisible();

        await expect(page.locator('.health-tile__value')).toHaveText([
            health.checkedOut,
            health.paymentSucceeded,
            health.inProgress,
            health.failedAtStockReservation + health.failedAtPayment + health.failedAtUnknownStep + health.failedByTimeout,
        ].map(n => n.toLocaleString('en')));

        const steps = page.locator('.health-chart--step .health-bars__row');
        await expect(steps).toHaveCount(4);
        await expect(steps.locator('.health-bars__value')).toHaveText([
            health.checkedOut, health.orderCreated, health.stockReserved, health.paymentSucceeded,
        ].map(n => n.toLocaleString('en')));

        await steps.nth(2).hover();
        await expect(steps.nth(2).getByRole('tooltip')).toBeVisible();

        await page.screenshot({ path: test.info().outputPath('checkout-health.png'), fullPage: true });
        expect(errors).toEqual([]);
    });
});

test.describe('the dashboard as a customer', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('is not linked, and opening it sends the customer home', async ({ page }) => {
        await page.goto('/admin/checkout-health');
        await expect(page).toHaveURL(/\/$/);
        await expect(page.getByRole('button', { name: /logout/i })).toBeVisible();
        await expect(page.getByRole('link', { name: 'Checkout health' })).toHaveCount(0);
    });
});
