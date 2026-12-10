import type { Locator, Page } from '@playwright/test';
import { test, expect } from '../support/fixtures';
import { storageStatePath } from '../support/env';

// PERF-SPA-001 (specs/perf-spa/). The AppHost serves the SPA through the Vite dev server, which
// sends every source module as its own URL (/src/pages/CartPage/CartPage.tsx,
// /src/locales/vi/translation.json); the patterns also match the production chunk names.

const SEARCH_PLACEHOLDER = 'Search products...';
const SHOPPER_PAGE_MODULE = /\/(CartPage|CheckoutPage|ConfirmationPage|OrdersPage|OrderDetailsPage)[/.-]/;
const VIETNAMESE_LOCALE = /\/locales\/vi\/translation\.json|\/assets\/translation-[\w-]+\.js/;
const REACT_HOOK_FORM = /react-hook-form/;

/** The `search` of every product-list request (GET /api/products) from now on. */
function recordProductSearches(page: Page): string[] {
    const searches: string[] = [];
    page.on('request', request => {
        const url = new URL(request.url());
        if (request.method() === 'GET' && url.pathname === '/api/products' && url.searchParams.has('search')) {
            searches.push(url.searchParams.get('search') ?? '');
        }
    });
    return searches;
}

/** The path of every request from now on. */
function recordRequestPaths(page: Page): string[] {
    const paths: string[] = [];
    page.on('request', request => paths.push(new URL(request.url()).pathname));
    return paths;
}

/** How many placehold.co requests the page has made; reset `count` to start over. */
interface PlaceholderRequests { count: number }

/**
 * Fails every product image. The placehold.co fallback fails too (`placeholder: 'fail'`) or gets a
 * tiny SVG (`'ok'`).
 */
