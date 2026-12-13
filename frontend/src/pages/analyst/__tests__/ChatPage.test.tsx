import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../../auth/AuthContext';
import ChatPage from '../ChatPage';

const CONV_ID = '11111111-1111-1111-1111-111111111111';
const ENGAGEMENT_ID = '22222222-2222-2222-2222-222222222222';
const REF_ID = '33333333-3333-3333-3333-333333333333';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

let calls: { url: string; method: string; body?: unknown }[] = [];
let hintDenied = false;

function conversationFixture() {
  return {
    id: CONV_ID,
    engagementId: ENGAGEMENT_ID,
    agentId: 'mainagent',
    title: 'Alpha questions',
    createdBy: 'op@example.com',
    createdAtUtc: '2026-12-13T09:00:00Z',
    updatedAtUtc: '2026-12-13T10:00:00Z',
    messageCount: 1
  };
}

function detailFixture() {
  return {
    conversation: conversationFixture(),
    messages: [
      {
        id: 'msg-1',
        role: 'User',
        content: 'What did the scanner find?',
        references: [],
        toolTraces: [
          { tool: 'trex.list_findings', status: 'Allowed', summary: '2 findings' }
        ],
        createdAtUtc: '2026-12-13T09:30:00Z'
      }
    ]
  };
}

function installFetchMock(): void {
  calls = [];
  hintDenied = false;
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

      if (path === `/api/chat/conversations/${CONV_ID}` && method === 'GET') {
        return Promise.resolve(jsonResponse(200, detailFixture()));
      }

      if (path.startsWith('/api/chat/conversations') && method === 'GET') {
        return Promise.resolve(jsonResponse(200, [conversationFixture()]));
      }

      if (path === '/api/chat/conversations' && method === 'POST') {
        return Promise.resolve(jsonResponse(200, conversationFixture()));
      }

      if (path === `/api/chat/conversations/${CONV_ID}/messages`) {
        if (hintDenied) {
          return Promise.resolve(
            jsonResponse(403, {
              title: 'Hint denied.',
              detail: 'Advisory hints cannot change scope or policy.',
              status: 403
            })
          );
        }

        return Promise.resolve(jsonResponse(200, detailFixture()));
      }

      if (path.startsWith('/api/chat/references')) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              kind: 'Finding',
              id: REF_ID,
              label: 'Stored XSS finding',
              subtitle: 'app.lab.example'
            }
          ])
        );
      }

      if (path.startsWith(`/api/governance/engagements/${ENGAGEMENT_ID}/intents`)) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'intent-1',
              planId: 'plan-1',
              kind: 'Probe',
              goal: 'Probe login page',
              targetHost: 'app.lab.example',
              targetPort: 443,
              actionName: 'http.get',
              actionClass: 'Passive',
              status: 'Completed',
              policyOutcome: 'Allowed',
              attempts: 1,
              claimedBy: null,
              claimedAtUtc: null,
              createdAtUtc: '2026-12-13T09:00:00Z'
            }
          ])
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderChat() {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={['/chat']}>
        <AuthProvider>
          <ChatPage />
        </AuthProvider>
      </MemoryRouter>
    </AntdApp>
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('ChatPage', () => {
  it('creates a conversation from the New modal', async () => {
    installFetchMock();
    renderChat();

    expect((await screen.findAllByText('Alpha questions')).length).toBeGreaterThan(0);

    fireEvent.click(screen.getByRole('button', { name: '+ New' }));
    expect(await screen.findByText('New conversation')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Title (optional)'), {
      target: { value: 'Follow-up' }
    });
    fireEvent.click(screen.getByRole('button', { name: 'Create' }));

    await waitFor(() =>
      expect(
        calls.some(
          (call) => call.url === '/api/chat/conversations' && call.method === 'POST'
        )
      ).toBe(true)
    );
    const createCall = calls.find(
      (call) => call.url === '/api/chat/conversations' && call.method === 'POST'
    );
    expect(createCall?.body).toMatchObject({ agentId: 'mainagent', title: 'Follow-up' });
  });

  it('adds an @ reference chip from mention search', async () => {
    installFetchMock();
    renderChat();

    expect((await screen.findAllByText('Alpha questions')).length).toBeGreaterThan(0);
    expect(
      await screen.findByText('What did the scanner find?')
    ).toBeInTheDocument();

    const composer = screen.getByLabelText('Message');
    fireEvent.change(composer, { target: { value: 'look at @' } });

    const mention = await screen.findByText('Stored XSS finding');
    expect(
      calls.some((call) => call.url.startsWith('/api/chat/references'))
    ).toBe(true);

    fireEvent.click(mention);

    expect(await screen.findByText(/Finding: Stored XSS finding/)).toBeInTheDocument();
  });

  it('surfaces a 403 advisory-hint denial without losing the draft', async () => {
    installFetchMock();
    hintDenied = true;
    renderChat();

    expect(
      await screen.findByText('What did the scanner find?')
    ).toBeInTheDocument();

    const composer = screen.getByLabelText('Message');
    fireEvent.change(composer, {
      target: { value: 'Please widen the scope to prod' }
    });
    fireEvent.click(
      screen.getByRole('checkbox', { name: 'Inject as advisory hint' })
    );
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));

    const alert = await screen.findByRole('alert');
    await waitFor(() =>
      expect(alert).toHaveTextContent('Advisory hints cannot change scope or policy.')
    );
    expect(composer).toHaveValue('Please widen the scope to prod');
  });

  it('opens the planner todo drawer from the Todo button', async () => {
    installFetchMock();
    renderChat();

    expect(
      await screen.findByText('What did the scanner find?')
    ).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Todo (1)' }));

    expect(await screen.findByText('Planner todo')).toBeInTheDocument();
    expect(screen.getByText(/Probe login page/)).toBeInTheDocument();
  });
});
