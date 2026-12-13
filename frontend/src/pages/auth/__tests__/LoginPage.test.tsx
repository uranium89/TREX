import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import LoginPage from '../LoginPage';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

interface RecordedCall {
  url: string;
  method: string;
  body?: unknown;
}

let loginStatus = 200;
let calls: RecordedCall[] = [];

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

      if (path === '/auth/config') {
        return Promise.resolve(
          jsonResponse(200, {
            localAccountsEnabled: true,
            oidcEnabled: true,
            headerFallbackEnabled: false
          })
        );
      }

      if (path === '/auth/me') {
        return Promise.resolve(
          jsonResponse(401, { title: 'Authentication is required.', status: 401 })
        );
      }

      if (path === '/auth/accounts/login') {
        if (loginStatus === 200) {
          return Promise.resolve(
            jsonResponse(200, {
              subject: 'op@example.com',
              tenantId: 'default',
              roles: ['Operator'],
              capabilities: []
            })
          );
        }

        return Promise.resolve(
          jsonResponse(loginStatus, {
            title:
              loginStatus === 429 ? 'Too many attempts.' : 'Invalid email or password.',
            detail:
              loginStatus === 429
                ? 'Too many login attempts. Try again later.'
                : 'Invalid email or password.',
            status: loginStatus
          })
        );
      }

      if (path === '/auth/oidc/exchange') {
        return Promise.resolve(
          jsonResponse(200, {
            subject: 'oidc@example.com',
            tenantId: 'default',
            roles: ['Operator'],
            capabilities: []
          })
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderLogin(): HTMLElement {
  const view = render(
    <MemoryRouter initialEntries={['/login']}>
      <AuthProvider>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/dashboard" element={<div>DashboardHome</div>} />
        </Routes>
      </AuthProvider>
    </MemoryRouter>
  );
  return view.container;
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.localStorage.clear();
  loginStatus = 200;
});

describe('LoginPage', () => {
  it('submits credentials as JSON, stores nothing, and redirects to the dashboard', async () => {
    installFetchMock();
    const setItem = vi.spyOn(Storage.prototype, 'setItem');
    const container = renderLogin();

    const email = await screen.findByPlaceholderText('operator@example.com');
    fireEvent.change(email, { target: { value: 'op@example.com' } });
    const password = container.querySelector<HTMLInputElement>(
      'input[type="password"]'
    );
    expect(password).not.toBeNull();
    fireEvent.change(password as HTMLInputElement, {
      target: { value: 'correct horse battery' }
    });

    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('DashboardHome')).toBeInTheDocument();

    const loginCall = calls.find(
      (call) => call.url === '/auth/accounts/login' && call.method === 'POST'
    );
    expect(loginCall?.body).toEqual({
      email: 'op@example.com',
      password: 'correct horse battery'
    });
    expect(window.localStorage.length).toBe(0);
    expect(setItem).not.toHaveBeenCalled();
  });

  it('shows an alert on 401 without navigating away', async () => {
    installFetchMock();
    loginStatus = 401;
    const container = renderLogin();

    fireEvent.change(await screen.findByPlaceholderText('operator@example.com'), {
      target: { value: 'op@example.com' }
    });
    fireEvent.change(
      container.querySelector<HTMLInputElement>('input[type="password"]') as HTMLInputElement,
      { target: { value: 'wrong-password' } }
    );
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    const alert = await screen.findByRole('alert');
    await waitFor(() => expect(alert).toHaveTextContent('Invalid email or password.'));
    expect(screen.queryByText('DashboardHome')).not.toBeInTheDocument();
  });

  it('shows retry guidance on 429 rate limiting', async () => {
    installFetchMock();
    loginStatus = 429;
    const container = renderLogin();

    fireEvent.change(await screen.findByPlaceholderText('operator@example.com'), {
      target: { value: 'op@example.com' }
    });
    fireEvent.change(
      container.querySelector<HTMLInputElement>('input[type="password"]') as HTMLInputElement,
      { target: { value: 'some-password-123' } }
    );
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    const alert = await screen.findByRole('alert');
    await waitFor(() =>
      expect(alert).toHaveTextContent('Too many sign-in attempts')
    );
  });

  it('exchanges an OIDC ID token through the token form', async () => {
    installFetchMock();
    renderLogin();

    fireEvent.click(
      await screen.findByRole('button', { name: /Use an OpenID Connect token/ })
    );
    const tokenBox = await screen.findByLabelText('OpenID Connect ID token');
    fireEvent.change(tokenBox, { target: { value: 'header.payload.signature' } });
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with token' }));

    expect(await screen.findByText('DashboardHome')).toBeInTheDocument();
    const exchangeCall = calls.find((call) => call.url === '/auth/oidc/exchange');
    expect(exchangeCall?.body).toEqual({ idToken: 'header.payload.signature' });
    expect(window.localStorage.length).toBe(0);
  });
});
