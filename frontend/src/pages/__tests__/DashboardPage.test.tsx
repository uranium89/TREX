import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../auth/AuthContext';
import DashboardPage from '../DashboardPage';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

function summaryFixture(globalStopActive: boolean) {
  return {
    engagementsByState: {
      draft: 1,
      pendingApproval: 1,
      approved: 0,
      running: 2,
      paused: 1,
      completed: 0,
      aborted: 0,
      total: 5
    },
    pendingApprovalsCount: 2,
    findingsBySeverity: {
      critical: 1,
      high: 2,
      medium: 3,
      low: 4,
      info: 5,
      verifiedCount: 6,
      pendingCount: 9,
      total: 15
    },
    totalTokensUsed: 12345,
    totalActiveWorkers: 3,
    globalStopActive,
    globalStopReason: globalStopActive ? 'Incident drill' : null,
    activeEngagements: [
      {
        id: '11111111-1111-1111-1111-111111111111',
        name: 'Alpha assessment',
        state: 'Running',
        updatedAtUtc: '2026-12-13T10:00:00Z'
      }
    ],
    recentAudit: []
  };
}

let dashboardCalls = 0;
let failFirstDashboard = false;
let calls: { url: string; method: string }[] = [];

function installFetchMock(): void {
  dashboardCalls = 0;
  calls = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((url: unknown, init?: RequestInit) => {
      const path = String(url);
      const method = init?.method ?? 'GET';
      calls.push({ url: path, method });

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

      if (path === '/api/governance/dashboard') {
        dashboardCalls += 1;
        if (failFirstDashboard && dashboardCalls === 1) {
          return Promise.resolve(
            jsonResponse(500, { title: 'Boom.', detail: 'Dashboard exploded.' })
          );
        }

        return Promise.resolve(
          jsonResponse(200, summaryFixture(dashboardCalls === 1))
        );
      }

      if (
        path === '/api/governance/clear-global-stop' ||
        path.includes('/pause')
      ) {
        return Promise.resolve(jsonResponse(200, { scope: 'Global', isStopped: false }));
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderDashboard() {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={['/dashboard']}>
        <AuthProvider>
          <Routes>
            <Route path="/dashboard" element={<DashboardPage />} />
            <Route path="/engagements/:id" element={<div>DetailHome</div>} />
          </Routes>
        </AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  failFirstDashboard = false;
});

describe('DashboardPage', () => {
  it('renders KPI metrics and active engagements', async () => {
    installFetchMock();
    renderDashboard();

    expect(await screen.findByText('Alpha assessment')).toBeInTheDocument();
    expect(screen.getByText('Pending approvals')).toBeInTheDocument();
    expect(screen.getByText('12,345')).toBeInTheDocument();
    expect(screen.getByText('Critical / High')).toBeInTheDocument();
  });

  it('gates clearing the global stop behind confirmation', async () => {
    installFetchMock();
    renderDashboard();

    expect(await screen.findByText('Global stop is active')).toBeInTheDocument();
    fireEvent.click(
      screen.getByRole('button', { name: 'Clear global stop' })
    );

    expect(await screen.findByText('Clear the global stop?')).toBeInTheDocument();
    expect(
      calls.some((call) => call.url.includes('clear-global-stop'))
    ).toBe(false);

    const confirmButtons = screen.getAllByRole('button', {
      name: 'Clear global stop'
    });
    fireEvent.click(confirmButtons[confirmButtons.length - 1] as HTMLElement);

    await waitFor(() =>
      expect(
        calls.some((call) => call.url.includes('clear-global-stop'))
      ).toBe(true)
    );
    await waitFor(() =>
      expect(screen.queryByText('Global stop is active')).not.toBeInTheDocument()
    );
  });

  it('shows an error alert with retry after a failed load', async () => {
    installFetchMock();
    failFirstDashboard = true;
    renderDashboard();

    expect(await screen.findByText('Could not load the dashboard')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));

    expect(await screen.findByText('Alpha assessment')).toBeInTheDocument();
  });

  it('gates pause behind confirmation before calling the API', async () => {
    installFetchMock();
    renderDashboard();

    expect(await screen.findByText('Alpha assessment')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Pause' }));

    expect(await screen.findByText(/Pause 'Alpha assessment'\?/)).toBeInTheDocument();
    expect(calls.some((call) => call.url.includes('/pause'))).toBe(false);

    fireEvent.click(screen.getByRole('button', { name: 'Confirm pause' }));

    await waitFor(() =>
      expect(calls.some((call) => call.url.includes('/pause'))).toBe(true)
    );
  });
});
