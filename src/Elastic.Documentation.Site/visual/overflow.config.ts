import { defineConfig } from '@playwright/test'

// Runs against a server that is already up: `FEATURE_NAVIGATION_PREVIEW=true docs-builder serve` (OVERFLOW_BASE_URL, default
// http://localhost:3000). It never starts one itself, because it checks the live style guide and the docs together.
export default defineConfig({
    testDir: '.',
    testMatch: '**/*.overflow.ts',
    fullyParallel: true,
    workers: 4,
    timeout: 60_000,
    reporter: [['list']],
    use: {
        baseURL: process.env.OVERFLOW_BASE_URL ?? 'http://localhost:3000',
        browserName: 'chromium',
    },
})
