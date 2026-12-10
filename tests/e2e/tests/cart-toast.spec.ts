import type { Locator, Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { env, storageStatePath } from '../support/env';
import { emptyCart, findProductInStock, type Product, type ResultModel } from '../support/api';

// CART-TOAST-001: specs/cart-add-toast/acceptance-criteria.md
//
// Add to Cart on the product details page shows a toast in the bottom-right corner, stacked above
// the chat button. Timer cases pause the page clock, so 3 s and 5 s pass only on page.clock.runFor.

const spaOrigin = new URL(env.spaUrl).origin;
const cors = { 'access-control-allow-origin': spaOrigin };

const addedText = (quantity: number, name: string) => `Added ${quantity} × ${name} to your cart`;
const failedText = "Couldn't add to cart, please try again.";
const refused = { body: { isError: true, errorMessage: 'refused', data: false } };
const accepted = { body: { isError: false, data: true } };

const addButton = (page: Page) => page.locator('.product-details__btns button.btn-primary');
const toasts = (page: Page) => page.locator('.toast-viewport .toast');
/** Each toast's message alone, without its View cart link and close button. */
const messages = (page: Page) => toasts(page).locator('.toast__message');

/** Answers POST /api/carts with `body` (or a bare `status`), so the cart service is never called. */
async function answerAddToCart(page: Page, answer: { status?: number; body?: unknown }): Promise<void> {
    await page.route(`${env.gatewayUrl}/api/carts`, async route => {
        if (route.request().method() !== 'POST') {
            await route.fallback();
            return;
        }
        await route.fulfill({
            status: answer.status ?? 200,
            headers: cors,
            contentType: 'application/json',
            body: JSON.stringify(answer.body ?? {}),
        });
    });
}

/** Opens the product page and waits until it is ready to add (signed in: the chat button is there). */
async function openProduct(page: Page, product: Product, signedIn = true): Promise<void> {
    await page.goto(`/product/${encodeURIComponent(product.id)}`);
    await expect(addButton(page)).toBeEnabled();
    if (signedIn) await expect(page.locator('.chat-toggle-btn')).toBeVisible();
}

/** Pauses the page clock a second ahead of the page's own time; timers then fire only on runFor. */
async function pauseClock(page: Page): Promise<void> {
    const pageNow = await page.evaluate(() => Date.now());
    await page.clock.pauseAt(pageNow + 1000);
}

/** The element's box once its animations are done: a toast slides in, and the box includes the transform. */
async function boxOf(locator: Locator): Promise<{ x: number; y: number; width: number; height: number }> {
    await locator.evaluate(element => Promise.all(element.getAnimations().map(animation => animation.finished)));
    const box = await locator.boundingBox();
    if (!box) throw new Error('The element has no bounding box.');
    return box;
}

/** The layout width, without a scrollbar: what `right: 30px` is measured from. */
const layoutWidth = (page: Page) => page.evaluate(() => document.documentElement.clientWidth);

async function setQuantity(page: Page, quantity: number): Promise<void> {
    await page.locator('#quantity').fill(String(quantity));
}

test.describe('add-to-cart toast, signed in', () => {
    test.use({ storageState: storageStatePath('customer') });

    let product: Product;

    test.beforeEach(async ({ gateway }) => {
        const customer = await gateway('customer');
        product = await findProductInStock(customer, 4);
        await emptyCart(customer, 'customer');
    });

    test.afterEach(async ({ gateway }) => {
        await emptyCart(await gateway('customer'), 'customer');
    });

    test('confirms the add with a toast above the chat button', async ({ page }) => {
        await openProduct(page, product);
        const chatButton = await boxOf(page.locator('.chat-toggle-btn'));

        await setQuantity(page, 2);
        await addButton(page).click();

        const toast = page.getByRole('status').filter({ hasText: addedText(2, product.name) });
        await expect(toast).toBeVisible();
        const box = await boxOf(toast);
        expect(box.y + box.height).toBeLessThan(chatButton.y);
        expect((await layoutWidth(page)) - (box.x + box.width)).toBeLessThanOrEqual(40);
    });

    test('opens the cart from the toast', async ({ page }) => {
        await openProduct(page, product);
        await addButton(page).click();

        await toasts(page).getByRole('link', { name: 'View cart' }).click();

        await expect(page).toHaveURL(/\/cart$/);
        await expect(toasts(page)).toHaveCount(0);
    });

    test('reports a refused add', async ({ page }) => {
        await answerAddToCart(page, refused);
        await openProduct(page, product);

        await addButton(page).click();

        await expect(page.getByRole('alert').filter({ hasText: failedText })).toBeVisible();
        await expect(page.locator('.toast--success')).toHaveCount(0);
    });

    test('reports a failed request', async ({ page }) => {
        await answerAddToCart(page, { status: 503 });
        await openProduct(page, product);

        await addButton(page).click();

        await expect(page.getByRole('alert').filter({ hasText: failedText })).toBeVisible();
        await expect(page.locator('.toast--success')).toHaveCount(0);
    });

    test('closes on the close button', async ({ page }) => {
        await openProduct(page, product);
        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(1);

        await toasts(page).getByRole('button', { name: 'Close' }).click();

        await expect(toasts(page)).toHaveCount(0);
    });

    test('closes on its own after 3 s or 5 s', async ({ page }) => {
        await page.clock.install();
        await openProduct(page, product);
        await pauseClock(page);

        await addButton(page).click();
        await expect(page.locator('.toast--success')).toBeVisible();
        await page.clock.runFor(2999);
        await expect(page.locator('.toast--success')).toBeVisible();
        await page.clock.runFor(1);
        await expect(toasts(page)).toHaveCount(0);

        await answerAddToCart(page, refused);
        await addButton(page).click();
        await expect(page.locator('.toast--error')).toBeVisible();
        await page.clock.runFor(4999);
        await expect(page.locator('.toast--error')).toBeVisible();
        await page.clock.runFor(1);
        await expect(toasts(page)).toHaveCount(0);
    });

    test('pauses while hovered or focused', async ({ page }) => {
        await page.clock.install();
        await openProduct(page, product);
        await pauseClock(page);

        await addButton(page).click();
        await toasts(page).hover();
        await page.clock.runFor(10_000);
        await expect(toasts(page)).toHaveCount(1);
        await page.mouse.move(0, 0);
        await page.clock.runFor(2999);
        await expect(toasts(page)).toHaveCount(1);
        await page.clock.runFor(1);
        await expect(toasts(page)).toHaveCount(0);

        await addButton(page).click();
        await toasts(page).getByRole('link', { name: 'View cart' }).focus();
        await page.clock.runFor(10_000);
        await expect(toasts(page)).toHaveCount(1);
        await addButton(page).focus();
        await page.clock.runFor(3000);
        await expect(toasts(page)).toHaveCount(0);
    });

    // A toast that appears under a pointer which hasn't moved (the shopper just clicked Add to Cart
    // there) gets a mouseenter from the browser. Only real pointer movement may pause its timer.
    test('closes on time when it appears under a resting pointer', async ({ page }) => {
        await page.clock.install();
        await openProduct(page, product);
        await pauseClock(page);
        const spot = await page.evaluate(() => ({
            x: document.documentElement.clientWidth - 30 - 180,
            y: document.documentElement.clientHeight - 104 - 20,
        }));
        await page.mouse.move(spot.x, spot.y);

        // Pressed from the keyboard, so the pointer stays where the toast is about to appear.
        await addButton(page).focus();
        await page.keyboard.press('Enter');
        await expect(toasts(page)).toHaveCount(1);
        expect(await page.evaluate(({ x, y }) => !!document.elementFromPoint(x, y)?.closest('.toast'), spot)).toBe(true);
        // Real time (the page clock is paused) for the browser to update hover for the new element.
        await page.waitForTimeout(500);

        await page.clock.runFor(3000);
        await expect(toasts(page)).toHaveCount(0);
    });

    test('stacks at most three toasts, newest at the bottom', async ({ page }) => {
        await answerAddToCart(page, accepted);
        await page.clock.install();
        await openProduct(page, product);
        await pauseClock(page);

        for (const quantity of [1, 2, 3, 4]) {
            await setQuantity(page, quantity);
            await addButton(page).click();
            await expect(page.getByRole('status').filter({ hasText: addedText(quantity, product.name) })).toBeVisible();
        }

        await expect(messages(page)).toHaveText([
            addedText(2, product.name),
            addedText(3, product.name),
            addedText(4, product.name),
        ]);
    });

    test('keeps each toast on its own timer', async ({ page }) => {
        await answerAddToCart(page, accepted);
        await page.clock.install();
        await openProduct(page, product);
        await pauseClock(page);

        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(1);
        await page.clock.runFor(2000);
        await setQuantity(page, 2);
        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(2);

        await page.clock.runFor(1000);
        await expect(messages(page)).toHaveText([addedText(2, product.name)]);
        await page.clock.runFor(2000);
        await expect(toasts(page)).toHaveCount(0);
    });

    test('fits a narrow window', async ({ page }) => {
        await page.setViewportSize({ width: 375, height: 740 });
        await openProduct(page, product);
        const chatButton = await boxOf(page.locator('.chat-toggle-btn'));

        await addButton(page).click();

        const toast = page.locator('.toast--success');
        await expect(toast).toBeVisible();
        const box = await boxOf(toast);
        expect(Math.abs(box.x - 16)).toBeLessThanOrEqual(1);
        expect(Math.abs(box.width - ((await layoutWidth(page)) - 32))).toBeLessThanOrEqual(1);
        expect(box.y + box.height).toBeLessThan(chatButton.y);
    });

    test('draws over the open chat window', async ({ page }) => {
        await openProduct(page, product);
        await page.locator('.chat-toggle-btn').click();
        await expect(page.locator('.chat-window')).toBeVisible();

        // The open chat window can cover the button, so press it from the keyboard.
        await addButton(page).focus();
        await page.keyboard.press('Enter');

        await expect(page.locator('.toast--success')).toBeVisible();
        await expect(page.locator('.toast-viewport')).toHaveCSS('z-index', '2100');
        // A click on a covered element fails Playwright's hit-target check.
        await toasts(page).getByRole('button', { name: 'Close' }).click();
        await expect(toasts(page)).toHaveCount(0);
    });

    test('speaks Vietnamese', async ({ page }) => {
        await openProduct(page, product);
        const selector = page.locator('nav.navbar select').filter({ has: page.locator('option[value="vi"]') });
        await selector.selectOption('vi');

        await addButton(page).click();
        const toast = page.getByRole('status').filter({ hasText: `Đã thêm 1 × ${product.name} vào giỏ hàng` });
        await expect(toast).toBeVisible();
        await expect(toast.getByRole('link', { name: 'Xem giỏ hàng' })).toBeVisible();
        await toast.getByRole('button', { name: 'Đóng' }).click();
        await expect(toasts(page)).toHaveCount(0);

        await answerAddToCart(page, refused);
        await addButton(page).click();
        await expect(page.getByRole('alert').filter({ hasText: 'Không thể thêm vào giỏ hàng, vui lòng thử lại.' })).toBeVisible();
    });

    test('renders an odd product name as plain text inside the toast', async ({ page }) => {
        const oddName = 'Tom & Jerry <b>Mango</b> ' + 'x'.repeat(130);
        await page.route(`${env.gatewayUrl}/api/products/${encodeURIComponent(product.id)}`, async route => {
            const response = await route.fetch();
            const body = (await response.json()) as ResultModel<Product>;
            await route.fulfill({ response, json: { ...body, data: { ...body.data, name: oddName } } });
        });
        await answerAddToCart(page, accepted);
        await openProduct(page, product);

        await addButton(page).click();

        const toast = page.locator('.toast--success');
        await expect(toast).toContainText(addedText(1, oddName));
        await expect(toast.locator('b')).toHaveCount(0);
        const box = await boxOf(toast);
        expect(box.width).toBeLessThanOrEqual(360.5);
        expect(box.x + box.width).toBeLessThanOrEqual(await layoutWidth(page));
    });

    test('keeps the toast and its timer across navigation', async ({ page }) => {
        await page.clock.install();
        await openProduct(page, product);
        await pauseClock(page);

        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(1);
        await page.locator('.back-link').click();

        await expect(page).toHaveURL(`${spaOrigin}/`);
        await expect(toasts(page)).toHaveCount(1);
        await page.clock.runFor(3000);
        await expect(toasts(page)).toHaveCount(0);
    });
});

test.describe('add-to-cart toast, signed out', () => {
    test('starts sign-in and shows no toast', async ({ page, gateway }) => {
        const product = await findProductInStock(await gateway(), 1);
        const cartPosts: string[] = [];
        page.on('request', request => {
            if (request.method() === 'POST' && request.url().startsWith(`${env.gatewayUrl}/api/carts`)) {
                cartPosts.push(request.url());
            }
        });
        await openProduct(page, product, false);

        await addButton(page).click();

        await page.waitForURL(url => url.origin !== spaOrigin);
        expect(cartPosts).toEqual([]);
    });
});
