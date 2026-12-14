import { randomUUID } from 'node:crypto';

import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';

/**
 * Unique-per-run engagement name. The E2E suite shares one disposable
 * database (`workers: 1`), so names must never collide across tests or
 * runs: `E2E engagement <8 hex chars>` (drawer accepts up to 200 chars).
 */
export function uniqueEngagementName(): string {
  return `E2E engagement ${randomUUID().slice(0, 8)}`;
}

export interface CreatedEngagement {
  id: string;
  name: string;
  state: string;
}

/**
 * Create a Draft engagement via the workspace API using the page's own
 * authenticated request context. Setup-only helper — UI creation is
 * proven separately in engagements.spec.ts.
 *
 * Cookie-authenticated mutations must carry a same-origin `Origin`
 * header (`SpaOriginGuardMiddleware`); the request context does not add
 * one automatically, so it is set explicitly from the page URL.
 */
export async function createEngagementViaApi(
  page: Page,
  name: string
): Promise<CreatedEngagement> {
  const origin = new URL(page.url()).origin;
  const response = await page.context().request.post(
    '/api/governance/engagements/workspace',
    {
      headers: { Origin: origin },
      data: {
        name,
        description: null,
        goal: null,
        categoryId: null,
        templateId: null
      }
    }
  );
  expect(
    response.ok(),
    `engagement creation via API failed with HTTP ${response.status()}`
  ).toBeTruthy();
  const body = (await response.json()) as CreatedEngagement;
  expect(body.name).toBe(name);
  return body;
}

/** Fetch one engagement via the API (state cross-checks). */
export async function getEngagementViaApi(
  page: Page,
  id: string
): Promise<CreatedEngagement> {
  const response = await page.context().request.get(
    `/api/governance/engagements/${id}`
  );
  expect(
    response.ok(),
    `engagement fetch via API failed with HTTP ${response.status()}`
  ).toBeTruthy();
  return (await response.json()) as CreatedEngagement;
}
