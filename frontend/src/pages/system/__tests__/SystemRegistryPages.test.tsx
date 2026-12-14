import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import SystemAgentsPage from '../SystemAgentsPage';
import SystemAssetInterceptionPage from '../SystemAssetInterceptionPage';
import SystemInterceptionRulesPage from '../SystemInterceptionRulesPage';
import SystemLlmPage from '../SystemLlmPage';
import SystemMcpPage from '../SystemMcpPage';
import SystemNotificationsPage from '../SystemNotificationsPage';
import SystemSkillsPage from '../SystemSkillsPage';
import SystemToolsPage from '../SystemToolsPage';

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

      if (path === '/api/system/agents') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'agent-1',
              key: 'mainagent',
              displayName: 'Main Agent',
              description: 'Coordinates work',
              isBuiltIn: true,
              systemPrompt: 'prompt',
              modelProfileId: null,
              boundMcpIds: [],
              boundSkillIds: [],
              boundToolIds: [],
              updatedAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (path === '/api/system/skills') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'skill-1',
              name: 'Web recon',
              description: 'Recon playbook',
              contentMarkdown: '# Recon',
              enabled: true,
              updatedAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (path === '/api/system/mcp') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'mcp-1',
              name: 'Scanner MCP',
              endpoint: 'https://mcp.example.com/rpc',
              version: 2,
              isEnabled: true,
              approvedBy: 'admin@example.com',
              approvedAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      if (path === '/api/system/mcp/mcp-1/probe') {
        return Promise.resolve(
          jsonResponse(200, [{ name: 'http.get', description: 'fetch' }])
        );
      }

      if (path === '/api/system/tools') {
        return Promise.resolve(
          jsonResponse(200, {
            builtIn: [
              { name: 'http', reference: 'builtin.http', purpose: 'HTTP fetch' }
            ],
            custom: []
          })
        );
      }

      if (path === '/api/system/llm/profiles') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'prof-1',
              name: 'Primary',
              providerKind: 'OpenAi',
              modelId: 'gpt-test',
              baseUrl: null,
              keySuffix: 'wxyz',
              requestsPerMinute: 60,
              requestsPerSecond: 1,
              priority: 100,
              thinkingMode: 'auto',
              isActiveDefault: true,
              circuitOpen: false,
              circuitTrippedUntilUtc: null,
              failureCount: 0
            },
            {
              id: 'prof-pi',
              name: 'Pi Harness',
              providerKind: 'Pi',
              modelId: 'auto',
              baseUrl: null,
              keySuffix: 'pi-oauth',
              requestsPerMinute: 60,
              requestsPerSecond: 1,
              priority: 5,
              thinkingMode: 'auto',
              isActiveDefault: false,
              circuitOpen: false,
              circuitTrippedUntilUtc: null,
              failureCount: 0
            }
          ])
        );
      }

      if (path === '/api/system/llm/pi/status') {
        return Promise.resolve(
          jsonResponse(200, {
            configured: true,
            reachable: true,
            piVersion: '1.10.0',
            authenticatedProviders: ['openai'],
            availableModels: [
              {
                provider: 'openai',
                modelId: 'gpt-x',
                displayName: 'GPT X',
                authenticated: true
              }
            ],
            diagnostic: null
          })
        );
      }

      if (path === '/api/system/llm/retry-policy') {
        return Promise.resolve(
          jsonResponse(200, {
            maxRetries: 2,
            baseDelayMs: 100,
            maxDelayMs: 1000,
            circuitBreakSeconds: 30,
            poolFailoverEnabled: true
          })
        );
      }

      if (path === '/api/system/notifications/channels') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              kind: 'Webhook',
              id: 'chan-1',
              name: 'Ops hook',
              target: 'https://hooks.example.com/ops',
              enabled: true,
              secretReference: 'vault://hooks/ops'
            }
          ])
        );
      }

      if (path.startsWith('/api/system/notifications/Webhook/chan-1/test')) {
        return Promise.resolve(
          jsonResponse(200, { status: 'Delivered', detail: '200 OK' })
        );
      }

      if (path === '/api/governance/interception-rules' && method === 'GET') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'rule-1',
              engagementId: null,
              name: 'Block git push',
              matcherKind: 'ArgvPrefix',
              pattern: '["git", "push"]',
              action: 'Deny',
              reason: 'No pushes',
              priority: 10,
              enabled: true
            }
          ])
        );
      }

      if (path === '/api/governance/interception-rules/test') {
        return Promise.resolve(
          jsonResponse(200, {
            matched: true,
            reason: 'Rule Block git push matched.',
            autoAllowDenied: true
          })
        );
      }

      if (path === '/api/governance/asset-interception') {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'gate-1',
              pattern: 'admin.lab.example',
              patternKind: 'Host',
              gateMode: 'Deny',
              notes: 'Never scan admin host'
            }
          ])
        );
      }

      return Promise.resolve(jsonResponse(200, {}));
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

