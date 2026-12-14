import { createHash } from 'node:crypto';

import { expect, test } from '@playwright/test';
import type { BrowserContext, Page } from '@playwright/test';

import { collectPageErrors, loginViaApi } from './support/auth';
import {
  createEngagementViaApi,
  getEngagementViaApi,
  uniqueEngagementName
} from './support/engagements';
import { e2e, requireSeededAccountMode } from './support/env';

// RoE draft + non-self-approval proof (M14, #273): the creator cannot
// approve their own RoE (UI affordance absent AND the API rejects the
// attempt), a second human in a separate browser context approves it,
// and the engagement then reaches Approved. Synthetic RoE content only.
test.beforeEach(() => {
  requireSeededAccountMode();
});

interface RoeListItem {
  version: number;
  status: string;
}

async function listDraftRoeVersion(
  page: Page,
  engagementId: string
): Promise<number> {
  const response = await page.context().request.get(
    `/api/governance/engagements/${engagementId}/roe`
  );
  expect(response.ok()).toBeTruthy();
  const roes = (await response.json()) as RoeListItem[];
  const draft = roes.find((roe) => roe.status === 'Draft');
  expect(draft, 'a Draft RoE must exist after UI creation').toBeDefined();
  return draft?.version ?? -1;
}

test('creator cannot approve their own RoE; a second human approves it', async ({
  browser,
  page
}) => {
  const pageErrors = collectPageErrors(page);
  const adminErrors: string[] = [];
  let adminContext: BrowserContext | undefined;

  try {
    await loginViaApi(page, e2e.operator);
    const engagement = await createEngagementViaApi(
      page,
      uniqueEngagementName()
    );
    await page.goto(`/engagements/${engagement.id}`);

    // --- Draft the RoE through the UI (form defaults cover the window,
    // zone, scope rules, action classes, and rate limits). ---
    await page.locator('#roe-party').fill('E2E Authorizing Party');
    const documentHash = createHash('sha256')
      .update('e2e-roe-document')
      .digest('hex');
    expect(documentHash).toHaveLength(64);
    await page.locator('#roe-hash').fill(documentHash);
    await page.locator('#roe-signature').fill('e2e-signature-metadata');
    await expect(
      page.getByRole('checkbox', { name: 'Passive' })
    ).toBeChecked();
    await page.getByRole('button', { name: 'Create RoE draft' }).click();
    // Success signal: the new draft row renders the self-approval tag
    // for the creator. (The success toast text also lands in an sr-only
    // live region, so asserting the toast by text is strict-mode-fragile.)
    await expect(
      page.getByText('You cannot approve your own RoE.')
    ).toBeVisible();

    const version = await listDraftRoeVersion(page, engagement.id);
    const versionRow = page.locator('tr', { hasText: `v${version}` }).first();
    await expect(versionRow).toContainText('Draft');
    await expect(
      versionRow.getByText('You cannot approve your own RoE.')
    ).toBeVisible();
    await expect(
      versionRow.getByRole('button', { name: 'Approve', exact: true })
    ).toHaveCount(0);

    // --- Server-side rejection: the creator's direct API approve
    // attempt must be refused and the RoE must remain Draft. ---
    const origin = new URL(page.url()).origin;
    const selfApprove = await page.context().request.post(
      `/api/governance/engagements/${engagement.id}/roe/${version}/approve`,
      { headers: { Origin: origin }, data: {} }
    );
    // GovernanceExceptionHandler maps SelfApprovalException to 403.
    expect(
      selfApprove.status(),
      `self-approval must be rejected with 403, got HTTP ${selfApprove.status()}`
    ).toBe(403);
    await page.reload();
    await expect(
      page.locator('tr', { hasText: `v${version}` }).first()
    ).toContainText('Draft');

    // --- Second human (seeded admin, separate context) approves. ---
    adminContext = await browser.newContext();
    const adminPage = await adminContext.newPage();
    adminPage.on('pageerror', (error) => {
      adminErrors.push(error.message);
    });
    await loginViaApi(adminPage, e2e.admin);
    await adminPage.goto(`/engagements/${engagement.id}`);
    const adminRow = adminPage
      .locator('tr', { hasText: `v${version}` })
      .first();
    await adminRow
      .getByRole('button', { name: 'Approve', exact: true })
      .click();
    await expect(
      adminPage.getByText(
        'Approved RoE records are immutable and read-only.'
      )
    ).toBeVisible();
    await expect(adminRow).toContainText('Approved');
    await adminPage.reload();
    await expect(
      adminPage.getByText(
        'Approved RoE records are immutable and read-only.'
      )
    ).toBeVisible();

    // --- Engagement lifecycle: submit, approve, Start enabled. ---
    await page.reload();
    await page.getByRole('button', { name: 'Submit for approval' }).click();
    await expect(
      page.locator('main').getByText('PendingApproval', { exact: true }).first()
    ).toBeVisible();

    const approveEngagement = page.getByRole('button', {
      name: 'Approve engagement'
    });
    await expect(approveEngagement).toBeEnabled();
    await approveEngagement.click();
    await expect(
      page.locator('main').getByText('Approved', { exact: true }).first()
    ).toBeVisible();
    await expect(
      page.getByRole('button', { name: 'Start', exact: true })
    ).toBeEnabled();

    const fetched = await getEngagementViaApi(page, engagement.id);
    expect(fetched.state).toBe('Approved');
  } finally {
    await adminContext?.close();
  }

  expect(adminErrors).toEqual([]);
  expect(pageErrors).toEqual([]);
});
