import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import ProtectedRoute from '../../../auth/ProtectedRoute';
import { ThemeProvider } from '../../../theme/ThemeContext';
import OperatorLayout from '../OperatorLayout';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let calls: string[] = [];

function installFetchMock(): void {
  calls = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((url: unknown) => {
      const path = String(url);
      calls.push(path);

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

      if (path === '/api/governance/approvals/pending-count') {
        return Promise.resolve(jsonResponse(200, { pendingCount: 3 }));
      }

      if (path.startsWith('/api/governance/search')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                kind: 'Page',
                id: 'findings',
                title: 'Findings',
                subtitle: 'Analyst workspace',
                route: '/findings'
              }
            ]
          })
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderLayout(): HTMLElement {
  const view = render(
    <MemoryRouter initialEntries={['/dashboard']}>
      <ThemeProvider>
        <AuthProvider>
          <Routes>
            <Route
              element={
                <ProtectedRoute>
                  <OperatorLayout />
                </ProtectedRoute>
              }
            >
              <Route path="/dashboard" element={<div>DashHome</div>} />
              <Route path="/findings" element={<div>FindingsHome</div>} />
            </Route>
            <Route path="/login" element={<div>LoginHome</div>} />
            <Route path="/account/password" element={<div>PasswordHome</div>} />
            <Route path="/system/settings" element={<div>SettingsHome</div>} />
          </Routes>
        </AuthProvider>
      </ThemeProvider>
    </MemoryRouter>
  );
  return view.container;
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe('OperatorLayout', () => {
  it('renders navigation routes, skip link, and the pending approvals badge', async () => {
    installFetchMock();
    const container = renderLayout();

    expect(await screen.findByText('DashHome')).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: /Dashboard/ })).toBeInTheDocument();
    expect(screen.getByRole('menuitem', { name: /Tasks/ })).toBeInTheDocument();
    expect(
      screen.getByRole('menuitem', { name: /Approval Records/ })
    ).toBeInTheDocument();
    expect(
      screen.getByRole('menuitem', { name: /System Settings/ })
    ).toBeInTheDocument();

    const skipLink = screen.getByText('Skip to main content').closest('a');
    expect(skipLink?.getAttribute('href')).toBe('#main');

    await waitFor(() => {
      expect(
        container.querySelector('.ant-badge-count')?.textContent
      ).toBe('3');
    });
    expect(
      calls.some((url) => url === '/api/governance/approvals/pending-count')
    ).toBe(true);
  });

  it('opens global search on Ctrl+K and navigates to the selected result', async () => {
    installFetchMock();
    renderLayout();
    expect(await screen.findByText('DashHome')).toBeInTheDocument();

    fireEvent.keyDown(window, { key: 'k', ctrlKey: true });

    const input = await screen.findByPlaceholderText(/Search tasks and navigation/);
    fireEvent.change(input, { target: { value: 'find' } });

    const routeText = await screen.findByText('/findings');
    fireEvent.click(routeText);

    expect(await screen.findByText('FindingsHome')).toBeInTheDocument();
    expect(
      calls.some((url) => url.startsWith('/api/governance/search?q=find'))
    ).toBe(true);
  });

  it('toggles the theme from the top bar', async () => {
    installFetchMock();
    renderLayout();
    expect(await screen.findByText('DashHome')).toBeInTheDocument();

    fireEvent.click(
      screen.getByRole('button', { name: 'Toggle light and dark theme' })
    );

    await waitFor(() =>
      expect(window.localStorage.getItem('trex.theme')).toBe('dark')
    );
  });
});