async function failProductImages(page: Page, placeholder: 'fail' | 'ok'): Promise<PlaceholderRequests> {
    const requests: PlaceholderRequests = { count: 0 };
    await page.route('**/*', route => {
        const request = route.request();
        if (request.resourceType() !== 'image') return route.fallback();
        if (request.url().startsWith('https://placehold.co/')) {
            requests.count++;
            return placeholder === 'ok'
                ? route.fulfill({ status: 200, contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="4" height="4"/>' })
                : route.fulfill({ status: 404, body: '' });
        }
        return route.fulfill({ status: 404, body: '' });
    });
    return requests;
}

/**
 * The fallback loop is gone if placeholder requests stop: some arrive, then the total holds for 2 s
 * after a 1 s settle, and is at most one per image. Placeholder URLs are not unique per image (the
 * admin one uses the name's first letter), so there is no per-URL count.
 */
async function expectPlaceholderRequestsToStop(page: Page, requests: PlaceholderRequests, images: Locator): Promise<void> {
    await expect.poll(() => requests.count).toBeGreaterThan(0);
    await page.waitForTimeout(1_000);
    const settled = requests.count;
    await page.waitForTimeout(2_000);
    expect(requests.count, 'placeholder requests kept coming').toBe(settled);
    expect(settled).toBeLessThanOrEqual(await images.count());
}

/** Counts how often an element matching `selector` is inserted from now on (window.__inserted). */
async function countInsertions(page: Page, selector: string): Promise<void> {
    await page.evaluate(sel => {
        const w = window as unknown as { __inserted: number };
        w.__inserted = 0;
        new MutationObserver(records => {
            for (const record of records) {
                for (const node of record.addedNodes) {
                    if (node instanceof HTMLElement && node.matches(sel)) w.__inserted++;
                }
            }
        }).observe(document.body, { childList: true, subtree: true });
    }, selector);
}

const insertions = (page: Page) => page.evaluate(() => (window as unknown as { __inserted: number }).__inserted);

test.describe('search waits for a pause in typing (AC-1, AC-2)', () => {
    test('typing a query sends one request, for the whole query, and shows the skeletons once', async ({ page }) => {
        await page.goto('/');
        await expect(page.locator('.product-card').first()).toBeVisible();
        const searches = recordProductSearches(page);
        await countInsertions(page, '.products-page__skeleton-grid');

        await page.getByPlaceholder(SEARCH_PLACEHOLDER).pressSequentially('zzq', { delay: 50 });

        await expect(page).toHaveURL(/[?&]search=zzq(&|$)/);
        await page.waitForTimeout(1_000);
        expect(searches).toEqual(['zzq']);
        expect(await insertions(page)).toBe(1);
    });

    test('deleting what was typed before the pause sends nothing', async ({ page }) => {
        await page.goto('/');
        await expect(page.locator('.product-card').first()).toBeVisible();
        const searches = recordProductSearches(page);

        const box = page.getByPlaceholder(SEARCH_PLACEHOLDER);
        await box.press('x');
        await box.press('Backspace');

        await page.waitForTimeout(1_000);
        expect(searches).toEqual([]);
        await expect(page).not.toHaveURL(/search=/);
    });

    test('the box follows the URL: the brand link clears it, Back and Forward restore it', async ({ page }) => {
        await page.goto('/?search=zzq');
        const box = page.getByPlaceholder(SEARCH_PLACEHOLDER);
        await expect(box).toHaveValue('zzq');

        await page.locator('.navbar__brand').click();
        await expect(page).not.toHaveURL(/search=/);
        await expect(box).toHaveValue('');

        await page.goBack();
        await expect(page).toHaveURL(/[?&]search=zzq(&|$)/);
        await expect(box).toHaveValue('zzq');

        await page.goForward();
        await expect(page).not.toHaveURL(/search=/);
        await expect(box).toHaveValue('');
    });

    test.describe('on the product admin list', () => {
        test.use({ storageState: storageStatePath('admin') });

        test('typing a query sends one request, for the whole query', async ({ page }) => {
            await page.goto('/admin/products');
            await expect(page.locator('.admin-table')).toBeVisible();
            const searches = recordProductSearches(page);

            await page.getByPlaceholder(SEARCH_PLACEHOLDER).pressSequentially('zzq', { delay: 50 });

            await expect(page).toHaveURL(/[?&]search=zzq(&|$)/);
            await page.waitForTimeout(1_000);
            expect(searches).toEqual(['zzq']);
        });
    });
});

test.describe('product images (AC-3, AC-4)', () => {
    test('list images load lazily; the details image does not', async ({ page }) => {
        await page.goto('/');
        const card = page.locator('.product-card').first();
        await expect(card.locator('.product-card__img')).toHaveAttribute('loading', 'lazy');
        await expect(card.locator('.product-card__img')).toHaveAttribute('decoding', 'async');

        await card.locator('a[href^="/product/"]').click();
        await expect(page.locator('.product-details__image')).toBeVisible();
        await expect(page.locator('.product-details__image')).not.toHaveAttribute('loading');
    });

    test('a broken image shows the placeholder', async ({ page }) => {
        await failProductImages(page, 'ok');
        await page.goto('/');
        const img = page.locator('.product-card__img').first();
        await expect(img).toHaveAttribute('src', /^https:\/\/placehold\.co\//);
        await expect.poll(() => img.evaluate(el => (el as HTMLImageElement).naturalWidth)).toBeGreaterThan(0);
    });

    test('a failing placeholder stops being requested, on the list and on the details page', async ({ page }) => {
        const requests = await failProductImages(page, 'fail');

        await page.goto('/');
        await expect(page.locator('.product-card').first()).toBeVisible();
        await expectPlaceholderRequestsToStop(page, requests, page.locator('.product-card__img'));

        requests.count = 0;
        await page.locator('.product-card a[href^="/product/"]').first().click();
        await expect(page.locator('.product-details__image')).toBeVisible();
        await expectPlaceholderRequestsToStop(page, requests, page.locator('.product-details__image'));
    });

    test.describe('on the product admin list', () => {
        test.use({ storageState: storageStatePath('admin') });

        test('thumbnails load lazily and a failing placeholder stops being requested', async ({ page }) => {
            const requests = await failProductImages(page, 'fail');

            await page.goto('/admin/products');
            const thumbs = page.locator('.admin-table__thumb');
            await expect(thumbs.first()).toHaveAttribute('loading', 'lazy');
            await expect(thumbs.first()).toHaveAttribute('decoding', 'async');
            await expectPlaceholderRequestsToStop(page, requests, thumbs);
        });
    });
});

test.describe('code that loads on demand (AC-9 download part, AC-11, AC-17)', () => {
    test('a first visit downloads no Vietnamese; picking VI downloads it once', async ({ page }) => {
        const paths = recordRequestPaths(page);
        await page.goto('/');
        await expect(page.locator('.product-card').first()).toBeVisible();
        expect(paths.filter(p => VIETNAMESE_LOCALE.test(p))).toEqual([]);

        const selector = page.getByRole('combobox', { name: 'Language' });
        await selector.selectOption('vi');
        await expect(page.getByRole('button', { name: 'Đăng nhập', exact: true })).toBeVisible();
        expect(paths.filter(p => VIETNAMESE_LOCALE.test(p))).toHaveLength(1);

        await page.getByRole('combobox', { name: 'Ngôn ngữ' }).selectOption('en');
        await expect(page.getByRole('button', { name: 'Login', exact: true })).toBeVisible();
        await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');
        await expect(page.getByRole('button', { name: 'Đăng nhập', exact: true })).toBeVisible();
        expect(paths.filter(p => VIETNAMESE_LOCALE.test(p))).toHaveLength(1);
    });

    test.describe('as a signed-in shopper', () => {
        test.use({ storageState: storageStatePath('customer') });

        // AC-9 (download part) and AC-17 (in-app navigation downloads the page on open).
        test('the catalogue loads without the shopper pages; the cart downloads its page when opened', async ({ page }) => {
            const paths = recordRequestPaths(page);
            await page.goto('/');
            await expect(page.locator('.product-card').first()).toBeVisible();
            await expect(page.getByRole('button', { name: /logout/i })).toBeVisible();
            expect(paths.filter(p => SHOPPER_PAGE_MODULE.test(p) || REACT_HOOK_FORM.test(p))).toEqual([]);

            await page.locator('.navbar__cart').click();
            await expect(page.locator('.cart-page:not(.cart-page--loading)')).toBeVisible();
            expect(paths.some(p => /\/CartPage[/.-]/.test(p))).toBe(true);
        });

        // AC-17 (direct visit) and AC-10. The orders page's module is held until the checks are
        // done, so the `.page-loading` seen is the routes' Suspense fallback, not OrdersPage's own
        // loading state, and its style comes from index.css, not the page's stylesheet.
        test('a direct visit shows the styled, translated loading fallback until the page has downloaded', async ({ page }) => {
            let release!: () => void;
            const released = new Promise<void>(resolve => { release = resolve; });
            await page.route(/\/OrdersPage[/.-]/, async route => {
                await released;
                await route.fallback();
            });

            await page.goto('/orders');

            const fallback = page.locator('.page-loading');
            await expect(fallback).toHaveText('Loading...');
            await expect(fallback).toHaveCSS('min-height', '400px');
            await expect(page.getByRole('heading', { name: 'Your Orders' })).toHaveCount(0);

            release();
            await expect(page.getByRole('heading', { name: 'Your Orders' })).toBeVisible();
        });
    });
});

test.describe('styles shared by the shopper pages (AC-10)', () => {
    // .back-link used to reach the product details page from OrderDetailsPage.css (now lazy); it
    // lives in index.css, and ProductDetailsPage.css still wins where both set a property.
    test('the product details back link is styled without visiting an order', async ({ page }) => {
        await page.goto('/');
        await page.locator('.product-card a[href^="/product/"]').first().click();
        const backLink = page.locator('.product-details__back .back-link');
        await expect(backLink).toHaveCSS('font-weight', '500');
        await expect(backLink).toHaveCSS('display', 'inline-block');
    });
});
