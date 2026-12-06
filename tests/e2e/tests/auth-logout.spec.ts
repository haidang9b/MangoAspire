import { test, expect } from '../support/fixtures';
import type { Page } from '@playwright/test';
import { accounts, env } from '../support/env';

// SEC-DEPS-003: Duende 7.4.15 validates the id_token_hint at its end-session endpoint more strictly
// (GHSA-478v-p4g7-f7g4), and the SPA signs out with that hint. No other spec signs out.
//
// This spec signs in on its own. It sets no `storageState`, so its page starts in an empty browser
// context, and signing out here cannot touch the sessions auth.setup.ts saved in `.auth/`.

type Provider = 'Duende' | 'OpenIddict';

interface Discovery {
    revocation_endpoint?: string;
}

/** Duende serves token revocation at /connect/revocation; OpenIdentity.App at /connect/revoke. */
async function providerAt(page: Page, identityOrigin: string): Promise<Provider> {
    const response = await page.request.get(`${identityOrigin}/.well-known/openid-configuration`);
    expect(response.ok(), 'identity provider discovery document').toBeTruthy();
    const discovery = (await response.json()) as Discovery;
    return discovery.revocation_endpoint?.endsWith('/connect/revocation') ? 'Duende' : 'OpenIddict';
}

test.describe('sign-out', () => {
    test('signs out at the identity provider and returns to the SPA signed out', async ({ page }) => {
        const account = accounts.customer;
        const spaOrigin = new URL(env.spaUrl).origin;

        await page.goto('/');
        await page.getByRole('button', { name: /login/i }).click();
        await page.locator('#Username').fill(account.userName);
        const identityOrigin = new URL(page.url()).origin;
        await page.locator('#Password').fill(account.password);
        await page.locator('button[value="login"]').click();
        await expect(page.getByRole('button', { name: /logout/i })).toBeVisible({ timeout: 60_000 });

        const provider = await providerAt(page, identityOrigin);

        await page.getByRole('button', { name: /logout/i }).click();

        if (provider === 'Duende') {
            // A valid id_token_hint authenticates the logout request, so Identity.API skips its
            // "Would you like to logout?" prompt and shows the signed-out page straight away.
            await expect(page.getByRole('heading', { name: /been signed out/i })).toBeVisible({ timeout: 30_000 });
            await expect(page.getByText(/would you like to logout/i)).toHaveCount(0);

            // Duende offers the post-logout URI only when the hint identified mango-spa and the URI
            // is registered for it. The SPA sends its origin (authConfig.ts).
            const backToSpa = page.getByRole('link', { name: /return to/i });
            await expect(backToSpa).toHaveAttribute('href', spaOrigin);
            await backToSpa.click();
        } else {
            // OpenIdentity.App always asks before it ends the session (AccountController.EndSession).
            await page.getByRole('button', { name: 'Yes, sign out' }).click({ timeout: 30_000 });
        }

        await expect(page).toHaveURL(`${spaOrigin}/`);
        await expect(page.getByRole('button', { name: /login/i })).toBeVisible();
        await expect(page.getByRole('button', { name: /logout/i })).toHaveCount(0);

        // The identity provider's own session ended too: signing in again asks for credentials.
        await page.getByRole('button', { name: /login/i }).click();
        await expect(page.locator('#Username')).toBeVisible();
    });
});
