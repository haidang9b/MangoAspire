import type { APIRequestContext, Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { accounts, env, storageStatePath } from '../support/env';
import {
    checkOutThroughCart,
    findProductInStock,
    getCheckoutHealth,
    getOrder,
    listOrderIds,
    publishCartCheckedOut,
    type OrderDetails,
} from '../support/api';

// BUG-ORDER-001: specs/order-line-products/acceptance-criteria.md
//
// Each test places one real order for the seed customer and waits until its saga is Completed: the
// saga's last step (CompletingOrder -> OrderCompletedEvent) runs after Orders has completed the
// order, and only then does checkout health count it as payment succeeded. So the specs that
// compare checkout counters before and after see no stray checkout, whatever order they run in.

/** The order a checkout just created: the one id that was not listed before it. */
async function waitForNewOrder(customer: APIRequestContext, before: ReadonlySet<string>): Promise<string> {
    let created: string | undefined;
    await expect.poll(async () => {
        created = (await listOrderIds(customer)).find(id => !before.has(id));
        return created;
    }, { timeout: 90_000, message: 'the checkout created no order' }).toBeDefined();
    if (!created) throw new Error('the checkout created no order');
    return created;
}

/**
 * Runs `checkOut`, then waits until its saga is Completed and returns the order it created. The
 * payment-succeeded count is exact here: it never goes down, and Playwright runs one test at a time.
 */
async function completedCheckout(
    customer: APIRequestContext,
    admin: APIRequestContext,
    checkOut: () => Promise<void>,
): Promise<OrderDetails> {
    const ordersBefore = new Set(await listOrderIds(customer));
    const healthBefore = await getCheckoutHealth(admin);

    await checkOut();
    const id = await waitForNewOrder(customer, ordersBefore);
    await expect.poll(async () => (await getCheckoutHealth(admin)).paymentSucceeded, {
        timeout: 90_000,
        message: 'the checkout saga did not complete',
    }).toBe(healthBefore.paymentSucceeded + 1);

    const order = await getOrder(customer, id);
    expect(order.status).toBe('Completed');
    return order;
}

async function switchToVietnamese(page: Page): Promise<void> {
    await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');
    await expect(page.getByRole('combobox', { name: 'Ngôn ngữ' })).toBeVisible();
}

const money = (amount: number) => `$${amount.toFixed(2)}`;

test.describe('an order placed through the cart', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('the API and the order page show each product with its name and line total, in English and Vietnamese', async ({ page, gateway }) => {
        const customer = await gateway('customer');
        const admin = await gateway('admin');
        const product = await findProductInStock(customer, 2);

        const order = await completedCheckout(customer, admin, async () => {
            const checkout = await checkOutThroughCart(customer, 'customer', product, 2);
            expect(checkout.status(), await checkout.text()).toBe(200);
        });

        // AC-7: the line carries the product's real name and the unit price it was sold at.
        expect(order.items).toHaveLength(1);
        expect(order.items[0]).toMatchObject({ productId: product.id, productName: product.name, price: product.price, count: 2 });
        const linesTotal = order.items.reduce((sum, line) => sum + line.price * line.count, 0);
        expect(linesTotal).toBeCloseTo(order.orderTotal + order.discountTotal, 2);

        // AC-8: the order page lists it, and its labels follow the language.
        await page.goto(`/orders/${order.id}`);
        const item = page.locator('.order-item');
        await expect(item).toHaveCount(1);
        await expect(item.locator('.item-name')).toHaveText(product.name);
        await expect(item.locator('.item-qty')).toHaveText('Quantity: 2');
        await expect(item.locator('.item-price')).toHaveText(money(product.price * 2));

        await switchToVietnamese(page);
        await expect(item.locator('.item-qty')).toHaveText('Số lượng: 2');
        await expect(item.locator('.item-name')).toHaveText(product.name);
        await expect(item.locator('.item-price')).toHaveText(money(product.price * 2));
    });
});

test.describe('an order line stored without product details', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('a checkout message from before the fix still creates its order, and the API and both clients show a placeholder', async ({ page, gateway, browser }) => {
        const customer = await gateway('customer');
        const admin = await gateway('admin');
        const product = await findProductInStock(customer);

        // What a ShoppingCart from before BUG-ORDER-001 published: no product name or price on the
        // line. The orchestrator built with this fix forwards it with an explicit null and 0.
        const order = await completedCheckout(customer, admin, () =>
            publishCartCheckedOut('customer', product, 1, undefined, { withProductDetails: false }));

        // AC-6: the order exists, and its line has no name (not "Unknown") and a price of 0.
        expect(order.items).toHaveLength(1);
        expect(order.items[0]).toMatchObject({ productId: product.id, productName: null, price: 0, count: 1 });

        // AC-9: the SPA shows a translated placeholder and no line total.
        await page.goto(`/orders/${order.id}`);
        const item = page.locator('.order-item');
        await expect(item).toHaveCount(1);
        await expect(item.locator('.item-name')).toHaveText('Product details unavailable');
        await expect(item.locator('.item-price')).toHaveText('N/A');

        await switchToVietnamese(page);
        await expect(item.locator('.item-name')).toHaveText('Không có thông tin sản phẩm');
        await expect(item.locator('.item-price')).toHaveText('Không có');
        // A missing key renders as the key itself, e.g. "orders.productUnavailable".
        await expect(page.locator('.order-details-page')).not.toContainText(/\b(orders|common)\.[a-zA-Z]/);

        // AC-10: Mango.Web reads the same API server-side. Signed in as the customer through the
        // identity provider's login form, the same flow under Duende and OpenIddict. Inside a test,
        // browser.newContext() inherits the describe's `use` options, storageState included, so
        // without an explicitly empty one it would carry the customer's provider session cookie:
        // the provider would sign in silently and the login form would never appear.
        const webContext = await browser.newContext({ storageState: { cookies: [], origins: [] }, ignoreHTTPSErrors: true });
        try {
            const web = await webContext.newPage();
            await web.goto(`${env.webUrl}/Home/Login`);
            await web.locator('#Username').fill(accounts.customer.userName);
            await web.locator('#Password').fill(accounts.customer.password);
            await web.locator('button[value="login"]').click();
            await expect(web).toHaveURL(url => url.origin === new URL(env.webUrl).origin, { timeout: 60_000 });

            await web.goto(`${env.webUrl}/Order/Details/${order.id}`);
            const row = web.getByRole('table', { name: 'Order items' }).locator('tbody tr');
            await expect(row).toHaveCount(1);
            const cells = row.locator('td');
            await expect(cells.nth(1)).toHaveText('Product details unavailable');
            await expect(cells.nth(2)).toHaveText('1');
            await expect(cells.nth(3)).toHaveText('N/A');
            await expect(cells.nth(4)).toHaveText('N/A');
        } finally {
            await webContext.close();
        }
    });
});
