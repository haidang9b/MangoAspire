import { test, expect } from '../support/fixtures';

// SEC-DEPS-003 (AC-8): i18next 26 is a major upgrade. The other specs switch to Vietnamese only;
// this one switches back to English too. The language selector is in the navbar for everyone, so
// it runs signed out: no storage state, and the Login button is the label it checks.

test.describe('language selector', () => {
    test('switches the navbar from English to Vietnamese and back', async ({ page }) => {
        await page.goto('/');

        const navbar = page.locator('nav.navbar');
        const selector = navbar.locator('select').filter({ has: page.locator('option[value="vi"]') });

        // English is the default (src/i18n.ts: lng 'en', no language detector).
        await expect(navbar.getByRole('button', { name: 'Login', exact: true })).toBeVisible();
        await expect(selector).toHaveValue('en');
        await expect(navbar.getByRole('combobox', { name: 'Language' })).toBeVisible();

        await selector.selectOption('vi');
        await expect(selector).toHaveValue('vi');
        await expect(navbar.getByRole('button', { name: 'Đăng nhập', exact: true })).toBeVisible();
        await expect(navbar.getByRole('button', { name: 'Login', exact: true })).toHaveCount(0);
        await expect(navbar.getByRole('combobox', { name: 'Ngôn ngữ' })).toBeVisible();

        await selector.selectOption('en');
        await expect(selector).toHaveValue('en');
        await expect(navbar.getByRole('button', { name: 'Login', exact: true })).toBeVisible();
        await expect(navbar.getByRole('button', { name: 'Đăng nhập', exact: true })).toHaveCount(0);
        await expect(navbar.getByRole('combobox', { name: 'Language' })).toBeVisible();
    });
});
