import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import FindingsPage from '../FindingsPage';

const FINDING_ID = '11111111-1111-1111-1111-111111111111';
const ENGAGEMENT_ID = '22222222-2222-2222-2222-222222222222';
const EVIDENCE_ID = '33333333-3333-3333-3333-333333333333';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let calls: { url: string; method: string; body?: unknown }[] = [];

function installFetchMock(): void {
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

      if (path.startsWith('/api/governance/findings?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                id: FINDING_ID,
                engagementId: ENGAGEMENT_ID,
                engagementName: 'Alpha assessment',
                title: '<script>alert(1)</script> XSS',
                status: 'Proposed',
                cvssScore: 7.5,
                severity: 'High',
                cweId: 'CWE-79',
                affectedHost: 'app.lab.example',
                affectedPort: 443,
                updatedAtUtc: '2026-12-13T10:00:00Z',
                evidenceCount: 1,
                retestCount: 0,
                latestRetest: null
              }
            ],
            total: 1,
            page: 1,
            pageSize: 20
          })
        );
      }

      if (path === `/api/governance/findings/${FINDING_ID}` && method === 'GET') {
        return Promise.resolve(
          jsonResponse(200, {
            finding: {
              id: FINDING_ID,
              engagementId: ENGAGEMENT_ID,
              engagementName: 'Alpha assessment',
              title: '<script>alert(1)</script> XSS',
              status: 'Proposed',
              cvssScore: 7.5,
              severity: 'High',
              cweId: 'CWE-79',
              affectedHost: 'app.lab.example',
              affectedPort: 443,
              updatedAtUtc: '2026-12-13T10:00:00Z',
              evidenceCount: 1,
              retestCount: 0,
              latestRetest: null
            },
            summary: 'Reflected input not encoded.',
            originalClaim: 'XSS on search page',
            cvssV4Vector: 'CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:N/VA:N/SC:N/SI:N/SA:N',
            severitySource: 'AgentProposed',
            severityReviewedBy: null,
            sourceKind: 'ToolObservation',
            sourceReference: 'scanner-1',
            createdBy: 'agent-1',
            createdAtUtc: '2026-12-13T09:00:00Z',
            evidence: [
              {
                evidenceId: EVIDENCE_ID,
                direction: 'Response',
                sha256: 'abcdef0123456789abcdef0123456789'
              }
            ],
            transitions: [],
            retests: []
          })
        );
      }

      if (
        path === `/api/governance/findings/${FINDING_ID}/verify` ||
        path === `/api/governance/findings/${FINDING_ID}/severity`
      ) {
        return Promise.resolve(jsonResponse(200, { id: FINDING_ID }));
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderFindings() {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={['/findings']}>
        <AuthProvider>
          <FindingsPage />
        </AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('FindingsPage', () => {
  it('renders a script-like title as text and searches with the q parameter', async () => {
    installFetchMock();
    const view = renderFindings();

    expect(
      await screen.findByText('<script>alert(1)</script> XSS')
    ).toBeInTheDocument();
    expect(view.container.querySelector('script')).toBeNull();
    expect(screen.getByText('High')).toBeInTheDocument();

    const search = screen.getByPlaceholderText('Title, summary, host, CWE');
    fireEvent.change(search, { target: { value: 'xss' } });

    await waitFor(() =>
      expect(calls.some((call) => call.url.includes('q=xss'))).toBe(true)
    );
  });

  it('submits evidence-backed verification from the detail drawer', async () => {
    installFetchMock();
    renderFindings();

    expect(
      await screen.findByText('<script>alert(1)</script> XSS')
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Open' }));

    expect(
      await screen.findByText('Verify against evidence')
    ).toBeInTheDocument();

    fireEvent.change(screen.getByPlaceholderText('Evidence ID from the list below'), {
      target: { value: EVIDENCE_ID }
    });
    fireEvent.change(screen.getByLabelText('Quote from evidence'), {
      target: { value: '<script>alert(1)</script>' }
    });
    fireEvent.click(screen.getByRole('button', { name: 'Verify finding' }));

    await waitFor(() =>
      expect(
        calls.some(
          (call) =>
            call.url === `/api/governance/findings/${FINDING_ID}/verify`
        )
      ).toBe(true)
    );
    const verifyCall = calls.find((call) => call.url.endsWith('/verify'));
    expect(verifyCall?.body).toMatchObject({
      evidenceId: EVIDENCE_ID,
      direction: 'Response',
      quote: '<script>alert(1)</script>'
    });
  });
});
