import { writeFileSync } from 'node:fs';
import { test as setup, expect } from '@playwright/test';
import { accounts, roles, sessionStoragePath, storageStatePath } from '../support/env';

// Logs in through the real identity provider (Duende and OpenIddict share the login form)
// and saves each role's browser storage and the SPA's sessionStorage for the other tests.
for (const role of roles) {
    setup(`log in as ${role}`, async ({ page }) => {
        const account = accounts[role];

        await page.goto('/');
        await page.getByRole('button', { name: /login/i }).click();
        await page.locator('#Username').fill(account.userName);
        await page.locator('#Password').fill(account.password);
        await page.locator('button[value="login"]').click();

        await expect(page.getByRole('button', { name: /logout/i })).toBeVisible({ timeout: 60_000 });
        await page.context().storageState({ path: storageStatePath(role) });
        writeFileSync(sessionStoragePath(role), await page.evaluate(() => JSON.stringify(window.sessionStorage)));
    });
}
