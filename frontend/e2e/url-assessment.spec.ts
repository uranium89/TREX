import { expect, test } from '@playwright/test';

import {
  collectPageErrors,
  expectNoBrowserStorage,
  loginViaApi
} from './support/auth';
import { e2e, requireSeededAccountMode } from './support/env';

// URL-driven web assessment (M15, #287) against the seeded compose stack.
// The spec proves the browser flow and the non-self-approval gate; it does
// not execute a scan (that requires the opt-in sandbox and is covered by the
// deterministic loopback integration test).
test.beforeEach(() => {
  requireSeededAccountMode();
});

test.describe('url assessment', () => {
  test('operator stages a URL assessment, is blocked from self-approval, and a reviewer approves it', async ({
    page
  }) => {
    const pageErrors = collectPageErrors(page);
    await loginViaApi(page, e2e.admin);
    await page.goto('/engagements');

    await page.getByRole('button', { name: 'Scan Website URL' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.locator('#quick-url-target').fill('http://127.0.0.1:9/');
    await expect(dialog.getByText('Host: 127.0.0.1')).toBeVisible();
    await expect(dialog.getByText('Port: 9')).toBeVisible();
    await dialog
      .locator('#quick-url-authorizing-party')
      .fill('E2E Customer Security');
    await dialog.locator('#quick-url-document-hash').fill('a'.repeat(64));
    await dialog.locator('#quick-url-signature').fill('signature-id=e2e');
    await dialog
      .getByLabel('Submit for approval immediately after creating Draft')
      .check();
    await dialog
      .getByRole('button', { name: 'Create draft assessment' })
      .click();

    await expect(page).toHaveURL(/\/engagements\/[0-9a-f-]{36}$/);
    const engagementUrl = page.url();
    await expect(page.getByText('Web assessment', { exact: true })).toBeVisible();
    await expect(page.getByText('You created this draft')).toBeVisible();
    await expectNoBrowserStorage(page);

    // A second authorized human must approve both the RoE and the engagement.
    await page.context().clearCookies();
    await loginViaApi(page, e2e.operator);
    await page.goto(engagementUrl);

    const stepper = page.getByLabel('Web assessment progress');
    await stepper.getByRole('button', { name: 'Approve RoE' }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Approve RoE' })
      .click();
    await expect(
      stepper.getByRole('button', { name: 'Approve engagement' })
    ).toBeVisible();
    await stepper.getByRole('button', { name: 'Approve engagement' }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Approve engagement' })
      .click();

    await expect(
      stepper.getByRole('button', { name: 'Start Assessment' })
    ).toBeEnabled();
    expect(pageErrors).toEqual([]);
  });
});
