import { test, expect } from '../support/fixtures';
import type { Page } from '@playwright/test';
import { accounts, env } from '../support/env';

// REFACTOR-VSA-001: Mango.Web loads jQuery 3.7.1, jquery-validation 1.22.1 and
// jquery-validation-unobtrusive 4.0.0 from jsDelivr with SRI instead of the vendored 2017-2021
// copies, and its Bootstrap 5.3.3 bundle now runs (its SRI hash was wrong, so browsers refused it).
// No view uses site.js's jQuery datetimepicker (checkout uses a native datetime-local input), but
// site.js registers and initialises it on every page, so the error checks below cover it.
//
// Signs in to Mango.Web as the seed admin in its own empty browser context (no storageState).
// Submits nothing to the server: the empty create form must be stopped in the browser.

interface PageProblems {
    errors: string[];
    failedScripts: string[];
}

/**
 * Collects uncaught exceptions, console errors and failed script requests. A console "Failed to
 * load resource" line is left to the request checks: product images point at external hosts, and
 * a missing image is not what this spec is about. An SRI mismatch is a console error of its own.
 */
function watchProblems(page: Page): PageProblems {
    const problems: PageProblems = { errors: [], failedScripts: [] };
    page.on('pageerror', error => problems.errors.push(`pageerror: ${error.message}`));
    page.on('console', message => {
        if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
            problems.errors.push(`console: ${message.text()}`);
        }
    });
    page.on('requestfailed', request => {
        if (request.resourceType() === 'script') {
            problems.failedScripts.push(`${request.url()} (${request.failure()?.errorText ?? 'failed'})`);
        }
    });
    page.on('response', response => {
        if (response.request().resourceType() === 'script' && response.status() >= 400) {
            problems.failedScripts.push(`${response.url()} (HTTP ${response.status()})`);
        }
    });
    return problems;
}

interface ScriptLibraries {
    jquery: string | null;
    validate: string;
    unobtrusive: string;
    datetimepicker: string;
    bootstrap: string;
}

interface JQueryWindow {
    jQuery?: {
        fn: { jquery?: string; validate?: unknown; datetimepicker?: unknown };
        validator?: { unobtrusive?: unknown };
    };
    bootstrap?: unknown;
}

/** What the page's scripts defined: proof they downloaded, passed SRI and ran. */
async function scriptLibraries(page: Page): Promise<ScriptLibraries> {
    return page.evaluate(() => {
        const w = window as Window & JQueryWindow;
        return {
            jquery: w.jQuery?.fn.jquery ?? null,
            validate: typeof w.jQuery?.fn.validate,
            unobtrusive: typeof w.jQuery?.validator?.unobtrusive,
            datetimepicker: typeof w.jQuery?.fn.datetimepicker,
            bootstrap: typeof w.bootstrap,
        };
    });
}

async function expectCleanPage(page: Page, problems: PageProblems, label: string): Promise<void> {
    await page.waitForLoadState('load');
    expect(problems.errors, `${label}: page errors and console errors`).toEqual([]);
    expect(problems.failedScripts, `${label}: failed script requests`).toEqual([]);
}

test.describe('Mango.Web scripts', () => {
    test('home, products and the create form run their scripts, and the empty form is stopped in the browser', async ({ page }) => {
        const webOrigin = new URL(env.webUrl).origin;
        const problems = watchProblems(page);

        // Sign in as the seed admin through the identity provider's login form.
        await page.goto(`${env.webUrl}/Home/Login`);
        await page.locator('#Username').fill(accounts.admin.userName);
        await page.locator('#Password').fill(accounts.admin.password);
        await page.locator('button[value="login"]').click();
        await expect(page).toHaveURL(url => url.origin === webOrigin, { timeout: 60_000 });
        await expect(page.getByRole('button', { name: /logout/i })).toBeVisible();
        // The provider's own pages are covered by identity-pages.spec.ts; check Mango.Web from here.
        problems.errors.length = 0;
        problems.failedScripts.length = 0;

        // Home page: jQuery (with site.js's datetimepicker plugin) and the Bootstrap bundle run.
        await page.goto(`${env.webUrl}/`);
        await expectCleanPage(page, problems, 'home');
        const homeLibraries = await scriptLibraries(page);
        expect(homeLibraries.jquery).toBe('3.7.1');
        expect(homeLibraries.datetimepicker).toBe('function');
        expect(homeLibraries.bootstrap).toBe('object');

        // Product list (admin).
        await page.goto(`${env.webUrl}/Product/ProductIndex`);
        await expect(page.getByRole('heading', { name: 'Products', exact: true })).toBeVisible();
        await expectCleanPage(page, problems, 'product list');

        // Create form: the validation scripts run.
        await page.goto(`${env.webUrl}/Product/ProductCreate`);
        await expect(page.getByRole('heading', { name: 'Create Product', exact: true })).toBeVisible();
        await expectCleanPage(page, problems, 'create form');
        const formLibraries = await scriptLibraries(page);
        expect(formLibraries.validate).toBe('function');
        expect(formLibraries.unobtrusive).toBe('object');

        // Submitting it empty shows the validation messages and sends nothing.
        const posts: string[] = [];
        page.on('request', request => {
            if (request.method() === 'POST') posts.push(request.url());
        });
        await page.getByRole('button', { name: /create product/i }).click();
        // Name is required (a non-nullable string; MVC emits data-val-required for it).
        const nameMessage = page.locator('span[data-valmsg-for="Name"]');
        await expect(nameMessage).toHaveClass(/field-validation-error/);
        await expect(nameMessage).not.toBeEmpty();
        await expect(page).toHaveURL(/\/Product\/ProductCreate/);
        expect(posts, 'requests sent by submitting the empty form').toEqual([]);
        expect(problems.errors, 'create form after submit: page errors and console errors').toEqual([]);
    });
});
