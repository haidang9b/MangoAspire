import { defineConfig } from '@playwright/test';
import { env } from './support/env';

/**
 * End-to-end checks against an already running stack: start the AppHost first
 * (`scripts/run-app.ps1`). See README.md.
 */
export default defineConfig({
    testDir: './tests',
    // The saga tests assert exact deltas on shared counters, so run one test at a time.
    fullyParallel: false,
    workers: 1,
    retries: 0,
    timeout: 120_000,
    expect: { timeout: 15_000 },
    reporter: [['list'], ['html', { open: 'never' }]],
    use: {
        baseURL: env.spaUrl,
        channel: env.browserChannel,
        ignoreHTTPSErrors: true,
        trace: 'retain-on-failure',
        screenshot: 'only-on-failure',
    },
    projects: [
        { name: 'setup', testMatch: /auth\.setup\.ts/ },
        { name: 'e2e', dependencies: ['setup'], testIgnore: /auth\.setup\.ts/ },
    ],
});
