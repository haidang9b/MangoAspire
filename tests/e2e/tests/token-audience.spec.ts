import { test, expect } from '../support/fixtures';
import { roles } from '../support/env';
import { oidcUser } from '../support/api';

// SEC-AUTH-002: specs/token-audience/acceptance-criteria.md AC-5.
//
// Every API accepts only tokens that name its own audience (`Mango.Core.Auth.ApiAudiences`). The SPA
// sends one token to all of them through the gateway, so that token must name every API, whichever
// identity provider issued it. Run the suite once per provider (`--IdentityType`).

const apiAudiences = [
    'products-api',
    'coupons-api',
    'shoppingcart-api',
    'orders-api',
    'chatagent-api',
    'orchestrators-api',
];

/** The audiences in a JWT's payload. Not verified here: each API verifies the signature itself. */
function audiencesOf(token: string): string[] {
    const payload = token.split('.')[1];
    if (!payload) throw new Error('The access token is not a JWT.');
    const { aud } = JSON.parse(Buffer.from(payload, 'base64url').toString('utf8')) as { aud?: string | string[] };
    if (aud === undefined) return [];
    return Array.isArray(aud) ? aud : [aud];
}

test.describe('the SPA access token', () => {
    for (const role of roles) {
        test(`names every API audience for the ${role}`, () => {
            expect(audiencesOf(oidcUser(role).access_token)).toEqual(expect.arrayContaining(apiAudiences));
        });
    }
});

test.describe('the SPA token through the gateway', () => {
    test('is accepted by Orders, which now also checks the mango scope', async ({ gateway }) => {
        const customer = await gateway('customer');

        const response = await customer.get('/api/orders?pageIndex=1&pageSize=1');

        expect(response.status(), await response.text()).toBe(200);
    });
});
