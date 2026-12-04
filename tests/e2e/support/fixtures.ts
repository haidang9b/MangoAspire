import { test as base, request, type APIRequestContext } from '@playwright/test';
import { env, type Role } from './env';
import { oidcUser } from './api';

interface Fixtures {
    /** Opens a gateway client carrying the role's bearer token (none when omitted); closed after the test. */
    gateway: (role?: Role) => Promise<APIRequestContext>;
}

export const test = base.extend<Fixtures>({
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
