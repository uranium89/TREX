import { randomUUID } from 'node:crypto';

import { expect, test } from '@playwright/test';
import type { Browser, BrowserContext } from '@playwright/test';

import {
  collectPageErrors,
  expectNoBrowserStorage,
  loginViaApi,
  loginViaUi
} from './support/auth';
import { e2e, requireSeededAccountMode } from './support/env';

// Real-stack authentication proof (M14, #271): these specs run against
// the seeded compose stack (deploy/e2e/run.sh), never against mocks.
test.beforeEach(() => {
  requireSeededAccountMode();
});

// The seeded operator password avoids the word "operator" (password
// policy rejects email-name tokens); the throwaway password follows the
// same rule for its generated email.
const throwawayPassword = 'E2e-Kestrel-Velvet-9!';

async function createThrowawayAccount(
  browser: Browser
): Promise<{ email: string; password: string }> {
  const adminContext: BrowserContext = await browser.newContext();
  try {
    const adminPage = await adminContext.newPage();
    await loginViaApi(adminPage, e2e.admin);
    const email = `e2e-wrong-${randomUUID().slice(0, 8)}@example.com`;
    // Cookie-authenticated mutations must carry a same-origin Origin
    // header (SpaOriginGuardMiddleware); the APIRequestContext does not
    // add one automatically.
    const origin = new URL(adminPage.url()).origin;
    const response = await adminContext.request.post(
      '/api/identity/accounts',
      {
        headers: { Origin: origin },
        data: {
          email,
          displayName: 'E2E Wrong Password',
          password: throwawayPassword,
          roles: ['Operator']
        }
      }
    );
    expect(
      response.ok(),
      `throwaway account creation failed with HTTP ${response.status()}`
    ).toBeTruthy();
    return { email, password: throwawayPassword };
  } finally {
    await adminContext.close();
  }
}

test.describe('authentication', () => {
  test('redirects unauthenticated users from protected pages to sign-in', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);

    await page.goto('/dashboard');
    await expect(page).toHaveURL(/\/login$/);
    await page.goto('/engagements');
    await expect(page).toHaveURL(/\/login$/);
    expect(pageErrors).toEqual([]);
  });

  test('UI sign-in lands on the dashboard with an HttpOnly cookie and empty storage', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);

    await loginViaUi(page, e2e.operator);
    await expect(
      page.getByLabel('Operator navigation')
    ).toBeVisible();
    // The session subject is the account id (not the email), so assert
    // the signed-in user-menu affordance instead of identity text.
    await expect(
      page.getByRole('button', { name: 'User menu' })
    ).toBeVisible();

    const cookies = await page.context().cookies();
    const session = cookies.find((cookie) => cookie.name === 'trex_session');
    expect(session, 'trex_session cookie must exist after UI sign-in').toBeDefined();
    expect(session?.httpOnly).toBe(true);
    await expectNoBrowserStorage(page);
    expect(pageErrors).toEqual([]);
  });

  test('wrong password alerts, stays on /login, and clears the password field', async ({
    browser,
    page
  }) => {
    const pageErrors = collectPageErrors(page);
    const account = await createThrowawayAccount(browser);

    await page.goto('/login');
    await page.locator('#account-email').fill(account.email);
    await page.locator('#account-password').fill('Wrong-Horse-Battery-9!');
    await page.getByRole('button', { name: 'Sign in' }).click();

    await expect(page.getByRole('alert')).toContainText(
      'Invalid email or password.'
    );
    await expect(page).toHaveURL(/\/login$/);
    await expect(page.locator('#account-password')).toHaveValue('');
    const cookies = await page.context().cookies();
    expect(
      cookies.some((cookie) => cookie.name === 'trex_session')
    ).toBe(false);
    expect(pageErrors).toEqual([]);
  });

  test('session survives a full page reload', async ({ page }) => {
    const pageErrors = collectPageErrors(page);

    await loginViaUi(page, e2e.operator);
    await page.reload();
    await expect(page).toHaveURL(/\/dashboard$/);
    await expect(page.getByLabel('Operator navigation')).toBeVisible();
    expect(pageErrors).toEqual([]);
  });

  test('sign out returns to /login and re-protects the dashboard', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);

    await loginViaUi(page, e2e.operator);
    await page.getByRole('button', { name: 'User menu' }).click();
    await page.getByRole('menuitem', { name: 'Sign out' }).click();
    await expect(page).toHaveURL(/\/login$/);

    await page.goto('/dashboard');
    await expect(page).toHaveURL(/\/login$/);
    expect(pageErrors).toEqual([]);
  });
});
