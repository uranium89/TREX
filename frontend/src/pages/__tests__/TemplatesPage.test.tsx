import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../auth/AuthContext';
import TemplatesPage from '../TemplatesPage';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('TemplatesPage', () => {
  it('renders templates read-only and treats names as plain text', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn((url: unknown) => {
        const path = String(url);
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

        if (path === '/api/governance/templates') {
          return Promise.resolve(
            jsonResponse(200, [
              {
                id: 'tpl-1',
                name: '<script>alert(1)</script>',
                version: 3,
                revision: 7,
                actionPolicyDefaults: {},
                budgetMaxActions: 10,
                budgetMaxTokens: 1000,
                budgetMaxDurationSeconds: 60,
                rateLimits: [{ name: 'default', maxActions: 5, window: '00:01:00' }],
                toolProfiles: ['baseline']
              }
            ])
          );
        }

        return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
      })
    );

    const view = render(
      <MemoryRouter initialEntries={['/templates']}>
        <AuthProvider>
          <TemplatesPage />
        </AuthProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText('<script>alert(1)</script>')
    ).toBeInTheDocument();
    expect(view.container.querySelector('script')).toBeNull();
    expect(screen.getByText('v3')).toBeInTheDocument();
    expect(screen.getByText('10 actions / 1000 tokens / 60 s')).toBeInTheDocument();
    expect(
      screen.getByText(/never grant scope, credentials, or approval authority/)
    ).toBeInTheDocument();

    // Read-only: no edit/delete affordances.
    expect(screen.queryAllByRole('button')).toHaveLength(0);
  });
});
