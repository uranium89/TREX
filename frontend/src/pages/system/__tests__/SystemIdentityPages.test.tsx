import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import SystemAccountsPage from '../SystemAccountsPage';
import SystemAgentKeysPage from '../SystemAgentKeysPage';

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
            subject: 'admin@example.com',
            tenantId: 'default',
            roles: ['Admin'],
            capabilities: ['ManageUsers']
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

      if (path === '/api/identity/accounts') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'acct-1',
              email: 'op@example.com',
              displayName: 'Operator One',
              roles: ['Operator'],
              status: 'Active',
              failedLoginCount: 0,
              lockoutEndUtc: null,
              createdAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (path === '/api/identity/accounts/acct-1/reset-token') {
        return Promise.resolve(
          jsonResponse(200, {
            accountId: 'acct-1',
            token: 'one-time-reset-token-123',
            expiresAtUtc: '2026-12-13T12:00:00Z'
          })
        );
      }

      if (path === '/api/identity/agent-keys' && method === 'GET') {
        return Promise.resolve(jsonResponse(200, []));
      }

      if (path === '/api/identity/agent-keys' && method === 'POST') {
        return Promise.resolve(
          jsonResponse(200, {
            id: 'key-1',
            name: (body as { name: string }).name,
            capabilities: (body as { capabilities: string[] }).capabilities,
            createdAtUtc: '2026-12-13T10:00:00Z',
            expiresAtUtc: null,
            plaintextKey: 'trex-machine-key-plaintext-once'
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
  window.localStorage.clear();
});

describe('SystemAccountsPage', () => {
  it('shows a reset token ephemerally and clears it on dismiss', async () => {
    installFetchMock();
    renderPage(<SystemAccountsPage />);

    expect(await screen.findByText('op@example.com')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Reset' }));

    expect(
      await screen.findByText('one-time-reset-token-123')
    ).toBeInTheDocument();
    expect(window.localStorage.length).toBe(0);

    fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }));

    await waitFor(() =>
      expect(
        screen.queryByText('one-time-reset-token-123')
      ).not.toBeInTheDocument()
    );
  });
});

describe('SystemAgentKeysPage', () => {
  it('shows a newly created key once in a modal and clears it on close', async () => {
    installFetchMock();
    renderPage(<SystemAgentKeysPage />);

    expect(
      await screen.findByText('No agent keys for this tenant.')
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: '+ Create key' }));
    fireEvent.change(await screen.findByLabelText('Name'), {
      target: { value: 'ci-runner' }
    });
    fireEvent.click(screen.getByRole('button', { name: 'Create' }));

    expect(
      await screen.findByText('trex-machine-key-plaintext-once')
    ).toBeInTheDocument();
    expect(window.localStorage.length).toBe(0);

    fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }));

    await waitFor(() =>
      expect(
        screen.queryByText('trex-machine-key-plaintext-once')
      ).not.toBeInTheDocument()
    );
    expect(
      calls.some(
        (call) => call.url === '/api/identity/agent-keys' && call.method === 'POST'
      )
    ).toBe(true);
  });
});
