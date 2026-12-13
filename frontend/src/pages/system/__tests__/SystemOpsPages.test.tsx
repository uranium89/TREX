import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import SystemApprovalsPage from '../SystemApprovalsPage';
import SystemLogsPage from '../SystemLogsPage';
import SystemSettingsPage from '../SystemSettingsPage';

const SELF_ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const OTHER_ID = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let calls: { url: string; method: string; body?: unknown }[] = [];
let approvalsForbidden = false;

function approvalFixture(id: string, requestedBy: string) {
  return {
    id,
    engagementId: 'eng-1',
    actionName: `action-${id.slice(0, 1)}`,
    actionClass: 'ActiveIntrusive',
    targetHost: 'app.lab.example',
    targetPort: 443,
    requestedBy,
    requestReason: 'Needs review',
    requestedAtUtc: '2026-12-13T09:30:00Z',
    expiresAtUtc: '2026-12-13T12:00:00Z',
    status: 'Pending',
    decidedBy: null,
    decidedAtUtc: null,
    decisionReason: null
  };
}

function installFetchMock(): void {
  calls = [];
  approvalsForbidden = false;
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

      if (path.startsWith('/api/system/logs')) {
        const afterSeq = Number(
          new URLSearchParams(path.split('?')[1] ?? '').get('afterSeq') ?? '0'
        );
        if (afterSeq === 0) {
          return Promise.resolve(
            jsonResponse(200, [
              {
                sequence: 1,
                timestampUtc: '2026-12-13T10:00:00Z',
                level: 'Information',
                category: 'Trex.Api',
                message: 'first log line'
              },
              {
                sequence: 2,
                timestampUtc: '2026-12-13T10:00:01Z',
                level: 'Warning',
                category: 'Trex.Api',
                message: 'second log line'
              }
            ])
          );
        }

        return Promise.resolve(
          jsonResponse(200, [
            {
              sequence: 3,
              timestampUtc: '2026-12-13T10:00:03Z',
              level: 'Error',
              category: 'Trex.Api',
              message: 'third log line'
            }
          ])
        );
      }

      if (path.startsWith('/api/governance/approvals?')) {
        if (approvalsForbidden) {
          return Promise.resolve(
            jsonResponse(403, {
              title: 'Forbidden.',
              detail: 'Missing ApproveActions capability.',
              status: 403
            })
          );
        }

        return Promise.resolve(
          jsonResponse(200, {
            items: [
              approvalFixture(SELF_ID, 'op@example.com'),
              approvalFixture(OTHER_ID, 'other@example.com')
            ],
            total: 2,
            page: 1,
            pageSize: 20
          })
        );
      }

      if (path.startsWith('/api/governance/approvals/')) {
        return Promise.resolve(jsonResponse(200, {}));
      }

      if (path === '/api/system/settings' && method === 'GET') {
        return Promise.resolve(
          jsonResponse(200, {
            defaultMaxConcurrentWorkers: 4,
            noiseProfile: 'Balanced',
            defaultTaskTokenBudget: 200000,
            defaultTaskTurnBudget: 100,
            defaultIntentTokenBudget: 20000,
            defaultIntentTurnBudget: 10,
            defaultRetentionDays: 365
          })
        );
      }

      if (path === '/api/system/settings/ssrf-check') {
        return Promise.resolve(
          jsonResponse(200, {
            allowed: false,
            detail: 'Blocked: destination resolves to a private address.'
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

describe('SystemLogsPage', () => {
  it('polls incrementally by sequence and supports pause', async () => {
    installFetchMock();
    renderPage(<SystemLogsPage />);

    expect(await screen.findByText('first log line')).toBeInTheDocument();
    expect(screen.getByText('second log line')).toBeInTheDocument();
    expect(screen.getByText('2 lines')).toBeInTheDocument();
    expect(screen.getByText('1 warnings')).toBeInTheDocument();

    // Next poll (3s) fetches afterSeq=2 and appends the third line.
    expect(await screen.findByText('third log line')).toBeInTheDocument();
    expect(
      calls.some((call) => call.url.includes('afterSeq=2'))
    ).toBe(true);

    fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
    expect(
      screen.getByRole('button', { name: 'Resume' })
    ).toBeInTheDocument();
  });
});

describe('SystemApprovalsPage', () => {
  it('blocks self-approval and allows deciding others', async () => {
    installFetchMock();
    renderPage(<SystemApprovalsPage />);

    expect(await screen.findByText('Self-approval blocked')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Allow' }));

    await waitFor(() =>
      expect(
        calls.some(
          (call) =>
            call.url === `/api/governance/approvals/${OTHER_ID}/approve`
        )
      ).toBe(true)
    );
  });

  it('renders an explicit 403 alert instead of crashing', async () => {
    installFetchMock();
    approvalsForbidden = true;
    renderPage(<SystemApprovalsPage />);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('403 Forbidden');
    expect(alert).toHaveTextContent('Missing ApproveActions capability.');
  });
});

describe('SystemSettingsPage', () => {
  it('renders the SSRF self-check verdict', async () => {
    installFetchMock();
    renderPage(<SystemSettingsPage />);

    expect(
      await screen.findByText('Egress / SSRF verification')
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Run self-check' }));

    expect(
      await screen.findByText(/Blocked — Blocked: destination resolves/)
    ).toBeInTheDocument();
    expect(
      calls.some((call) => call.url === '/api/system/settings/ssrf-check')
    ).toBe(true);
  });
});
