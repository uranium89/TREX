import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AuthProvider } from '../../auth/AuthContext';
import EngagementsPage from '../EngagementsPage';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

const ALPHA_ID = '11111111-1111-1111-1111-111111111111';
const BETA_ID = '22222222-2222-2222-2222-222222222222';

function rowFixture(overrides: Record<string, unknown>) {
  return {
    id: ALPHA_ID,
    name: 'Alpha task',
    state: 'Running',
    createdAtUtc: '2026-12-13T09:00:00Z',
    updatedAtUtc: '2026-12-13T10:00:00Z',
    description: 'First task',
    goal: 'Assess alpha',
    categoryId: null,
    categoryName: null,
    categoryColorHex: null,
    isStarred: false,
    completedGoals: 1,
    totalGoals: 4,
    criticalCount: 1,
    highCount: 2,
    mediumCount: 0,
    lowCount: 3,
    isArchived: false,
    ...overrides
  };
}

let calls: { url: string; method: string; body?: unknown }[] = [];
let starred = false;

function installFetchMock(): void {
  calls = [];
  starred = false;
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

      if (path.startsWith('/api/governance/engagements?')) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              rowFixture({ isStarred: starred }),
              rowFixture({
                id: BETA_ID,
                name: 'Beta task',
                state: 'Completed',
                isStarred: false
              })
            ],
            page: 1,
            pageSize: 20,
            total: 2
          })
        );
      }

      if (path === '/api/governance/categories') {
        return Promise.resolve(
          jsonResponse(200, [
            { id: 'cat-1', name: 'Client A', colorHex: '#2563eb' }
          ])
        );
      }

      if (path === '/api/governance/templates') {
        return Promise.resolve(jsonResponse(200, []));
      }

      if (path === `/api/governance/engagements/${ALPHA_ID}/star`) {
        starred = !starred;
        return Promise.resolve(jsonResponse(200, rowFixture({ isStarred: starred })));
      }

      if (path === '/api/governance/engagements/workspace') {
        return Promise.resolve(
          jsonResponse(200, rowFixture({ id: 'new-1', name: (body as { name: string }).name, state: 'Draft' }))
        );
      }

      if (path.endsWith('/archive')) {
        return Promise.resolve(jsonResponse(200, { id: 'arch-1' }));
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

function renderEngagements() {
  return render(
    <AntdApp>
      <MemoryRouter initialEntries={['/engagements']}>
        <AuthProvider>
          <Routes>
            <Route path="/engagements" element={<EngagementsPage />} />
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
});

describe('EngagementsPage', () => {
  it('renders workspace rows with statuses', async () => {
    installFetchMock();
    renderEngagements();

    expect(await screen.findByText('Alpha task')).toBeInTheDocument();
    expect(screen.getByText('Beta task')).toBeInTheDocument();
    expect(screen.getByText('Running')).toBeInTheDocument();
    expect(screen.getByText('Completed')).toBeInTheDocument();
  });

  it('toggles the star through the API', async () => {
    installFetchMock();
    renderEngagements();

    const starButton = await screen.findByRole('button', {
      name: 'Star Alpha task'
    });
    fireEvent.click(starButton);

    expect(
      await screen.findByRole('button', { name: 'Unstar Alpha task' })
    ).toBeInTheDocument();
    expect(
      calls.some((call) => call.url === `/api/governance/engagements/${ALPHA_ID}/star`)
    ).toBe(true);
  });

  it('sends the search text as the q filter parameter', async () => {
    installFetchMock();
    renderEngagements();
    expect(await screen.findByText('Alpha task')).toBeInTheDocument();

    const search = screen.getByPlaceholderText('Name, goal, description, or ID');
    fireEvent.change(search, { target: { value: 'alpha' } });
    fireEvent.keyDown(search, { key: 'Enter', code: 'Enter' });

    await waitFor(() =>
      expect(
        calls.some((call) => call.url.includes('q=alpha'))
      ).toBe(true)
    );
  });

  it('creates a draft task from the drawer and navigates to it', async () => {
    installFetchMock();
    renderEngagements();
    expect(await screen.findByText('Alpha task')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'New task' }));
    const nameInput = await screen.findByLabelText('Name');
    fireEvent.change(nameInput, { target: { value: 'Fresh task' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create draft' }));

    expect(await screen.findByText('DetailHome')).toBeInTheDocument();
    const createCall = calls.find(
      (call) => call.url === '/api/governance/engagements/workspace'
    );
    expect(createCall?.body).toMatchObject({ name: 'Fresh task' });
  });

  it('gates archiving behind confirmation', async () => {
    installFetchMock();
    renderEngagements();
    expect(await screen.findByText('Beta task')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Archive' }));
    expect(await screen.findByText(/Archive 'Beta task'\?/)).toBeInTheDocument();
    expect(calls.some((call) => call.url.endsWith('/archive'))).toBe(false);

    const confirmButtons = screen.getAllByRole('button', { name: 'Archive task' });
    fireEvent.click(confirmButtons[confirmButtons.length - 1] as HTMLElement);

    await waitFor(() =>
      expect(calls.some((call) => call.url.endsWith('/archive'))).toBe(true)
    );
  });
});
