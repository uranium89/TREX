import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import EngagementDetailPage from '../EngagementDetailPage';
import RuntimeRedirectPage from '../RuntimeRedirectPage';

const ID = '11111111-1111-1111-1111-111111111111';
const SELF_APPROVAL_ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const OTHER_APPROVAL_ID = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let detailState = 'Running';
let pauseConflict = false;
let detailGetCount = 0;
let calls: { url: string; method: string; body?: unknown }[] = [];

function detailFixture() {
  return {
    id: ID,
    name: 'Alpha assessment',
    state: detailState,
    createdAtUtc: '2026-12-13T09:00:00Z',
    updatedAtUtc: '2026-12-13T10:00:00Z',
    templateId: null,
    templateVersion: null,
    approvedRoe: {
      id: 'roe-1',
      version: 1,
      amendsVersion: null,
      status: 'Approved',
      authorizingParty: 'Client CISO',
      validFromUtc: '2026-12-13T00:00:00Z',
      validUntilUtc: '2027-12-13T00:00:00Z',
      timeZoneId: 'UTC',
      allowRules: ['app.lab.example'],
      denyRules: ['admin.lab.example'],
      permittedActionClasses: ['Passive'],
      rateLimits: [{ name: 'actions', maxActions: 30, window: '00:01:00' }],
      createdBy: 'other@example.com',
      approvedBy: 'other@example.com',
      approvedAtUtc: '2026-12-13T01:00:00Z',
      createdAtUtc: '2026-12-13T00:30:00Z'
    },
    actionPolicy: {
      version: 3,
      updatedBy: 'other@example.com',
      updatedAtUtc: '2026-12-13T01:00:00Z',
      modes: {
        Passive: 'AutoAllow',
        ActiveRead: 'AutoAllow',
        ActiveIntrusive: 'RequireApproval',
        Destructive: 'RequireApproval'
      }
    },
    budget: null,
    stop: null,
    pendingApprovals: [
      {
        id: SELF_APPROVAL_ID,
        engagementId: ID,
        actionName: 'self-action',
        actionClass: 'ActiveIntrusive',
        targetHost: 'app.lab.example',
        targetPort: 443,
        requestedBy: 'op@example.com',
        requestReason: 'Mine',
        requestedAtUtc: '2026-12-13T09:30:00Z',
        expiresAtUtc: '2026-12-13T12:00:00Z',
        status: 'Pending',
        decidedBy: null,
        decidedAtUtc: null,
        decisionReason: null
      },
      {
        id: OTHER_APPROVAL_ID,
        engagementId: ID,
        actionName: 'other-action',
        actionClass: 'ActiveIntrusive',
        targetHost: 'app.lab.example',
        targetPort: 8443,
        requestedBy: 'other@example.com',
        requestReason: 'Theirs',
        requestedAtUtc: '2026-12-13T09:35:00Z',
        expiresAtUtc: '2026-12-13T12:00:00Z',
        status: 'Pending',
        decidedBy: null,
        decidedAtUtc: null,
        decisionReason: null
      }
    ]
  };
}

