import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { afterEach, describe, expect, it, vi } from 'vitest';

import ExplorationGraphTab from '../ExplorationGraphTab';

const ID = '11111111-1111-1111-1111-111111111111';
const NODE_1 = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const NODE_2 = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const ASSET_1 = 'cccccccc-cccc-cccc-cccc-cccccccccccc';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

function installFetchMock(): void {
  vi.stubGlobal(
    'fetch',
    vi.fn((url: unknown) => {
      const path = String(url);
      if (path === `/api/governance/engagements/${ID}/graph`) {
        return Promise.resolve(
          jsonResponse(200, {
            assets: [
              {
                id: ASSET_1,
                type: 'Host',
                value: 'app.lab.example',
                source: 'import',
                provenance: 'asset-sync',
                discoveredAtUtc: '2026-12-13T09:00:00Z'
              }
            ],
            assetEdges: [],
            nodes: [
              {
                id: NODE_1,
                type: 'Goal',
                key: 'goal-1',
                label: 'Assess app',
                coverage: 'Explored',
                provenance: 'planner',
                createdAtUtc: '2026-12-13T09:00:00Z',
                updatedAtUtc: '2026-12-13T09:05:00Z'
              },
              {
                id: NODE_2,
                type: 'Fact',
                key: 'fact-1',
                label: 'Login page found',
                coverage: 'InProgress',
                provenance: null,
                createdAtUtc: '2026-12-13T09:01:00Z',
                updatedAtUtc: '2026-12-13T09:06:00Z'
              }
            ],
            nodeEdges: [
              {
                id: 'edge-1',
                fromNodeId: NODE_1,
                toNodeId: NODE_2,
                edgeType: 'Supports',
                provenance: null
              }
            ],
            anchors: [
              {
                id: 'anchor-1',
                nodeId: NODE_1,
                assetId: ASSET_1,
                evidenceReference: null,
                provenance: 'pinned'
              }
            ]
          })
        );
      }

      if (path === `/api/governance/engagements/${ID}/intents`) {
        return Promise.resolve(
          jsonResponse(200, [
            {
              id: 'intent-1',
              planId: 'plan-1',
              kind: 'Probe',
              goal: 'Probe login',
              targetHost: 'app.lab.example',
              targetPort: 443,
              actionName: 'http.get',
              actionClass: 'Passive',
              status: 'Completed',
              policyOutcome: 'Allowed',
              attempts: 1,
              claimedBy: 'worker-1',
              claimedAtUtc: '2026-12-13T09:02:00Z',
              createdAtUtc: '2026-12-13T09:01:00Z'
            }
          ])
        );
      }

      if (path.startsWith(`/api/governance/engagements/${ID}/traces`)) {
        return Promise.resolve(
          jsonResponse(200, {
            items: [
              {
                id: 'trace-1',
                intentId: 'intent-1',
                workerId: 'worker-1',
                toolName: 'http.get',
                source: 'Tool',
                outcome: 'Allowed',
                excerpt: '200 OK',
                truncated: false,
                provenance: 'trace-store',
                createdAtUtc: '2026-12-13T09:02:00Z',
                expiresAtUtc: '2026-12-14T09:02:00Z'
              }
            ],
            hasMore: false,
            nextCursor: null,
            note: ''
          })
        );
      }

      if (path === `/api/governance/engagements/${ID}/sessions`) {
        return Promise.resolve(
          jsonResponse(200, {
            engagementId: ID,
            workers: [
              {
                workerId: 'worker-1',
                eventCount: 3,
                lastSeenUtc: '2026-12-13T09:03:00Z'
              }
            ],
            mainAgent: [],
            planner: [],
            systemEvents: [],
            workerEvents: [],
            generatedAtUtc: '2026-12-13T09:03:00Z'
          })
        );
      }

      return Promise.resolve(jsonResponse(404, { title: 'Not found.' }));
    })
  );
}

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('ExplorationGraphTab', () => {
  it('renders the SVG graph, zooms, fits, and opens the node drawer', async () => {
    installFetchMock();
    const view = render(
      <AntdApp>
        <ExplorationGraphTab engagementId={ID} />
      </AntdApp>
    );

    expect(await screen.findByText('Assess app')).toBeInTheDocument();
    const canvas = view.container.querySelector('[data-graph-canvas]');
    expect(canvas).not.toBeNull();

    const transformGroup = view.container.querySelector('[data-graph-transform]');
    expect(transformGroup?.getAttribute('transform')).toContain('scale(1)');

    fireEvent.click(screen.getByRole('button', { name: 'Zoom in' }));
    await waitFor(() =>
      expect(
        view.container
          .querySelector('[data-graph-transform]')
          ?.getAttribute('transform')
      ).toContain('scale(1.25)')
    );

    fireEvent.click(screen.getByRole('button', { name: 'Fit' }));
    await waitFor(() =>
      expect(
        view.container
          .querySelector('[data-graph-transform]')
          ?.getAttribute('transform')
      ).toContain('scale(1)')
    );

    fireEvent.click(screen.getByRole('button', { name: /Goal: Assess app/ }));

    expect(await screen.findByText('planner')).toBeInTheDocument();
    expect(screen.getByText(/app\.lab\.example/)).toBeInTheDocument();
  });

  it('switches to the accessible table view', async () => {
    installFetchMock();
    const view = render(
      <AntdApp>
        <ExplorationGraphTab engagementId={ID} />
      </AntdApp>
    );

    expect(await screen.findByText('Assess app')).toBeInTheDocument();
    fireEvent.click(
      screen.getByRole('button', { name: 'Accessible table view' })
    );

    await waitFor(() =>
      expect(view.container.querySelector('[data-graph-canvas]')).toBeNull()
    );
    expect(screen.getByText('Login page found')).toBeInTheDocument();
    expect(screen.getByText(/Supports/)).toBeInTheDocument();
  });
});
