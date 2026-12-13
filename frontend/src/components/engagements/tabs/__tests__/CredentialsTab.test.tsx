import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../../auth/AuthContext';
import CredentialsTab from '../CredentialsTab';

const ID = '11111111-1111-1111-1111-111111111111';
const CRED_ID = 'dddddddd-dddd-dddd-dddd-dddddddddddd';
const SECRET = 's3cr3t-value-do-not-store';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let revealCalls = 0;
let canReveal = true;

function installFetchMock(): void {
  revealCalls = 0;
  vi.stubGlobal(
    'fetch',
    vi.fn((url: unknown, init?: RequestInit) => {
      const path = String(url);
      if (path === '/auth/me') {
        return Promise.resolve(
          jsonResponse(200, {
            subject: 'op@example.com',
            tenantId: 'default',
            roles: ['Operator'],
            capabilities: canReveal ? ['ReadRawEvidence'] : []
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

      if (path === `/api/governance/engagements/${ID}/credentials`) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: CRED_ID,
              engagementId: ID,
              principal: 'svc-user',
              targetService: 'app.lab.example',
              credentialKind: 'Password',
              sourceReference: 'engagement notes',
              maskedPreview: '••••1234',
              discoveredAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (path === `/api/governance/credentials/${CRED_ID}/reveal`) {
        revealCalls += 1;
        return Promise.resolve(jsonResponse(200, { secret: SECRET }));
      }

      void init;
      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderCredentials() {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={[`/engagements/${ID}`]}>
        <AuthProvider>
          <CredentialsTab engagementId={ID} />
        </AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.localStorage.clear();
  canReveal = true;
});

describe('CredentialsTab', () => {
  it('masks secrets by default and reveals only after confirmation, with Hide clearing', async () => {
    installFetchMock();
    renderCredentials();

    expect(await screen.findByText('svc-user')).toBeInTheDocument();
    expect(screen.getByText('••••1234')).toBeInTheDocument();
    expect(screen.queryByText(SECRET)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Reveal (Audited)' }));
    expect(
      await screen.findByText('Reveal credential secret?')
    ).toBeInTheDocument();
    expect(revealCalls).toBe(0);

    fireEvent.click(screen.getByRole('button', { name: 'Confirm reveal' }));

    expect(await screen.findByText(SECRET)).toBeInTheDocument();
    expect(revealCalls).toBe(1);
    expect(window.localStorage.length).toBe(0);

    fireEvent.click(screen.getByRole('button', { name: 'Hide' }));

    await waitFor(() =>
      expect(screen.queryByText(SECRET)).not.toBeInTheDocument()
    );
    expect(screen.getByText('••••1234')).toBeInTheDocument();
  });

  it('clears revealed secrets on unmount', async () => {
    installFetchMock();
    const view = renderCredentials();

    expect(await screen.findByText('svc-user')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Reveal (Audited)' }));
    fireEvent.click(
      await screen.findByRole('button', { name: 'Confirm reveal' })
    );
    expect(await screen.findByText(SECRET)).toBeInTheDocument();

    view.unmount();

    expect(document.body.textContent).not.toContain(SECRET);
    expect(window.localStorage.length).toBe(0);
  });

  it('shows Masked instead of Reveal without the ReadRawEvidence capability', async () => {
    installFetchMock();
    canReveal = false;
    renderCredentials();

    expect(await screen.findByText('svc-user')).toBeInTheDocument();
    expect(screen.getByText('Reveal requires ReadRawEvidence')).toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Reveal (Audited)' })
    ).not.toBeInTheDocument();
  });
});