function installFetchMock(): void {
  detailState = 'Running';
  pauseConflict = false;
  detailGetCount = 0;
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

      if (path === `/api/governance/engagements/${ID}` && method === 'GET') {
        detailGetCount += 1;
        return Promise.resolve(jsonResponse(200, detailFixture()));
      }

      if (path === `/api/governance/engagements/${ID}/roe` && method === 'GET') {
        return Promise.resolve(
          jsonResponse(200, [
            { ...detailFixture().approvedRoe },
            {
              ...detailFixture().approvedRoe,
              id: 'roe-2',
              version: 2,
              status: 'Draft',
              createdBy: 'op@example.com'
            },
            {
              ...detailFixture().approvedRoe,
              id: 'roe-3',
              version: 3,
              status: 'Draft',
              createdBy: 'other@example.com'
            }
          ])
        );
      }

      if (path.startsWith(`/api/governance/engagements/${ID}/audit`)) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              sequence: 1,
              actorId: 'op@example.com',
              actorCategory: 'Human',
              action: 'engagement.created',
              occurredAtUtc: '2026-12-13T09:00:00Z',
              correlationId: 'corr-1',
              outcome: 'Allowed',
              reason: null
            }
          ])
        );
      }

      if (path === `/api/governance/engagements/${ID}/pause`) {
        if (pauseConflict) {
          return Promise.resolve(
            jsonResponse(409, {
              title: 'Conflict.',
              detail: 'The engagement is no longer Running.',
              status: 409
            })
          );
        }

        detailState = 'Paused';
        return Promise.resolve(
          jsonResponse(200, { id: ID, name: 'Alpha assessment', state: 'Paused' })
        );
      }

      if (path.startsWith('/api/governance/approvals/')) {
        return Promise.resolve(jsonResponse(200, {}));
      }

      if (path.endsWith('/policy') && method === 'PUT') {
        return Promise.resolve(jsonResponse(200, detailFixture().actionPolicy));
      }

      if (path.endsWith('/scope/evaluate')) {
        return Promise.resolve(
          jsonResponse(200, {
            host: (body as { host: string }).host,
            port: 443,
            isAllowed: false,
            reason: 'Host is not in the approved RoE scope.',
            matchedRule: null,
            resolvedAddresses: ['198.51.100.7'],
            roeReference: 'roe-v1',
            evaluatedAtUtc: '2026-12-13T10:00:00Z',
            expiresAtUtc: '2026-12-13T10:05:00Z'
          })
        );
      }

      if (path.includes('/reports/preview')) {
        return Promise.resolve(
          jsonResponse(200, {
            engagementId: ID,
            engagementName: 'Alpha assessment',
            state: detailState,
            createdAtUtc: '2026-12-13T09:00:00Z',
            generatedAtUtc: '2026-12-13T10:00:00Z',
            roeReference: 'v1',
            roeValidFromUtc: '2026-12-13T00:00:00Z',
            roeValidUntilUtc: '2027-12-13T00:00:00Z',
            scopeRules: ['app.lab.example'],
            findings: []
          })
        );
      }

      if (path.includes('/reports/download')) {
        return Promise.resolve(
          new Response(new Blob(['%PDF-fake'], { type: 'application/pdf' }), {
            status: 200,
            headers: {
              'Content-Type': 'application/pdf',
              'Content-Disposition': 'attachment; filename="trex-report.pdf"'
            }
          })
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderDetail(initialPath = `/engagements/${ID}`) {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={[initialPath]}>
        <AuthProvider>
          <Routes>
            <Route path="/engagements/:id" element={<EngagementDetailPage />} />
            <Route
              path="/engagements/:id/runtime"
              element={<RuntimeRedirectPage />}
            />
          </Routes>
        </AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('EngagementDetailPage', () => {
  it('requires confirmation before pausing, then reloads state', async () => {
    installFetchMock();
    renderDetail();

    expect((await screen.findAllByText('Alpha assessment')).length).toBeGreaterThan(0);

    const pauseButtons = screen.getAllByRole('button', { name: 'Pause' });
    fireEvent.click(pauseButtons[0] as HTMLElement);
    expect(await screen.findByText("Confirm 'pause'?")).toBeInTheDocument();
    expect(calls.some((call) => call.url.endsWith('/pause'))).toBe(false);

    fireEvent.click(screen.getByRole('button', { name: 'Confirm pause' }));

    await waitFor(() =>
      expect(calls.some((call) => call.url.endsWith('/pause'))).toBe(true)
    );
    expect(await screen.findAllByText('Paused')).not.toHaveLength(0);
  });

  it('hides self-approval affordances for RoE drafts and approval requests', async () => {
    installFetchMock();
    renderDetail();

    expect((await screen.findAllByText('Alpha assessment')).length).toBeGreaterThan(0);

    await waitFor(() =>
      expect(screen.getByText('You cannot approve your own RoE.')).toBeInTheDocument()
    );
    expect(screen.getByText('Self-approval blocked')).toBeInTheDocument();

    // The other operator's draft/request still expose Approve buttons.
    expect(
      screen.getAllByRole('button', { name: 'Approve' }).length
    ).toBeGreaterThanOrEqual(2);
    expect(screen.getByText(/other-action/)).toBeInTheDocument();
  });

  it('reloads engagement state after a 409 conflict', async () => {
    installFetchMock();
    pauseConflict = true;
    detailState = 'Running';
    renderDetail();

    expect((await screen.findAllByText('Alpha assessment')).length).toBeGreaterThan(0);
    const loadsBefore = detailGetCount;

    const pauseButtons = screen.getAllByRole('button', { name: 'Pause' });
    fireEvent.click(pauseButtons[0] as HTMLElement);
    fireEvent.click(await screen.findByRole('button', { name: 'Confirm pause' }));

    await waitFor(() =>
      expect(
        screen.getByText('The engagement is no longer Running.')
      ).toBeInTheDocument()
    );
    expect(detailGetCount).toBeGreaterThan(loadsBefore);
  });

  it('redirects the runtime route into the exploration-graph tab', async () => {
    installFetchMock();
    renderDetail(`/engagements/${ID}/runtime`);

    expect((await screen.findAllByText('Alpha assessment')).length).toBeGreaterThan(0);
    expect(screen.getAllByText('Exploration graph').length).toBeGreaterThan(0);
  });

  it('evaluates scope against the API and renders the decision', async () => {
    installFetchMock();
    renderDetail();

    expect((await screen.findAllByText('Alpha assessment')).length).toBeGreaterThan(0);

    const hostInput = await screen.findByLabelText('Host or IP');
    fireEvent.change(hostInput, { target: { value: 'evil.example' } });
    fireEvent.click(screen.getByRole('button', { name: 'Evaluate scope' }));

    expect(await screen.findByText('Denied')).toBeInTheDocument();
    expect(
      screen.getByText('Host is not in the approved RoE scope.')
    ).toBeInTheDocument();
    expect(
      calls.some((call) => call.url.endsWith('/scope/evaluate'))
    ).toBe(true);
  });

  it('downloads the PDF report as a blob from the report tab', async () => {
    installFetchMock();
    const createObjectURL = vi.fn(() => 'blob:report');
    const revokeObjectURL = vi.fn();
    Object.assign(URL, { createObjectURL, revokeObjectURL });
    renderDetail(`/engagements/${ID}?tab=report`);

    expect((await screen.findAllByText('Alpha assessment')).length).toBeGreaterThan(0);
    fireEvent.click(await screen.findByRole('button', { name: 'PDF' }));

    await waitFor(() =>
      expect(
        calls.some((call) => call.url.includes('/reports/download?format=pdf'))
      ).toBe(true)
    );
    expect(createObjectURL).toHaveBeenCalled();
  });
});
