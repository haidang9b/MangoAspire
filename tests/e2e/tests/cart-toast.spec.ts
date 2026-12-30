import type { Locator, Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { env, storageStatePath } from '../support/env';
import { emptyCart, findProductInStock, getCartLines, oidcUser, type Product } from '../support/api';

// CART-TOAST-001: specs/cart-add-toast/acceptance-criteria.md
// BUG-TOAST-001: specs/toast-placement/acceptance-criteria.md
//
// Add to Cart on the product details page shows a toast away from the page's main action: in the
// bottom-left corner above 900px, where the pages have two columns, and above the chat button below
// that, across the whole width on phones. Timer cases pause the page clock, so 3 s and 5 s pass only
// on page.clock.runFor.
//
// The product is faked: which one is first in stock changes with every run, and the length of its
// name and description decides where the button and the toast end up.

const spaOrigin = new URL(env.spaUrl).origin;
const cors = { 'access-control-allow-origin': spaOrigin };

const addedText = (quantity: number, name: string) => `Added ${quantity} × ${name} to your cart`;
const failedText = "Couldn't add to cart, please try again.";
const refused = { body: { isError: true, errorMessage: 'refused', data: false } };
const accepted = { body: { isError: false, data: true } };

interface ProductPage extends Product {
    description: string;
    imageUrl: string;
    catalogTypeId: number;
}

/** The product the bug was reported on: its toast is two lines long at every width above 480px. */
const kebab: ProductPage = {
    id: 'e2e-toast-kebab',
    name: 'Chicken Seekh Kebab',
    price: 14.99,
    description: 'Minced chicken mixed with fresh herbs and spices, molded onto skewers and grilled in tandoor. '
        + 'Served with mint chutney and onion rings.',
    imageUrl: 'data:image/gif;base64,R0lGODlhAQABAAAAACwAAAAAAQABAAACADs=',
    catalogTypeId: 1,
    stock: 20,
};

const laptopWindows = [
    { width: 1280, height: 720 },
    { width: 1366, height: 650 },
    { width: 1536, height: 730 },
    { width: 1440, height: 780 },
];

/** Windows with one-column pages, from just above the phone layout to just below the desktop one. */
const tabletWidths = [481, 768, 900];

const addButton = (page: Page) => page.locator('.product-details__btns button.btn-primary');
const checkoutButton = (page: Page) => page.locator('.cart-page__btn--checkout');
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

/** Opens the page of a faked product and waits until it is ready to add (signed in: the chat button is there). */
async function openProduct(page: Page, product: ProductPage = kebab, signedIn = true): Promise<void> {
    await page.route(`${env.gatewayUrl}/api/products/${encodeURIComponent(product.id)}`, route =>
        route.fulfill({ headers: cors, json: { isError: false, data: product } }));
    await page.goto(`/product/${encodeURIComponent(product.id)}`);
    await expect(addButton(page)).toBeEnabled();
    if (signedIn) await expect(page.locator('.chat-toggle-btn')).toBeVisible();
    // The fonts move the button when they arrive.
    await page.evaluate(async () => { await document.fonts.ready; });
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

/** The messages of the toasts that cover any part of `target`. Fails when no toast is showing. */
async function toastsOver(page: Page, target: Locator): Promise<string[]> {
    const covered = await boxOf(target);
    const over: string[] = [];
    const showing = await toasts(page).all();
    if (showing.length === 0) throw new Error('No toast is showing, so nothing can be covered.');
    for (const toast of showing) {
        const box = await boxOf(toast);
        if (box.x < covered.x + covered.width && covered.x < box.x + box.width
            && box.y < covered.y + covered.height && covered.y < box.y + box.height) {
            over.push(await toast.locator('.toast__message').innerText());
        }
    }
    return over;
}

/** What a click on the middle of `target` lands on, with the page scrolled to its end. */
async function hitAtPageEnd(page: Page, target: Locator): Promise<'toast' | 'target' | 'other'> {
    await page.evaluate(() => window.scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' }));
    await boxOf(toasts(page).first());
    return target.evaluate(element => {
        const box = element.getBoundingClientRect();
        const hit = document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2);
        if (hit?.closest('.toast')) return 'toast';
        return element.contains(hit) ? 'target' : 'other';
    });
}

/** The layout size, without scrollbars: what the toasts' fixed position is measured from. */
const layoutSize = (page: Page) => page.evaluate(() => ({
    width: document.documentElement.clientWidth,
    height: document.documentElement.clientHeight,
}));

/** Opens the cart page with two faked lines; removing one is refused, which shows an error toast. */
async function openCart(page: Page): Promise<void> {
    const line = (id: string) => ({ id, count: 1, product: { ...kebab, id: `product-${id}` } });
    const cart = {
        cartHeader: { id: 'e2e-toast-cart', userId: oidcUser('customer').profile.sub, couponCode: '' },
        cartDetails: [line('first'), line('second')],
    };
    await page.route(`${env.gatewayUrl}/api/carts/${oidcUser('customer').profile.sub}`, route =>
        route.fulfill({ headers: cors, json: { isError: false, data: cart } }));
    await page.route(`${env.gatewayUrl}/api/carts/item/*`, route => route.fulfill({ headers: cors, json: refused.body }));
    await page.goto('/cart');
    await expect(checkoutButton(page)).toBeVisible();
    await page.evaluate(async () => { await document.fonts.ready; });
}

async function setQuantity(page: Page, quantity: number): Promise<void> {
    await page.locator('#quantity').fill(String(quantity));
}

test.describe('add-to-cart toast, signed in', () => {
    test.use({ storageState: storageStatePath('customer') });

    test.beforeEach(async ({ page }) => {
        await answerAddToCart(page, accepted);
    });

    for (const size of [{ width: 1280, height: 720 }, { width: 901, height: 740 }]) {
        test(`shows the toast in the bottom-left corner at ${size.width}x${size.height}`, async ({ page }) => {
            await page.setViewportSize(size);
            await page.clock.install();
            await openProduct(page);
            await pauseClock(page);

            await addButton(page).press('Enter');

            const toast = page.getByRole('status').filter({ hasText: addedText(1, kebab.name) });
            await expect(toast).toBeVisible();
            const box = await boxOf(toast);
            expect(Math.abs(box.x - 30)).toBeLessThanOrEqual(1);
            expect(Math.abs((await layoutSize(page)).height - (box.y + box.height) - 30)).toBeLessThanOrEqual(1);
            expect(await toastsOver(page, page.locator('.chat-toggle-btn'))).toEqual([]);
        });
    }

    for (const width of tabletWidths) {
        test(`shows the toast above the chat button, off Add to Cart, at ${width}px`, async ({ page }) => {
            await page.setViewportSize({ width, height: 740 });
            await page.clock.install();
            await openProduct(page);
            await pauseClock(page);
            const chatButton = await boxOf(page.locator('.chat-toggle-btn'));

            await addButton(page).press('Enter');
            await expect(toasts(page)).toHaveCount(1);

            expect(await hitAtPageEnd(page, addButton(page))).toBe('target');
            const box = await boxOf(toasts(page));
            expect(Math.abs((await layoutSize(page)).width - (box.x + box.width) - 30)).toBeLessThanOrEqual(1);
            expect(Math.abs(chatButton.y - (box.y + box.height) - 14)).toBeLessThanOrEqual(1);
        });

        test(`leaves Proceed to Checkout clickable at ${width}px`, async ({ page }) => {
            await page.setViewportSize({ width, height: 740 });
            await page.clock.install();
            await openCart(page);
            await pauseClock(page);

            await page.locator('.cart-item__remove').first().click();
            await expect(toasts(page)).toHaveCount(1);

            expect(await hitAtPageEnd(page, checkoutButton(page))).toBe('target');
        });
    }

    for (const size of laptopWindows) {
        test(`leaves Add to Cart free at ${size.width}x${size.height}`, async ({ page }) => {
            await page.setViewportSize(size);
            await page.clock.install();
            await openProduct(page);
            await pauseClock(page);

            for (const shown of [1, 2, 3]) {
                // From the keyboard: Playwright's click would wait for a covered button.
                await addButton(page).press('Enter');
                await expect(toasts(page)).toHaveCount(shown);
                expect(await toastsOver(page, addButton(page)), `with ${shown} shown`).toEqual([]);
            }
            // One line is 21px: the name must stay long enough to wrap.
            expect((await boxOf(messages(page).first())).height).toBeGreaterThan(30);
        });

        test(`leaves Proceed to Checkout free at ${size.width}x${size.height}`, async ({ page }) => {
            await page.setViewportSize(size);
            await page.clock.install();
            await openCart(page);
            await pauseClock(page);

            for (const shown of [1, 2, 3]) {
                await page.locator('.cart-item__remove').first().click();
                await expect(toasts(page)).toHaveCount(shown);
                expect(await toastsOver(page, checkoutButton(page)), `with ${shown} shown`).toEqual([]);
            }
        });
    }

    // Real mouse presses at one spot, as a shopper makes them. Playwright's click() would wait for the
    // toast to go away, and so hide a lost click.
    test('counts every one of four quick clicks', async ({ page }) => {
        const adds: string[] = [];
        page.on('request', request => {
            if (request.method() === 'POST' && request.url() === `${env.gatewayUrl}/api/carts`) adds.push(request.url());
        });
        await page.setViewportSize({ width: 1280, height: 720 });
        await openProduct(page);
        const button = await boxOf(addButton(page));

        await page.mouse.move(button.x + button.width / 2, button.y + button.height / 2);
        for (const click of [1, 2, 3, 4]) {
            await page.mouse.down();
            await page.mouse.up();
            await expect.poll(() => adds.length, { message: `adds after click ${click}`, timeout: 5000 }).toBe(click);
            await expect(toasts(page)).toHaveCount(Math.min(click, 3));
        }
    });

    test('opens the cart from the toast', async ({ page }) => {
        await openProduct(page);
        await addButton(page).click();

        await toasts(page).getByRole('link', { name: 'View cart' }).click();

        await expect(page).toHaveURL(/\/cart$/);
        await expect(toasts(page)).toHaveCount(0);
    });

    test('reports a refused add', async ({ page }) => {
        await answerAddToCart(page, refused);
        await openProduct(page);

        await addButton(page).click();

        await expect(page.getByRole('alert').filter({ hasText: failedText })).toBeVisible();
        await expect(page.locator('.toast--success')).toHaveCount(0);
    });

    test('reports a failed request', async ({ page }) => {
        await answerAddToCart(page, { status: 503 });
        await openProduct(page);

        await addButton(page).click();

        await expect(page.getByRole('alert').filter({ hasText: failedText })).toBeVisible();
        await expect(page.locator('.toast--success')).toHaveCount(0);
    });

    test('closes on the close button', async ({ page }) => {
        await openProduct(page);
        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(1);

        await toasts(page).getByRole('button', { name: 'Close' }).click();

        await expect(toasts(page)).toHaveCount(0);
    });

    test('closes on its own after 3 s or 5 s', async ({ page }) => {
        await page.clock.install();
        await openProduct(page);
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
        await openProduct(page);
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
        await openProduct(page);
        await pauseClock(page);
        const spot = { x: 30 + 180, y: (await layoutSize(page)).height - 30 - 20 };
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
        await page.clock.install();
        await openProduct(page);
        await pauseClock(page);

        for (const quantity of [1, 2, 3, 4]) {
            await setQuantity(page, quantity);
            await addButton(page).click();
            await expect(page.getByRole('status').filter({ hasText: addedText(quantity, kebab.name) })).toBeVisible();
        }

        await expect(messages(page)).toHaveText([
            addedText(2, kebab.name),
            addedText(3, kebab.name),
            addedText(4, kebab.name),
        ]);
    });

    test('keeps each toast on its own timer', async ({ page }) => {
        await page.clock.install();
        await openProduct(page);
        await pauseClock(page);

        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(1);
        await page.clock.runFor(2000);
        await setQuantity(page, 2);
        await addButton(page).click();
        await expect(toasts(page)).toHaveCount(2);

        await page.clock.runFor(1000);
        await expect(messages(page)).toHaveText([addedText(2, kebab.name)]);
        await page.clock.runFor(2000);
        await expect(toasts(page)).toHaveCount(0);
    });

    for (const width of [375, 480]) {
        test(`fits a narrow window of ${width}px`, async ({ page }) => {
            await page.setViewportSize({ width, height: 740 });
            await openProduct(page);
            const chatButton = await boxOf(page.locator('.chat-toggle-btn'));

            await addButton(page).click();

            const toast = page.locator('.toast--success');
            await expect(toast).toBeVisible();
            const box = await boxOf(toast);
            expect(Math.abs(box.x - 16)).toBeLessThanOrEqual(1);
            expect(Math.abs(box.width - ((await layoutSize(page)).width - 32))).toBeLessThanOrEqual(1);
            expect(Math.abs(chatButton.y - (box.y + box.height) - 14)).toBeLessThanOrEqual(1);
        });
    }

    test('draws over the open chat window', async ({ page }) => {
        // On a phone the two overlap; on a desktop they sit in opposite corners.
        await page.setViewportSize({ width: 375, height: 740 });
        await openProduct(page);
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
        await openProduct(page);
        const selector = page.locator('nav.navbar select').filter({ has: page.locator('option[value="vi"]') });
        await selector.selectOption('vi');

        await addButton(page).click();
        const toast = page.getByRole('status').filter({ hasText: `Đã thêm 1 × ${kebab.name} vào giỏ hàng` });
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
        await openProduct(page, { ...kebab, name: oddName });

        await addButton(page).click();

        const toast = page.locator('.toast--success');
        await expect(toast).toContainText(addedText(1, oddName));
        await expect(toast.locator('b')).toHaveCount(0);
        const box = await boxOf(toast);
        expect(box.width).toBeLessThanOrEqual(360.5);
        expect(box.x + box.width).toBeLessThanOrEqual((await layoutSize(page)).width);
    });

    test('keeps the toast and its timer across navigation', async ({ page }) => {
        await page.clock.install();
        await openProduct(page);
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

// The one test that reaches the cart service. The page still shows the faked name, description and stock,
// under a real product's id; the service checks that the product exists, not its stock.
test.describe('add-to-cart toast, real cart', () => {
    test.use({ storageState: storageStatePath('customer') });

    test.beforeEach(async ({ gateway }) => {
        await emptyCart(await gateway('customer'), 'customer');
    });

    test.afterEach(async ({ gateway }) => {
        await emptyCart(await gateway('customer'), 'customer');
    });

    test('confirms an add that reached the cart', async ({ page, gateway }) => {
        const customer = await gateway('customer');
        const { id } = await findProductInStock(customer, 0);
        await openProduct(page, { ...kebab, id });

        await setQuantity(page, 2);
        await addButton(page).click();

        await expect(page.getByRole('status').filter({ hasText: addedText(2, kebab.name) })).toBeVisible();
        const lines = await getCartLines(customer, 'customer');
        expect(lines.map(({ productId, count }) => ({ productId, count }))).toEqual([{ productId: id, count: 2 }]);
    });
});

test.describe('add-to-cart toast, signed out', () => {
    test('starts sign-in and shows no toast', async ({ page }) => {
        const cartPosts: string[] = [];
        page.on('request', request => {
            if (request.method() === 'POST' && request.url().startsWith(`${env.gatewayUrl}/api/carts`)) {
                cartPosts.push(request.url());
            }
        });
        await openProduct(page, kebab, false);

        await addButton(page).click();

        await page.waitForURL(url => url.origin !== spaOrigin);
        expect(cartPosts).toEqual([]);
    });
});
