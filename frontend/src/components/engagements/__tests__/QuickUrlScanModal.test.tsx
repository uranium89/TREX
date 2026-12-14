import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { afterEach, describe, expect, it, vi } from 'vitest';

import QuickUrlScanModal from '../QuickUrlScanModal';

function jsonResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' }
  });
}

const SETUP_RESPONSE = {
  engagement: {
    id: 'eng-1',
    name: 'Web assessment: thaotinvu.com:80',
    state: 'Draft',
    createdAtUtc: '2026-12-14T08:00:00Z',
    updatedAtUtc: '2026-12-14T08:00:00Z',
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
    isArchived: false,
    targetUrl: 'http://thaotinvu.com/'
  },
  draftRoe: {},
  actionPolicy: {},
  normalizedTargetUrl: 'http://thaotinvu.com/',
  targetHost: 'thaotinvu.com',
  targetPort: 80,
  nextRequiredAction: 'Reviewer approval required.'
};

let calls: { url: string; method: string; body?: unknown }[] = [];

function installFetchMock(): void {
  calls = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((url: unknown, init?: RequestInit) => {
      const path = String(url);
      const method = init?.method ?? 'GET';
      const body =
        typeof init?.body === 'string'
          ? (JSON.parse(init.body) as unknown)
          : undefined;
      calls.push({ url: path, method, body });
      if (path === '/api/governance/engagements/from-url' && method === 'POST') {
        return Promise.resolve(jsonResponse(201, SETUP_RESPONSE));
      }

      return Promise.resolve(jsonResponse(404, { title: 'not found' }));
    })
  );
}

function renderModal() {
  const onClose = vi.fn();
  const onCreated = vi.fn();
  const view = render(
    <AntdApp>
      <QuickUrlScanModal open onClose={onClose} onCreated={onCreated} />
    </AntdApp>
  );
  return { ...view, onClose, onCreated };
}

function fill(id: string, value: string): void {
  const element = document.querySelector(`#${id}`);
  expect(element).not.toBeNull();
  fireEvent.change(element as Element, { target: { value } });
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('QuickUrlScanModal', () => {
  it('previews parsed host, port, and protocol', async () => {
    installFetchMock();
    renderModal();

    fill('quick-url-target', 'http://thaotinvu.com/');

    await waitFor(() =>
      expect(screen.getByText('Host: thaotinvu.com')).toBeInTheDocument()
    );
    expect(screen.getByText('Port: 80')).toBeInTheDocument();
    expect(screen.getByText('Protocol: http')).toBeInTheDocument();
  });

  it('rejects a non-http url before calling the API', async () => {
    installFetchMock();
    renderModal();

    const target = document.querySelector('#quick-url-target') as Element;
    fireEvent.change(target, { target: { value: 'ftp://example.com/' } });
    fireEvent.click(screen.getByRole('button', { name: /create draft assessment/i }));

    await waitFor(() =>
      expect(
        screen.getByText(/enter an absolute http\(s\) url without credentials/i)
      ).toBeInTheDocument()
    );
    expect(calls).toHaveLength(0);
  });

  it('posts the attested draft payload and navigates on success', async () => {
    installFetchMock();
    const { onClose, onCreated } = renderModal();

    fill('quick-url-target', 'http://thaotinvu.com/');
    fill('quick-url-authorizing-party', 'Example Customer Security');
    fill('quick-url-valid-from', '2026-12-14T07:00');
    fill('quick-url-valid-until', '2026-12-14T10:00');
    fill('quick-url-document-hash', 'a'.repeat(64));
    fill('quick-url-signature', 'signature-id=test');

    fireEvent.click(screen.getByRole('button', { name: /create draft assessment/i }));

    await waitFor(() => expect(onCreated).toHaveBeenCalledWith('eng-1'));
    const call = calls.find(
      (item) => item.url === '/api/governance/engagements/from-url'
    );
    expect(call).toBeDefined();
    expect(call?.body).toMatchObject({
      targetUrl: 'http://thaotinvu.com/',
      authorizingParty: 'Example Customer Security',
      documentHash: 'a'.repeat(64),
      signatureMetadata: 'signature-id=test',
      timeZoneId: 'UTC',
      profile: 'StandardWebAssessment',
      includeSubdomains: false
    });
    expect(onClose).toHaveBeenCalled();
  });
});
