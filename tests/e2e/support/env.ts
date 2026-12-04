import path from 'node:path';

/**
 * Where the running stack lives. Defaults match the AppHost's launch profiles and
 * `src/Mango.AppHost/appsettings.json`; override any of them with the E2E_* variables.
 */
export const env = {
    spaUrl: process.env.E2E_SPA_URL ?? 'http://localhost:5173',
    gatewayUrl: process.env.E2E_GATEWAY_URL ?? 'https://localhost:7000',
    webUrl: process.env.E2E_WEB_URL ?? 'https://localhost:7188',
    rabbitMqManagementUrl: process.env.E2E_RABBITMQ_URL ?? 'http://localhost:15672',
    rabbitMqUser: process.env.E2E_RABBITMQ_USER ?? 'guest',
    rabbitMqPassword: process.env.E2E_RABBITMQ_PASSWORD ?? 'YourSecretPassword',
    /** Installed Edge by default (the dev machine is Windows); set `chromium` to use Playwright's build. */
    browserChannel: process.env.E2E_BROWSER_CHANNEL ?? 'msedge',
} as const;

/** The seed accounts both identity providers create (`SeedUsers` in their appsettings). */
export const accounts = {
    admin: {
        userName: process.env.E2E_ADMIN_USER ?? 'admin1@gmail.com',
        password: process.env.E2E_ADMIN_PASSWORD ?? 'Admin123*',
    },
    customer: {
        userName: process.env.E2E_CUSTOMER_USER ?? 'customer1@gmail.com',
        password: process.env.E2E_CUSTOMER_PASSWORD ?? 'Customer123*',
    },
} as const;

export type Role = keyof typeof accounts;

export const roles = Object.keys(accounts) as Role[];

/** Browser storage (the SPA keeps its OIDC session in localStorage) saved by `auth.setup.ts`. */
export const storageStatePath = (role: Role) => path.resolve(__dirname, '..', '.auth', `${role}.json`);
