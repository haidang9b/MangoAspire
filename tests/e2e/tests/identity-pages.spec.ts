import { test, expect } from '../support/fixtures';
import type { Page } from '@playwright/test';
import { env } from '../support/env';

// REFACTOR-VSA-001 (AC-6): the identity providers' vendored wwwroot/lib folders were deleted. Their
// pages never loaded those files, so the login and register pages must render exactly as before,
// with nothing from the provider's own origin missing.
//
// Signed out, in an empty browser context (no storageState), so the provider shows its forms. It
// submits nothing, so no account is created. Requests to other origins (the SPA, CDNs, fonts) are
// ignored: Identity.API's own CSP blocks its CDN Bootstrap and fonts, a known, separate issue.

interface FailedRequest {
    url: string;
    reason: string;
}

/** Collects every request of the page that got a 4xx/5xx response or failed outright. */
function collectFailedRequests(page: Page): FailedRequest[] {
    const failed: FailedRequest[] = [];
    page.on('response', response => {
        if (response.status() >= 400) failed.push({ url: response.url(), reason: `HTTP ${response.status()}` });
    });
    page.on('requestfailed', request => {
        failed.push({ url: request.url(), reason: request.failure()?.errorText ?? 'request failed' });
    });
    return failed;
}

function originOf(url: string): string | null {
    try {
        return new URL(url).origin;
    } catch {
        return null;
    }
}

interface Discovery {
    revocation_endpoint?: string;
}

/** Duende serves token revocation at /connect/revocation; OpenIdentity.App at /connect/revoke. */
async function providerAt(page: Page, identityOrigin: string): Promise<string> {
    const response = await page.request.get(`${identityOrigin}/.well-known/openid-configuration`);
    expect(response.ok(), 'identity provider discovery document').toBeTruthy();
    const discovery = (await response.json()) as Discovery;
    return discovery.revocation_endpoint?.endsWith('/connect/revocation') ? 'Duende' : 'OpenIddict';
}

test.describe('identity provider pages', () => {
    test('login and register show their forms and load everything from the provider', async ({ page }) => {
        const failed = collectFailedRequests(page);

        await page.goto('/');
        await page.getByRole('button', { name: /login/i }).click();

        // Login page: reached through the SPA's sign-in redirect.
        await expect(page.locator('#Username')).toBeVisible({ timeout: 60_000 });
        const identityOrigin = new URL(page.url()).origin;
        expect(identityOrigin, 'the login page is served by the identity provider').not.toBe(new URL(env.spaUrl).origin);
        test.info().annotations.push({ type: 'identity provider', description: await providerAt(page, identityOrigin) });

        await expect(page.locator('#Password')).toBeVisible();
        await expect(page.locator('button[value="login"]')).toBeVisible();
        await expect(page.locator('button[value="cancel"]')).toBeVisible();
        // Every asset finished before moving on, so none is aborted by the next navigation.
        await page.waitForLoadState('load');

        // Register page: the login page's own link.
        await page.getByRole('link', { name: /create an account/i }).click();
        await expect(page.locator('#FirstName')).toBeVisible();
        await expect(page).toHaveURL(url => originOf(url.href) === identityOrigin);
        for (const field of ['#LastName', '#Username', '#Email', '#Password']) {
            await expect(page.locator(field)).toBeVisible();
        }
        await expect(page.locator('button[value="Register"]')).toBeVisible();
        await page.waitForLoadState('load');

        expect(failed.filter(request => originOf(request.url) === identityOrigin),
            `requests to ${identityOrigin} that failed`).toEqual([]);
    });
});
