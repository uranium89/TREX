import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';

import type { E2eCredentials } from './env';

/**
 * Sign in through the real login form (`POST /auth/accounts/login` via
 * `LoginPage`) and wait until the app lands on the dashboard. The
 * `trex_session` cookie is HttpOnly and lives only in the browser
 * context — nothing is written to storage state on disk.
 */
export async function loginViaUi(
  page: Page,
  credentials: E2eCredentials
): Promise<void> {
  await page.goto('/login');
  await page.locator('#account-email').fill(credentials.email);
  await page.locator('#account-password').fill(credentials.password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/dashboard$/);
}

/**
 * Sign in via the API using the page's own request context, so the
 * HttpOnly session cookie is stored in the browser context. Use for
 * test setup only — never to replace the UI behavior under test.
 */
export async function loginViaApi(
  page: Page,
  credentials: E2eCredentials
): Promise<void> {
  const response = await page.context().request.post(
    '/auth/accounts/login',
    { data: credentials }
  );
  expect(
    response.ok(),
    `API login for ${credentials.email} failed with HTTP ${response.status()}`
  ).toBeTruthy();
  await page.goto('/dashboard');
}

/**
 * The session cookie is the only credential the browser may hold:
 * passwords, tokens, and RoE contents must never enter web storage.
 */
export async function expectNoBrowserStorage(page: Page): Promise<void> {
  const lengths = await page.evaluate(() => [
    window.localStorage.length,
    window.sessionStorage.length
  ]);
  expect(lengths).toEqual([0, 0]);
}

/** Collect uncaught page errors; assert the returned array stays empty. */
export function collectPageErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on('pageerror', (error) => {
    errors.push(error.message);
  });
  return errors;
}
