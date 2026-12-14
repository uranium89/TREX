import { expect, test } from '@playwright/test';

import { collectPageErrors, loginViaApi } from './support/auth';
import {
  createEngagementViaApi,
  getEngagementViaApi,
  uniqueEngagementName
} from './support/engagements';
import { e2e, requireSeededAccountMode } from './support/env';

// Engagement lifecycle + tenant isolation proof (M14, #272), against
// the seeded compose stack. Tests share one disposable database
// (workers: 1), so names are unique per run and row order/counts are
// never asserted.
test.beforeEach(() => {
  requireSeededAccountMode();
});

test.describe('engagements', () => {
  test('operator creates a draft engagement through the UI and it persists across reload', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);
    const name = uniqueEngagementName();

    await loginViaApi(page, e2e.operator);
    await page.goto('/engagements');
    await page.getByRole('button', { name: 'New task' }).click();
    await page.locator('#drawer-name').fill(name);
    await page.getByRole('button', { name: 'Create draft' }).click();

    await expect(page).toHaveURL(/\/engagements\/[0-9a-f-]{36}$/);
    await expect(page.getByText(name).first()).toBeVisible();
    await expect(
      page.locator('main').getByText('Draft', { exact: true }).first()
    ).toBeVisible();

    // Reload proves the engagement lives in PostgreSQL, not in UI state.
    await page.reload();
    await expect(page.getByText(name).first()).toBeVisible();
    await expect(
      page.locator('main').getByText('Draft', { exact: true }).first()
    ).toBeVisible();
    expect(pageErrors).toEqual([]);
  });

  test('API-created engagement is findable from the task list search', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);
    await loginViaApi(page, e2e.operator);
    const created = await createEngagementViaApi(page, uniqueEngagementName());

    // Server-side cross-check of the same record the UI will show.
    const fetched = await getEngagementViaApi(page, created.id);
    expect(fetched.name).toBe(created.name);
    expect(fetched.state).toBe('Draft');

    await page.goto('/engagements');
    await page.locator('#task-search').fill(created.name);
    await page.locator('#task-search').press('Enter');
    const rowLink = page.getByRole('link', { name: created.name });
    await expect(rowLink).toBeVisible();
    await rowLink.click();
    await expect(page).toHaveURL(
      new RegExp(`/engagements/${created.id}$`)
    );
    await expect(page.getByText(created.name).first()).toBeVisible();
    expect(pageErrors).toEqual([]);
  });

  test('search with no matches shows the empty state', async ({ page }) => {
    const pageErrors = collectPageErrors(page);
    await loginViaApi(page, e2e.operator);

    await page.goto('/engagements');
    await page.locator('#task-search').fill(uniqueEngagementName());
    await page.locator('#task-search').press('Enter');
    await expect(
      page.getByText('No tasks match these filters.', { exact: true })
    ).toBeVisible();
    expect(pageErrors).toEqual([]);
  });

  test('another tenant cannot find or open the engagement', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);
    await loginViaApi(page, e2e.operator);
    const created = await createEngagementViaApi(page, uniqueEngagementName());

    // Sign out through the UI, then sign in as the other-tenant user in
    // the same browser context (fresh cookies via the API login).
    await page.getByRole('button', { name: 'User menu' }).click();
    await page.getByRole('menuitem', { name: 'Sign out' }).click();
    await expect(page).toHaveURL(/\/login$/);
    await loginViaApi(page, e2e.other);

    await page.goto('/engagements');
    await page.locator('#task-search').fill(created.name);
    await page.locator('#task-search').press('Enter');
    await expect(
      page.getByText('No tasks match these filters.', { exact: true })
    ).toBeVisible();

    await page.goto(`/engagements/${created.id}`);
    await expect(page.locator('body')).not.toContainText(created.name);
    expect(pageErrors).toEqual([]);
  });
});
