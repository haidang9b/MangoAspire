import { test, expect } from '../support/fixtures';
import { env, storageStatePath } from '../support/env';

// Regressions found while building CHECKOUT-HEALTH-001.

test.describe('lazy-loaded admin pages', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('the products admin page still loads on demand', async ({ page }) => {
        await page.goto('/admin/products');
        await expect(page.locator('.admin-page__title')).toBeVisible();
    });

    // A lazy chunk can fail to download (a deploy replaced it, the network dropped). Without an
    // error boundary React unmounts the whole app and the admin sees a blank page.
    test('a failed chunk download shows a retry button and keeps the app around it', async ({ page }) => {
        await page.route(/AdminCheckoutHealthPage/, route => route.abort());

        await page.goto('/admin/checkout-health');

        await expect(page.getByRole('button', { name: 'Retry' })).toBeVisible();
        await expect(page.getByRole('button', { name: /logout/i })).toBeVisible();
    });

    // LOW-STOCK-001 moved the shared admin layout to pages/admin-shared.css. Each lazy admin page
    // must import it itself: the coupons page, written against the old layout, lost its styling.
    for (const path of ['/admin/products', '/admin/coupons', '/admin/inventory', '/admin/settings']) {
        test(`${path} is styled on a direct visit`, async ({ page }) => {
            await page.goto(path);
            const layout = page.locator('.admin-page');
            await expect(layout).toHaveCSS('max-width', '1200px');
            await expect(layout.locator('.admin-page__title')).toHaveCSS('font-weight', '700');
        });
    }
});

test.describe('global utility classes', () => {
    test.use({ storageState: storageStatePath('customer') });

    // .text-center used to live in the (now lazy) products admin stylesheet.
    test('the order-details error state is centred without visiting an admin page', async ({ page }) => {
        await page.goto('/orders/00000000-0000-0000-0000-000000000000');
        const errorState = page.locator('.container.text-center');
        await expect(errorState).toBeVisible();
        await expect(errorState).toHaveCSS('text-align', 'center');
    });
});

test.describe('Refit clients resolve (generated, not reflection)', () => {
    test('the Mango.Web home page renders', async ({ request }) => {
        const response = await request.get(`${env.webUrl}/`);
        expect(response.status(), 'Mango.Web resolves IProductsApi to render the home page').toBe(200);
    });
});
