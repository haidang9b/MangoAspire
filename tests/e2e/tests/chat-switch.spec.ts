import { test, expect } from '../support/fixtures';
import { storageStatePath } from '../support/env';
import { chatEnabledKey, getChatStatus, isChatEnabled, putSetting } from '../support/api';

// CHAT-SWITCH-001: specs/chat-switch/acceptance-criteria.md (AC-1, AC-4, AC-8, AC-9, AC-10)
//
// An admin flips `chat.enabled` in Products.API; it reaches ChatAgent.App through the sync outbox
// and RabbitMQ. Every test that flips it restores "true" in `finally`, so the dev stack keeps chat on.

const syncTimeout = 15_000;

test.describe('GET /api/chat/status (AC-8)', () => {
    test('rejects an anonymous caller with 401', async ({ gateway }) => {
        expect((await getChatStatus(await gateway())).status()).toBe(401);
    });

    test('answers a signed-in customer with the switch value', async ({ gateway }) => {
        const response = await getChatStatus(await gateway('customer'));
        expect(response.status(), await response.text()).toBe(200);
        expect(typeof ((await response.json()) as { data: { enabled: boolean } }).data.enabled).toBe('boolean');
    });
});

test.describe('chat turned off by an admin', () => {
    test.use({ storageState: storageStatePath('customer') });

    test('hides the bubble and refuses POST /api/chat with 503 chat_disabled, then shows it again (AC-4, AC-8, AC-9)', async ({ page, gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');
        const bubble = page.getByTitle('Chat with Assistant');

        try {
            expect((await putSetting(admin, chatEnabledKey, 'true')).ok()).toBe(true);
            await expect.poll(() => isChatEnabled(customer), { timeout: syncTimeout }).toBe(true);
            await page.goto('/');
            await expect(bubble).toBeVisible({ timeout: syncTimeout });

            expect((await putSetting(admin, chatEnabledKey, 'false')).ok()).toBe(true);
            await expect.poll(() => isChatEnabled(customer), { timeout: syncTimeout }).toBe(false);

            const refused = await customer.post('/api/chat', { data: { content: 'Hello' } });
            expect(refused.status(), await refused.text()).toBe(503);
            const problem = (await refused.json()) as { title: string; code: string };
            expect(problem.code).toBe('chat_disabled');
            expect(problem.title).toBe('Chat is turned off');

            // A fresh load fetches the status again; no bubble while chat is off.
            await page.goto('/');
            await expect(bubble).toBeHidden({ timeout: syncTimeout });

            expect((await putSetting(admin, chatEnabledKey, 'true')).ok()).toBe(true);
            await expect.poll(() => isChatEnabled(customer), { timeout: syncTimeout }).toBe(true);
            await page.goto('/');
            await expect(bubble).toBeVisible({ timeout: syncTimeout });
        } finally {
            await putSetting(admin, chatEnabledKey, 'true');
        }
    });

    test('a message sent after chat is turned off shows "Chat is currently turned off" in the open window (AC-10)', async ({ page, gateway }) => {
        const admin = await gateway('admin');
        const customer = await gateway('customer');

        try {
            expect((await putSetting(admin, chatEnabledKey, 'true')).ok()).toBe(true);
            await expect.poll(() => isChatEnabled(customer), { timeout: syncTimeout }).toBe(true);
            await page.goto('/');
            await page.getByTitle('Chat with Assistant').click();
            const input = page.getByPlaceholder('Type your message...');
            await expect(input).toBeEnabled();

            // The SPA keeps its status for 60 s, so the open window still believes chat is on.
            expect((await putSetting(admin, chatEnabledKey, 'false')).ok()).toBe(true);
            await expect.poll(() => isChatEnabled(customer), { timeout: syncTimeout }).toBe(false);

            await input.fill('Hello');
            await input.press('Enter');

            await expect(page.getByText('Chat is currently turned off', { exact: true })).toBeVisible({ timeout: syncTimeout });
        } finally {
            await putSetting(admin, chatEnabledKey, 'true');
        }
    });
});

test.describe('the Settings page as an admin (AC-1)', () => {
    test.use({ storageState: storageStatePath('admin') });

    test('shows the chat switch label in English and in Vietnamese', async ({ page }) => {
        await page.goto('/admin/settings');
        await expect(page.getByText('Chat with the assistant', { exact: true })).toBeVisible();

        await page.getByRole('combobox', { name: 'Language' }).selectOption('vi');
        await expect(page.getByText('Trò chuyện với trợ lý', { exact: true })).toBeVisible();
    });
});
