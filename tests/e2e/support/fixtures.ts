import { test as base, request, type APIRequestContext } from '@playwright/test';
import { env, roles, storageStatePath, type Role } from './env';
import { oidcUser, savedSessionStorage } from './api';

interface Fixtures {
    /** Opens a gateway client carrying the role's bearer token (none when omitted); closed after the test. */
    gateway: (role?: Role) => Promise<APIRequestContext>;
}

export const test = base.extend<Fixtures>({
    // `test.use({ storageState: storageStatePath(role) })` restores the role's cookies only. The SPA
    // keeps its OIDC user in sessionStorage (SEC-SPA-001), so seed that from the setup run as well.
    context: async ({ context, storageState }, use) => {
        const role = roles.find(r => storageState === storageStatePath(r));
        if (role) {
            await context.addInitScript(({ origin, entries }) => {
                if (window.location.origin !== origin) return;
                for (const [key, value] of Object.entries(entries)) {
                    // Keep what the SPA stored since (a renewed user), and only fill in what is missing.
                    if (window.sessionStorage.getItem(key) === null) window.sessionStorage.setItem(key, value);
                }
            }, { origin: new URL(env.spaUrl).origin, entries: savedSessionStorage(role) });
        }
        await use(context);
    },

    // Playwright reads fixture dependencies from the first parameter, so it must be a pattern.
    // eslint-disable-next-line no-empty-pattern
    gateway: async ({}, use) => {
        const opened: APIRequestContext[] = [];
        await use(async role => {
            const context = await request.newContext({
                baseURL: env.gatewayUrl,
                ignoreHTTPSErrors: true,
                extraHTTPHeaders: role ? { Authorization: `Bearer ${oidcUser(role).access_token}` } : {},
            });
            opened.push(context);
            return context;
        });
        await Promise.all(opened.map(context => context.dispose()));
    },
});

export { expect } from '@playwright/test';
