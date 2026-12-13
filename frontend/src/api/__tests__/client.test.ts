import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  ApiError,
  apiDownloadBlob,
  apiGet,
  apiSend
} from '../client';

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

describe('api client credentials', () => {
  it('always sends credentials include and no actor headers', async () => {
    const calls: { url: unknown; init?: RequestInit }[] = [];
    const fetchMock = vi.fn((url: unknown, init?: RequestInit) => {
      calls.push({ url, init });
      return Promise.resolve(jsonResponse(200, { ok: true }));
    });
    vi.stubGlobal('fetch', fetchMock);

    await apiGet('/auth/config');
    await apiGet('/api/governance/dashboard');
    await apiSend('POST', '/api/example', { name: 'x' });

    expect(calls.map((call) => call.url)).toEqual([
      '/auth/config',
      '/api/governance/dashboard',
      '/api/example'
    ]);
    for (const call of calls) {
      const init = call.init;
      expect(init?.credentials).toBe('include');
      const headers = (init?.headers ?? {}) as Record<string, string>;
      expect(headers['X-Actor-Id']).toBeUndefined();
      expect(headers['X-Tenant-Id']).toBeUndefined();
    }
  });
});

describe('api client ProblemDetails mapping', () => {
  it.each([400, 401, 403, 409, 503])(
    'maps %s ProblemDetails detail to ApiError.message',
    async (status) => {
      vi.stubGlobal(
        'fetch',
        vi.fn().mockResolvedValue(
          jsonResponse(status, {
            title: `Title ${status}`,
            detail: `Detail ${status}`,
            status
          })
        )
      );

      const error = await apiGet('/api/example').catch((caught: unknown) => caught);

      expect(error).toBeInstanceOf(ApiError);
      const apiError = error as ApiError;
      expect(apiError.status).toBe(status);
      expect(apiError.title).toBe(`Title ${status}`);
      expect(apiError.detail).toBe(`Detail ${status}`);
      expect(apiError.message).toBe(`Detail ${status}`);
    }
  );

  it('falls back to ProblemDetails title when detail is absent', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(jsonResponse(401, { title: 'Sign in required.' }))
    );

    const error = await apiGet('/auth/me').catch((caught: unknown) => caught);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).message).toBe('Sign in required.');
  });
});

describe('apiDownloadBlob', () => {
  it('extracts the filename from Content-Disposition and stores nothing', async () => {
    const setItem = vi.spyOn(Storage.prototype, 'setItem');
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(
        new Response(new Blob(['report'], { type: 'text/markdown' }), {
          status: 200,
          headers: {
            'Content-Type': 'text/markdown',
            'Content-Disposition': 'attachment; filename="trex-report.md"'
          }
        })
      )
    );

    const download = await apiDownloadBlob(
      '/api/governance/engagements/1/reports/download?format=markdown',
      'fallback.md'
    );

    expect(download.fileName).toBe('trex-report.md');
    expect(download.blob.size).toBeGreaterThan(0);
    expect(setItem).not.toHaveBeenCalled();
  });

  it('uses the fallback filename when no disposition header is present', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(new Response('x', { status: 200 }))
    );

    const download = await apiDownloadBlob('/api/export/findings/1?format=json', 'fb.json');

    expect(download.fileName).toBe('fb.json');
  });
});
