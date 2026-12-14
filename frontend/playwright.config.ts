import { defineConfig, devices } from '@playwright/test';

// Playwright end-to-end harness (M14, #269). Two modes:
// - Local-dev mode (PLAYWRIGHT_BASE_URL unset): Playwright starts the Vite
//   dev server on 127.0.0.1:15173, which proxies /api and /auth to a
//   developer-started Trex.Api at VITE_API_TARGET (default 5202).
// - Compose mode (PLAYWRIGHT_BASE_URL set by deploy/e2e/run.sh): the runner
//   owns the stack (built web container), so no webServer is started here.
// Specs must talk to the real API — page.route() mocking is forbidden in
// this suite. Traces/videos/screenshots are failure-only because they can
// contain typed form text; output dirs are git-ignored.
const externalBaseUrl = process.env.PLAYWRIGHT_BASE_URL;

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  // Specs share one disposable database in compose mode; stay serial until
  // per-test isolation is proven.
  workers: 1,
  forbidOnly: !!process.env.CI,
  // No retries: the suite runs locally as evidence. A flaky pass that only
  // succeeds on retry would hide a real problem, so failures stay visible.
  retries: 0,
  timeout: 60_000,
  expect: {
    timeout: 10_000
  },
  outputDir: 'test-results',
  reporter: process.env.CI
    ? [['list'], ['html', { open: 'never' }]]
    : 'list',
  use: {
    baseURL: externalBaseUrl ?? 'http://127.0.0.1:15173',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure'
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] }
    }
  ],
  webServer: externalBaseUrl
    ? undefined
    : {
        command: 'npm run dev -- --host 127.0.0.1 --port 15173 --strictPort',
        url: 'http://127.0.0.1:15173',
        reuseExistingServer: !process.env.CI,
        timeout: 120_000,
        env: {
          VITE_API_TARGET:
            process.env.VITE_API_TARGET ?? 'http://127.0.0.1:5202'
        }
      }
});
