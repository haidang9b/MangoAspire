import { readFileSync } from 'node:fs';
import path from 'node:path';
import ts from 'typescript';

const repoRoot = path.resolve(__dirname, '..', '..', '..');

/** Reads one of the repo's appsettings files; they carry comments, so parse them as JSONC. */
function readAppSettings<T>(relativePath: string): T {
    const file = path.join(repoRoot, relativePath);
    const text = readFileSync(file, 'utf8').replace(/^﻿/, '');
    const { config, error } = ts.parseConfigFileTextToJson(file, text);
    if (error) throw new Error(`Cannot parse ${relativePath}: ${ts.flattenDiagnosticMessageText(error.messageText, '\n')}`);
    return config as T;
}

interface SeedUser { UserName: string; Password: string }
type SeedUsers = { Admin: SeedUser; Customer: SeedUser };

// Defaults come from the committed local-dev settings, so they can't drift from what the stack
// seeds. Both identity providers seed the same accounts (`SeedUsersOptions`). The passwords are
// only in the Development file (BUGHUNT-001), which the stack runs with, as ASP.NET layers it.
const baseSeedUsers = readAppSettings<{ SeedUsers: SeedUsers }>(
    'src/Services/OpenIdentity.App/appsettings.json').SeedUsers;
const devSeedUsers = readAppSettings<{ SeedUsers: { Admin: Partial<SeedUser>; Customer: Partial<SeedUser> } }>(
    'src/Services/OpenIdentity.App/appsettings.Development.json').SeedUsers;
const seedUsers: SeedUsers = {
    Admin: { ...baseSeedUsers.Admin, ...devSeedUsers.Admin },
    Customer: { ...baseSeedUsers.Customer, ...devSeedUsers.Customer },
};
const appHostParameters = readAppSettings<{ Parameters: Record<string, string> }>(
    'src/Mango.AppHost/appsettings.json').Parameters;

/** Where the running stack lives. Defaults match the AppHost's launch profiles; override with E2E_*. */
export const env = {
    spaUrl: process.env.E2E_SPA_URL ?? 'http://localhost:5173',
    gatewayUrl: process.env.E2E_GATEWAY_URL ?? 'https://localhost:7000',
    webUrl: process.env.E2E_WEB_URL ?? 'https://localhost:7188',
    rabbitMqManagementUrl: process.env.E2E_RABBITMQ_URL ?? 'http://localhost:15672',
    rabbitMqUser: process.env.E2E_RABBITMQ_USER ?? 'guest',
    rabbitMqPassword: process.env.E2E_RABBITMQ_PASSWORD ?? appHostParameters['rabbitmq-password'],
    /** Installed Edge by default (the dev machine is Windows); set `chromium` to use Playwright's build. */
    browserChannel: process.env.E2E_BROWSER_CHANNEL ?? 'msedge',
} as const;

// The suite places real orders and publishes to the broker. Refuse anything but this machine
// unless the caller opts in, so a mistyped URL can't touch a shared environment.
const localHosts = new Set(['localhost', '127.0.0.1', '[::1]']);
const remote = [env.spaUrl, env.gatewayUrl, env.webUrl, env.rabbitMqManagementUrl]
    .filter(url => !localHosts.has(new URL(url).hostname));
if (remote.length > 0 && process.env.E2E_ALLOW_REMOTE !== '1') {
    throw new Error(`E2E targets must be local; set E2E_ALLOW_REMOTE=1 to run against: ${remote.join(', ')}`);
}

export const accounts = {
    admin: {
        userName: process.env.E2E_ADMIN_USER ?? seedUsers.Admin.UserName,
        password: process.env.E2E_ADMIN_PASSWORD ?? seedUsers.Admin.Password,
    },
    customer: {
        userName: process.env.E2E_CUSTOMER_USER ?? seedUsers.Customer.UserName,
        password: process.env.E2E_CUSTOMER_PASSWORD ?? seedUsers.Customer.Password,
    },
} as const;

export type Role = keyof typeof accounts;

export const roles = Object.keys(accounts) as Role[];

/** Browser storage (cookies, including the identity provider's session) saved by `auth.setup.ts`. */
export const storageStatePath = (role: Role) => path.resolve(repoRoot, 'tests', 'e2e', '.auth', `${role}.json`);

/**
 * The SPA's sessionStorage, where it keeps its OIDC user (SEC-SPA-001), saved by `auth.setup.ts`.
 * Playwright's storage state leaves sessionStorage out, so the `test` fixture restores it.
 */
export const sessionStoragePath = (role: Role) => path.resolve(repoRoot, 'tests', 'e2e', '.auth', `${role}.session.json`);