describe('registry pages', () => {
  it('SystemAgentsPage hides Delete for built-in agents', async () => {
    installFetchMock();
    renderPage(<SystemAgentsPage />);

    expect(await screen.findByText('Main Agent')).toBeInTheDocument();
    expect(screen.getByText('Built-in')).toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Delete' })
    ).not.toBeInTheDocument();
  });

  it('SystemSkillsPage creates a skill from the editor', async () => {
    installFetchMock();
    renderPage(<SystemSkillsPage />);

    expect(await screen.findByText('Web recon')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Name'), {
      target: { value: 'API tests' }
    });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() =>
      expect(
        calls.some(
          (call) => call.url === '/api/system/skills' && call.method === 'POST'
        )
      ).toBe(true)
    );
  });

  it('SystemMcpPage probes a server and lists its tools', async () => {
    installFetchMock();
    renderPage(<SystemMcpPage />);

    expect(await screen.findByText('Scanner MCP')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Test' }));

    expect(await screen.findByText('http.get')).toBeInTheDocument();
    expect(
      calls.some((call) => call.url === '/api/system/mcp/mcp-1/probe')
    ).toBe(true);
  });

  it('SystemToolsPage renders built-in tools and the register form', async () => {
    installFetchMock();
    renderPage(<SystemToolsPage />);

    expect(await screen.findByText('builtin.http')).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Register tool' })
    ).toBeInTheDocument();
  });

  it('SystemLlmPage never echoes stored keys, only the suffix', async () => {
    installFetchMock();
    renderPage(<SystemLlmPage />);

    expect(await screen.findByText('Primary')).toBeInTheDocument();
    expect(screen.getByText(/gpt-test · \.\.\.wxyz/)).toBeInTheDocument();
    expect(screen.getByText('Active')).toBeInTheDocument();
  });

  it('SystemLlmPage renders Pi harness status and Pi profile cards', async () => {
    installFetchMock();
    renderPage(<SystemLlmPage />);

    expect(await screen.findByText('Pi Harness Status')).toBeInTheDocument();
    expect(screen.getByText('Connected')).toBeInTheDocument();
    expect(screen.getByText('Pi 1.10.0')).toBeInTheDocument();
    expect(screen.getByText('openai')).toBeInTheDocument();
    expect(screen.getByText(/Pi Harness \(OAuth\/Local\)/)).toBeInTheDocument();
  });

  it('SystemLlmPage creates a Pi profile without an API key', async () => {
    installFetchMock();
    renderPage(<SystemLlmPage />);

    fireEvent.click(
      await screen.findByRole('button', { name: 'Use Pi Harness (No API Key)' })
    );

    expect(
      await screen.findByText(/Authenticated via Pi harness/)
    ).toBeInTheDocument();
    expect(screen.queryByLabelText('API key')).not.toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Name'), {
      target: { value: 'pi-profile' }
    });
    fireEvent.click(screen.getByRole('button', { name: 'Create' }));

    await waitFor(() =>
      expect(
        calls.some(
          (call) =>
            call.url === '/api/system/llm/profiles' && call.method === 'POST'
        )
      ).toBe(true)
    );
    const create = calls.find(
      (call) => call.url === '/api/system/llm/profiles' && call.method === 'POST'
    );
    expect(create?.body).toMatchObject({
      providerKind: 'Pi',
      apiKey: null,
      modelId: 'auto'
    });
  });

  it('SystemNotificationsPage validates a channel', async () => {
    installFetchMock();
    renderPage(<SystemNotificationsPage />);

    expect(await screen.findByText('Ops hook')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Validate' }));

    await waitFor(() =>
      expect(
        calls.some((call) =>
          call.url.startsWith('/api/system/notifications/Webhook/chan-1/test')
        )
      ).toBe(true)
    );
  });

  it('SystemInterceptionRulesPage evaluates the safe tester', async () => {
    installFetchMock();
    renderPage(<SystemInterceptionRulesPage />);

    expect(await screen.findByText('Block git push')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Evaluate' }));

    expect(
      await screen.findByText(/Matched — Rule Block git push matched/)
    ).toBeInTheDocument();
  });

  it('SystemAssetInterceptionPage renders gate rules and posture', async () => {
    installFetchMock();
    renderPage(<SystemAssetInterceptionPage />);

    expect(await screen.findByText('admin.lab.example')).toBeInTheDocument();
    expect(screen.getByText('Target-gate posture')).toBeInTheDocument();
    expect(screen.getByText(/never scanned automatically/)).toBeInTheDocument();
  });
});
