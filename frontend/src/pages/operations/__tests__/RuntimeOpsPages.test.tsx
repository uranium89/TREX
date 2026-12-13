import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import AssetsPage from '../AssetsPage';
import LlmRecordingPage from '../LlmRecordingPage';
import ToolExecutionPage from '../ToolExecutionPage';
import WorkspacePage from '../WorkspacePage';

const ENGAGEMENT_ID = '22222222-2222-2222-2222-222222222222';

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

      if (path.startsWith('/api/tools/executions')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                id: 'run-1',
                engagementId: ENGAGEMENT_ID,
                engagementName: 'Alpha',
                intentId: null,
                toolName: 'nmap',
                status: 'Allowed',
                target: 'app.lab.example',
                exitCode: 0,
                durationMs: 42,
                imageDigest: null,
                redactedArgs: '-sV app.lab.example',
                redactedOutputExcerpt: '80/tcp open http',
                startedAtUtc: '2026-12-13T10:00:00Z'
              }
            ],
            total: 1,
            page: 1,
            pageSize: 25
          })
        );
      }

      if (path === '/api/governance/llm/recording/summary') {
        return Promise.resolve(
          jsonResponse(200, {
            modelCalls: 12,
            failedCalls: 1,
            totalTokens: 3456,
            activeWorkers: 2,
            generatedAtUtc: '2026-12-13T10:00:00Z'
          })
        );
      }

      if (path.startsWith('/api/governance/llm/recording?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                id: 'call-1',
                engagementId: ENGAGEMENT_ID,
                engagementName: 'Alpha',
                workerId: 'worker-1',
                intentId: null,
                outcome: 'Allowed',
                excerpt: 'model reply excerpt',
                truncated: true,
                provenance: 'gateway',
                createdAtUtc: '2026-12-13T10:00:00Z'
              }
            ],
            total: 1,
            page: 1,
            pageSize: 20
          })
        );
      }

      if (path.startsWith('/api/governance/assets?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                id: 'asset-parent',
                engagementId: ENGAGEMENT_ID,
                engagementName: 'Alpha',
                type: 'Company',
                value: 'lab.example',
                source: 'import',
                provenance: null,
                parentAssetId: null,
                edgeCount: 1,
                discoveredAtUtc: '2026-12-13T09:00:00Z'
              },
              {
                id: 'asset-child',
                engagementId: ENGAGEMENT_ID,
                engagementName: 'Alpha',
                type: 'Host',
                value: 'app.lab.example',
                source: 'import',
                provenance: null,
                parentAssetId: 'asset-parent',
                edgeCount: 0,
                discoveredAtUtc: '2026-12-13T09:01:00Z'
              }
            ],
            total: 2,
            page: 1,
            pageSize: 50,
            parsedFilter: 'type:host'
          })
        );
      }

      if (path.startsWith('/api/governance/engagements?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                id: ENGAGEMENT_ID,
                name: 'Alpha assessment',
                state: 'Running',
                createdAtUtc: '2026-12-13T09:00:00Z',
                updatedAtUtc: '2026-12-13T10:00:00Z',
                description: null,
                goal: null,
                categoryId: null,
                categoryName: null,
                categoryColorHex: null,
                isStarred: false,
                completedGoals: 0,
                totalGoals: 0,
                criticalCount: 0,
                highCount: 0,
                mediumCount: 0,
                lowCount: 0,
                isArchived: false
              }
            ],
            page: 1,
            pageSize: 100,
            total: 1
          })
        );
      }

      if (path === `/api/engagements/${ENGAGEMENT_ID}/workspace/files`) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              name: 'reports',
              relativePath: 'reports',
              isDirectory: true,
              sizeBytes: 0,
              modifiedAtUtc: '2026-12-13T09:00:00Z'
            },
            {
              name: 'notes.txt',
              relativePath: 'notes.txt',
              isDirectory: false,
              sizeBytes: 128,
              modifiedAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (
        path ===
        `/api/engagements/${ENGAGEMENT_ID}/workspace/files?path=reports`
      ) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              name: 'hidden.txt',
              relativePath: 'reports/hidden.txt',
              isDirectory: false,
              sizeBytes: 99,
              modifiedAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (
        path ===
        `/api/engagements/${ENGAGEMENT_ID}/workspace/preview?path=notes.txt`
      ) {
        return Promise.resolve(
          jsonResponse(200, {
            relativePath: 'notes.txt',
            content: '<script>alert(1)</script> plain notes',
            sizeBytes: 128,
            truncated: false,
            isBinary: false,
            redacted: true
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
});

describe('ToolExecutionPage', () => {
  it('renders runs and opens the redacted detail drawer', async () => {
    installFetchMock();
    renderPage(<ToolExecutionPage />);

    expect(await screen.findByText('nmap')).toBeInTheDocument();
    expect(screen.getByText('app.lab.example')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'View' }));

    expect(
      await screen.findByText('Redacted output excerpt')
    ).toBeInTheDocument();
    expect(screen.getByText('80/tcp open http')).toBeInTheDocument();
    expect(
      screen.getByText(/cannot execute commands/)
    ).toBeInTheDocument();
  });
});

describe('LlmRecordingPage', () => {
  it('renders summary statistics and redacted calls', async () => {
    installFetchMock();
    renderPage(<LlmRecordingPage />);

    expect(await screen.findByText('Model calls')).toBeInTheDocument();
    expect(screen.getByText('3,456')).toBeInTheDocument();
    expect(screen.getByText('model reply excerpt')).toBeInTheDocument();
    expect(screen.getByText('truncated')).toBeInTheDocument();
  });
});

describe('AssetsPage', () => {
  it('renders the hierarchy and switches to the table view', async () => {
    installFetchMock();
    renderPage(<AssetsPage />);

    expect(await screen.findByText('lab.example')).toBeInTheDocument();
    expect(screen.getByText('app.lab.example')).toBeInTheDocument();
    expect(screen.getByText(/Parsed filter:/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole('tab', { name: 'Table' }));

    await waitFor(() =>
      expect(screen.getByText('Discovered (UTC)')).toBeInTheDocument()
    );
  });
});

describe('WorkspacePage', () => {
  it('traverses directories and renders previews as escaped text', async () => {
    installFetchMock();
    const view = renderPage(<WorkspacePage />);

    const select = view.container.querySelector('#workspace-engagement');
    expect(select).not.toBeNull();
    fireEvent.mouseDown(select as Element);
    fireEvent.click(await screen.findByText('Alpha assessment'));

    expect(await screen.findByText('notes.txt')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /reports/ }));

    expect(await screen.findByText('hidden.txt')).toBeInTheDocument();
    expect(
      calls.some((call) => call.url.includes('/workspace/files?path=reports'))
    ).toBe(true);

    // Return to the root listing via the breadcrumb, then preview notes.txt.
    fireEvent.click(screen.getByRole('button', { name: '(root)' }));
    expect(await screen.findByText('notes.txt')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /notes\.txt/ }));
    expect(
      await screen.findByText('<script>alert(1)</script> plain notes')
    ).toBeInTheDocument();
    expect(view.container.querySelector('script')).toBeNull();
  });

  it('renders a previewed script payload as text, never markup', async () => {
    installFetchMock();
    const view = renderPage(<WorkspacePage />);

    const select = view.container.querySelector('#workspace-engagement');
    fireEvent.mouseDown(select as Element);
    fireEvent.click(await screen.findByText('Alpha assessment'));
    expect(await screen.findByText('notes.txt')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /notes\.txt/ }));

    expect(
      await screen.findByText('<script>alert(1)</script> plain notes')
    ).toBeInTheDocument();
    expect(view.container.querySelector('script')).toBeNull();
    expect(screen.getByText('redacted')).toBeInTheDocument();
  });
});
