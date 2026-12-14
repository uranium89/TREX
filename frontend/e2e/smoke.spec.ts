import { expect, test } from '@playwright/test';

import { collectPageErrors } from './support/auth';

test.describe('app shell smoke', () => {
  test('redirects unauthenticated users to the login page', async ({ page }) => {
    const pageErrors = collectPageErrors(page);

    await page.goto('/');
    await expect(page).toHaveURL(/\/login$/);
    await expect(
      page.getByRole('heading', { name: 'Sign in' })
    ).toBeVisible();
    await expect(page.locator('#account-email')).toBeVisible();
    await expect(page.locator('#account-password')).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Sign in' })
    ).toBeVisible();
    expect(pageErrors).toEqual([]);
  });

  test('renders the 404 page for unknown routes', async ({ page }) => {
    const pageErrors = collectPageErrors(page);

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
