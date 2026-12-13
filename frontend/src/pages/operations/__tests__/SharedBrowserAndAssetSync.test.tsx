import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import AssetSyncPage from '../AssetSyncPage';
import SharedBrowserPage from '../SharedBrowserPage';

const SESSION_ID = '11111111-1111-1111-1111-111111111111';
const ENGAGEMENT_ID = '22222222-2222-2222-2222-222222222222';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let browserEnabled = true;
let lockedBy: string | null = null;
let previewCalls = 0;
let calls: { url: string; method: string; body?: unknown }[] = [];

function installFetchMock(): void {
  browserEnabled = true;
  lockedBy = null;
  previewCalls = 0;
  calls = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((url: unknown, init?: RequestInit) => {
      const path = String(url);
      const method = init?.method ?? 'GET';
      let body: unknown;
      if (typeof init?.body === 'string') {
        body = JSON.parse(init.body) as unknown;
      }

      calls.push({ url: path, method, body });

      if (path === '/auth/me') {
        return Promise.resolve(
          jsonResponse(200, {
            subject: 'op@example.com',
            tenantId: 'default',
            roles: ['Operator'],
            capabilities: []
          })
        );
      }

      if (path === '/auth/config') {
        return Promise.resolve(
          jsonResponse(200, {
            localAccountsEnabled: true,
            oidcEnabled: false,
            headerFallbackEnabled: false
          })
        );
      }

      if (path === '/api/browser/status') {
        return Promise.resolve(jsonResponse(200, { enabled: browserEnabled }));
      }

      if (path === '/api/browser/sessions') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: SESSION_ID,
              engagementId: ENGAGEMENT_ID,
              targetHost: 'app.lab.example',
              targetPort: 443,
              state: 'Active',
              startedBy: 'agent-1',
              startedAtUtc: '2026-12-13T09:00:00Z',
              lockedBy,
              lockExpiresAtUtc: lockedBy ? '2026-12-13T11:00:00Z' : null
            }
          ])
        );
      }

      if (path === `/api/browser/sessions/${SESSION_ID}/takeover`) {
        lockedBy = 'op@example.com';
        return Promise.resolve(
          jsonResponse(200, {
            sessionId: SESSION_ID,
            actorId: 'op@example.com',
            expiresAtUtc: '2026-12-13T11:00:00Z'
          })
        );
      }

      if (path === `/api/browser/sessions/${SESSION_ID}/handback`) {
        lockedBy = null;
        return Promise.resolve(new Response(null, { status: 204 }));
      }

      if (path.startsWith('/api/governance/engagements?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [{ id: ENGAGEMENT_ID, name: 'Alpha assessment' }],
            page: 1,
            pageSize: 100,
            total: 1
          })
        );
      }

      if (path === '/api/assets/sync/history') {
        return Promise.resolve(jsonResponse(200, []));
      }

      if (path === '/api/assets/sync/preview') {
        previewCalls += 1;
        const afterImport = previewCalls > 1;
        return Promise.resolve(
          jsonResponse(200, {
            newAssetsCount: afterImport ? 0 : 1,
            duplicateSkippedCount: afterImport ? 2 : 1,
            items: [
              {
                kind: 'host',
                value: 'app.lab.example',
                isNew: !afterImport,
                parentValue: null
              },
              {
                kind: 'ip',
                value: '203.0.113.10',
                isNew: false,
                parentValue: null
              }
            ]
          })
        );
      }

      if (path === '/api/assets/sync/import') {
        return Promise.resolve(
          jsonResponse(200, {
            newAssetsCount: 1,
            duplicateSkippedCount: 1,
            items: []
          })
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderPage(node: React.ReactNode) {
  return render(
    <AntdApp>
      <MemoryRouter>
        <AuthProvider>{node}</AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('SharedBrowserPage', () => {
  it('renders the disabled-by-configuration banner when disabled', async () => {
    installFetchMock();
    browserEnabled = false;
    renderPage(<SharedBrowserPage />);

    expect(
      await screen.findByText('Disabled by configuration.')
    ).toBeInTheDocument();
    expect(screen.getByText(/fail closed with 503/)).toBeInTheDocument();
    expect(
      calls.some((call) => call.url === '/api/browser/sessions')
    ).toBe(false);
  });

  it('takes over and hands back an enabled session', async () => {
    installFetchMock();
    renderPage(<SharedBrowserPage />);

    expect(await screen.findByText('app.lab.example:443')).toBeInTheDocument();
    expect(screen.getByText('Unlocked')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Take over' }));

    expect(
      await screen.findByRole('button', { name: 'Hand back' })
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Hand back' }));

    expect(
      await screen.findByRole('button', { name: 'Take over' })
    ).toBeInTheDocument();
    expect(
      calls.some((call) => call.url.endsWith('/takeover'))
    ).toBe(true);
    expect(
      calls.some((call) => call.url.endsWith('/handback'))
    ).toBe(true);
  });
});

describe('AssetSyncPage', () => {
  it('previews then imports only new assets', async () => {
    installFetchMock();
    renderPage(<AssetSyncPage />);

    fireEvent.click(screen.getByRole('button', { name: 'Preview import' }));

    expect(await screen.findByText('app.lab.example')).toBeInTheDocument();
    expect(screen.getByText(/1 new · 1 already exist/)).toBeInTheDocument();

    fireEvent.click(
      screen.getByRole('button', { name: 'Import to Asset Graph' })
    );

    await waitFor(() =>
      expect(
        calls.some((call) => call.url === '/api/assets/sync/import')
      ).toBe(true)
    );
    const importCall = calls.find(
      (call) => call.url === '/api/assets/sync/import'
    );
    const importBody = importCall?.body as { items?: unknown[] };
    expect(importBody?.items).toHaveLength(1);
    expect(importBody?.items?.[0]).toMatchObject({
      value: 'app.lab.example',
      isNew: true
    });
  });
});
