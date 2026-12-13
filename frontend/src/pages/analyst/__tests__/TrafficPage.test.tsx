import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import TrafficPage from '../TrafficPage';

const FLOW_ID = '11111111-1111-1111-1111-111111111111';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let calls: { url: string; method: string }[] = [];

function flowFixture() {
  return {
    id: FLOW_ID,
    tenantId: 'default',
    engagementId: '22222222-2222-2222-2222-222222222222',
    source: 'BrowserExtension',
    timestampUtc: '2026-12-13T10:00:00Z',
    host: 'app.lab.example',
    method: 'GET',
    url: 'https://app.lab.example/login',
    path: '/login',
    statusCode: 200,
    contentType: 'text/html',
    responseSizeBytes: 1234,
    redactedRequestHeaders: 'Host: app.lab.example',
    redactedRequestBodyPreview: '',
    redactedResponseHeaders: 'Content-Type: text/html',
    redactedResponseBodyPreview: '<html>redacted</html>',
    evidenceId: null,
    sha256Hash: 'abcdef0123456789'
  };
}

function installFetchMock(): void {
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
            capabilities: ['ReadRawEvidence']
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

      if (path === '/api/traffic/status') {
        return Promise.resolve(
          jsonResponse(200, { recording: true, port: 8443, totalRecords: 1 })
        );
      }

      if (path.startsWith('/api/traffic?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [flowFixture()],
            total: 1,
            page: 1,
            pageSize: 50
          })
        );
      }

      if (path.startsWith(`/api/traffic/${FLOW_ID}?raw=false`)) {
        return Promise.resolve(
          jsonResponse(200, {
            flow: flowFixture(),
            raw: false,
            requestHeaders: 'Host: app.lab.example',
            requestBody: '',
            responseHeaders: 'Content-Type: text/html',
            responseBody: '<html>redacted</html>'
          })
        );
      }

      if (path.startsWith(`/api/traffic/${FLOW_ID}?raw=true`)) {
        return Promise.resolve(
          jsonResponse(200, {
            flow: flowFixture(),
            raw: true,
            requestHeaders: 'Host: app.lab.example\nCookie: secret-cookie',
            requestBody: '',
            responseHeaders: 'Content-Type: text/html',
            responseBody: '<html>raw-secret-body</html>'
          })
        );
      }

      if (path === '/api/traffic/purge' && method === 'DELETE') {
        return Promise.resolve(jsonResponse(200, { deleted: 1 }));
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderTraffic() {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={['/traffic']}>
        <AuthProvider>
          <TrafficPage />
        </AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('TrafficPage', () => {
  it('defaults the inspector to redacted payloads and reveals raw only on explicit click', async () => {
    installFetchMock();
    renderTraffic();

    expect(await screen.findByText('app.lab.example')).toBeInTheDocument();
    expect(screen.getByText('Recording')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: '/login' }));

    expect(await screen.findByText('Request headers')).toBeInTheDocument();
    expect(
      calls.some((call) => call.url.includes(`raw=false`))
    ).toBe(true);
    expect(calls.some((call) => call.url.includes('raw=true'))).toBe(false);
    fireEvent.click(screen.getByRole('tab', { name: 'Response' }));
    expect(await screen.findByText('<html>redacted</html>')).toBeInTheDocument();
    expect(document.body.textContent).not.toContain('raw-secret-body');

    fireEvent.click(
      screen.getByRole('button', { name: 'Reveal raw (audited)' })
    );

    await waitFor(() =>
      expect(document.body.textContent).toContain('raw-secret-body')
    );
    expect(calls.some((call) => call.url.includes('raw=true'))).toBe(true);
    expect(
      screen.getByText(/Showing raw unredacted payloads/)
    ).toBeInTheDocument();
  });

  it('gates purge behind confirmation', async () => {
    installFetchMock();
    renderTraffic();

    expect(await screen.findByText('app.lab.example')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Purge all' }));
    expect(await screen.findByText('Purge all traffic')).toBeInTheDocument();
    expect(calls.some((call) => call.url === '/api/traffic/purge')).toBe(false);

    const confirmButtons = screen.getAllByRole('button', { name: 'Purge all' });
    fireEvent.click(confirmButtons[confirmButtons.length - 1] as HTMLElement);

    await waitFor(() =>
      expect(calls.some((call) => call.url === '/api/traffic/purge')).toBe(true)
    );
  });
});
