import { expect } from '@playwright/test';
import type { Cookie, Page } from '@playwright/test';

import type { E2eCredentials } from './env';

/**
 * Sign in through the real login form (`POST /auth/accounts/login` via
 * `LoginPage`) and wait until the app lands on the dashboard. The
 * `trex_session` cookie is HttpOnly and lives only in the browser
 * context — nothing is written to storage state on disk.
 *
 * This is the login behavior under test, so it always performs a real
 * login (no caching).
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
 * Per-role session cookie cache (in memory only, never written to disk).
 *
 * Setup logins would otherwise cost one `/auth/accounts/login` per test,
 * and the server allows 10 attempts per minute per client IP + email
 * (`LoginAttemptLimiter`). Reusing a captured session keeps the suite
 * well inside that window without weakening any assertion.
 */
const sessionCache = new Map<string, Cookie[]>();

/**
 * Sign in via the API and attach the resulting HttpOnly session cookie
 * to the page's context. Setup only — never used to replace the UI
 * behavior under test. The first call per role performs the real login;
 * later calls reuse the captured cookie after confirming the session is
 * still valid (sign-out revokes it), so revoked cookies are never reused.
 */
export async function loginViaApi(
  page: Page,
  credentials: E2eCredentials
): Promise<void> {
  const key = credentials.email;
  const cached = sessionCache.get(key);
  if (cached !== undefined) {
    await page.context().addCookies(cached);
    const me = await page.context().request.get('/auth/me');
    if (me.status() === 200) {
      await page.goto('/dashboard');
      return;
    }

    // Session was revoked (e.g. a sign-out test): drop and re-login.
    sessionCache.delete(key);
    await page.context().clearCookies();
  }

  const response = await page.context().request.post(
    '/auth/accounts/login',
    { data: credentials }
  );
  expect(
    response.ok(),
    `API login for ${credentials.email} failed with HTTP ${response.status()}`
  ).toBeTruthy();

  sessionCache.set(key, await page.context().cookies());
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
