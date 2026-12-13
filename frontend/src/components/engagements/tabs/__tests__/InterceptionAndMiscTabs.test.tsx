import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../../auth/AuthContext';
import AssetCoverageTab from '../AssetCoverageTab';
import InterceptionApprovalTab from '../InterceptionApprovalTab';
import RetestsTab from '../RetestsTab';
import TestAssetsTab from '../TestAssetsTab';

const ID = '11111111-1111-1111-1111-111111111111';
const SELF_ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const OTHER_ID = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const FINDING_ID = 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let calls: { url: string; method: string; body?: unknown }[] = [];

function approvalFixture(id: string, requestedBy: string, status = 'Pending') {
  return {
    id,
    engagementId: ID,
    actionName: `action-${id.slice(0, 1)}`,
    actionClass: 'ActiveIntrusive',
    targetHost: 'app.lab.example',
    targetPort: 443,
    requestedBy,
    requestReason: 'Needs review',
    requestedAtUtc: '2026-12-13T09:30:00Z',
    expiresAtUtc: '2026-12-13T12:00:00Z',
    status,
    decidedBy: status === 'Pending' ? null : 'decider@example.com',
    decidedAtUtc: status === 'Pending' ? null : '2026-12-13T10:00:00Z',
    decisionReason: status === 'Pending' ? null : 'ok'
  };
}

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

      if (path === `/api/governance/engagements/${ID}`) {
        return Promise.resolve(
          jsonResponse(200, {
            id: ID,
            name: 'Alpha',
            state: 'Running',
            createdAtUtc: '2026-12-13T09:00:00Z',
            updatedAtUtc: '2026-12-13T10:00:00Z',
            templateId: null,
            templateVersion: null,
            approvedRoe: null,
            actionPolicy: null,
            budget: null,
            stop: null,
            pendingApprovals: [
              approvalFixture(SELF_ID, 'op@example.com'),
              approvalFixture(OTHER_ID, 'other@example.com')
            ]
          })
        );
      }

      if (path === `/api/governance/engagements/${ID}/approvals/history`) {
        return Promise.resolve(
          jsonResponse(200, [
            approvalFixture(
              'ffffffff-ffff-ffff-ffff-ffffffffffff',
              'other@example.com',
              'Approved'
            )
          ])
        );
      }

      if (path.startsWith('/api/governance/approvals/')) {
        return Promise.resolve(jsonResponse(200, {}));
      }

      if (path === `/api/governance/engagements/${ID}/test-assets`) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'asset-1',
              label: 'app.lab.example',
              assetType: 'Host',
              targetGateStatus: 'Authorized',
              coverage: 'Explored',
              discoveredAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (path === `/api/governance/engagements/${ID}/retests`) {
        return Promise.resolve(jsonResponse(200, []));
      }

      if (path === `/api/governance/findings/${FINDING_ID}/retests`) {
        return Promise.resolve(jsonResponse(200, { id: 'retest-1' }));
      }

      if (path === `/api/governance/engagements/${ID}/graph`) {
        return Promise.resolve(
          jsonResponse(200, {
            assets: [
              {
                id: 'asset-1',
                type: 'Host',
                value: 'app.lab.example',
                source: 'import',
                provenance: null,
                discoveredAtUtc: '2026-12-13T09:00:00Z'
              }
            ],
            assetEdges: [],
            nodes: [],
            nodeEdges: [],
            anchors: []
          })
        );
      }

      if (path === `/api/governance/engagements/${ID}/coverage`) {
        return Promise.resolve(
          jsonResponse(200, {
            goals: [],
            assets: [
              { id: 'asset-1', label: 'app.lab.example', status: 'Explored' }
            ],
            isComplete: true,
            notes: ''
          })
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderTab(node: React.ReactNode) {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={[`/engagements/${ID}`]}>
        <AuthProvider>{node}</AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('InterceptionApprovalTab', () => {
  it('blocks self-approval and records allow decisions for others', async () => {
    installFetchMock();
    renderTab(<InterceptionApprovalTab engagementId={ID} />);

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
});

describe('TestAssetsTab', () => {
  it('renders target-gate and coverage status badges', async () => {
    installFetchMock();
    renderTab(<TestAssetsTab engagementId={ID} />);

    expect(await screen.findByText('app.lab.example')).toBeInTheDocument();
    expect(screen.getByText('Authorized')).toBeInTheDocument();
    expect(screen.getByText('Explored')).toBeInTheDocument();
    expect(
      screen.getByText(/never scanned until authorized/)
    ).toBeInTheDocument();
  });
});

describe('AssetCoverageTab', () => {
  it('shows coverage summary counts and tested progress', async () => {
    installFetchMock();
    renderTab(<AssetCoverageTab engagementId={ID} />);

    expect(await screen.findByText(/100% tested/)).toBeInTheDocument();
    expect(screen.getByText('In scope 1')).toBeInTheDocument();
    expect(screen.getByText('Tested 1')).toBeInTheDocument();
  });
});

describe('RetestsTab', () => {
  it('submits a retest from the modal with the fixed tool version', async () => {
    installFetchMock();
    renderTab(<RetestsTab engagementId={ID} />);

    expect(await screen.findByText('No retests recorded.')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Run retest' }));
    fireEvent.change(await screen.findByLabelText('Finding ID'), {
      target: { value: FINDING_ID }
    });

    const submitButtons = screen.getAllByRole('button', { name: 'Run retest' });
    fireEvent.click(
      submitButtons[submitButtons.length - 1] as HTMLElement
    );

    await waitFor(() =>
      expect(
        calls.some(
          (call) => call.url === `/api/governance/findings/${FINDING_ID}/retests`
        )
      ).toBe(true)
    );
    const retestCall = calls.find((call) =>
      call.url.includes(`/findings/${FINDING_ID}/retests`)
    );
    expect(retestCall?.body).toMatchObject({
      result: 'CannotConfirm',
      method: 'manual',
      toolVersion: 1,
      actionClass: 'ActiveRead'
    });
  });
});
