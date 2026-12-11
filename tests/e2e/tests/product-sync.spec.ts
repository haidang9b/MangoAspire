import { test, expect } from '../support/fixtures';
import {
    addToCart,
    emptyCart,
    findProductInStock,
    getCartProductPrice,
    setProductPrice,
} from '../support/api';

// REFACTOR-CDC-001: specs/data-sync-events/acceptance-criteria.md (AC-6, and AC-8's authorization rows)
//
// An admin price change travels Products.API -> outbox -> sync event -> ShoppingCart's replica.
// The test restores the price it changed, so the dev stack keeps its catalogue.

test.describe('product sync to the cart (AC-6)', () => {
    test('an admin price change reaches the shopper\'s cart within 15 s', async ({ gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const product = await findProductInStock(customer);
        const newPrice = Number((product.price + 1.37).toFixed(2));
        let originalPrice: number | undefined;

        try {
            await emptyCart(customer, 'customer');
            await addToCart(customer, product, 1);
            expect(await getCartProductPrice(customer, 'customer', product.id)).toBe(product.price);

            originalPrice = await setProductPrice(admin, product.id, newPrice);

            await expect.poll(() => getCartProductPrice(customer, 'customer', product.id), { timeout: 15_000 })
                .toBe(newPrice);
        } finally {
            if (originalPrice !== undefined) await setProductPrice(admin, product.id, originalPrice);
            await emptyCart(customer, 'customer');
        }
    });
});

test.describe('POST /api/products/snapshots authorization (AC-8)', () => {
    test('answers 200 with the number of published events for an admin', async ({ gateway }) => {
        const response = await (await gateway('admin')).post('/api/products/snapshots');
        expect(response.status(), await response.text()).toBe(200);
        const body = (await response.json()) as { data: number };
        expect(body.data).toBeGreaterThan(0);
    });

    test('forbids a customer with 403', async ({ gateway }) => {
        expect((await (await gateway('customer')).post('/api/products/snapshots')).status()).toBe(403);
    });

    test('rejects an anonymous caller with 401', async ({ gateway }) => {
        expect((await (await gateway()).post('/api/products/snapshots')).status()).toBe(401);
    });

    test('no longer serves the old CDC snapshot route (answers like an unknown path) for an admin', async ({ gateway }) => {
        // ASP.NET answers 405 (not 404) for any POST under /api/products/ that has no mapped route,
        // so compare with a random unknown path instead of hard-coding a status.
        const admin = await gateway('admin');
        const oldRoute = (await admin.post('/api/products/cdc-snapshots')).status();
        const unknownRoute = (await admin.post(`/api/products/no-such-route-${Date.now()}`)).status();
        expect(oldRoute).toBe(unknownRoute);
        expect(oldRoute).toBeGreaterThanOrEqual(400);
    });
});
