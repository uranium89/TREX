import { expect, test } from '@playwright/test';

import { collectPageErrors, loginViaApi } from './support/auth';
import { e2e, requireSeededAccountMode } from './support/env';

// Operator shell + server-side authorization proof (M14, #271).
test.beforeEach(() => {
  requireSeededAccountMode();
});

test.describe('operator shell', () => {
  test('sidebar navigation reaches Tasks and back to Dashboard', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);

    await loginViaApi(page, e2e.operator);
    await page.getByRole('menuitem', { name: 'Tasks' }).click();
    await expect(page).toHaveURL(/\/engagements$/);
    await expect(
      page.getByRole('heading', { name: 'Tasks' })
    ).toBeVisible();

    await page.getByRole('menuitem', { name: 'Dashboard' }).click();
    await expect(page).toHaveURL(/\/dashboard$/);
    expect(pageErrors).toEqual([]);
  });

  test('non-admin is denied by the server on the accounts console', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);

    await loginViaApi(page, e2e.operator);
    await page.goto('/system/accounts');
    // SystemAccountsPage renders the API's 403 verbatim; the menu does
    // not hide the route, so this proves server-side enforcement.
    // The page renders a second informational alert ("No accounts for
    // this tenant"), so filter to the error alert carrying the 403.
    await expect(
      page.getByRole('alert').filter({ hasText: '403 Forbidden' })
    ).toContainText('403 Forbidden');
    expect(pageErrors).toEqual([]);
  });

  test('unknown routes render the 404 page while signed in', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);

    await loginViaApi(page, e2e.operator);
    await page.goto('/definitely-not-a-route');
    await expect(
      page.getByText('Page not found', { exact: true })
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Back to dashboard' })
    ).toBeVisible();
    expect(pageErrors).toEqual([]);
  });
});
