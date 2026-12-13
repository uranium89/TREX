import type { ProblemDetails } from './types';

/**
 * Error raised for non-success API responses. Carries the HTTP status plus the
 * RFC 7807 `title`/`detail` when the API provides them. Never carries secrets.
 */
export class ApiError extends Error {
  readonly status: number;
  readonly title?: string;
  readonly detail?: string;
  readonly errors?: Record<string, string[]>;

  constructor(
    status: number,
    title?: string,
    detail?: string,
    errors?: Record<string, string[]>
  ) {
    const flattened = errors
      ? Object.values(errors).flat().join(' ')
      : undefined;
    super(detail ?? flattened ?? title ?? `The API request failed with status ${status}.`);
    this.name = 'ApiError';
    this.status = status;
    this.title = title;
    this.detail = detail;
    this.errors = errors;
  }
}

async function readProblem(response: Response): Promise<ProblemDetails | null> {
  try {
    const text = await response.text();
    if (text.length === 0) {
      return null;
    }

    const parsed = JSON.parse(text) as ProblemDetails;
    return parsed ?? null;
  } catch {
    return null;
  }
}

async function toApiError(response: Response): Promise<ApiError> {
  const problem = await readProblem(response);
  return new ApiError(response.status, problem?.title, problem?.detail, problem?.errors);
}

async function parseJson<T>(response: Response): Promise<T> {
  const text = await response.text();
  if (text.length === 0) {
    return undefined as T;
  }

  return JSON.parse(text) as T;
}

/**
 * Sends a request with the HttpOnly `trex_session` cookie attached.
 * No auth headers are ever injected by the client: identity comes solely from
 * the cookie (or, in local development, proxy-injected dev headers).
 */
async function request(path: string, init: RequestInit): Promise<Response> {
  return fetch(path, { ...init, credentials: 'include' });
}

export async function apiGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await request(path, { method: 'GET', signal });
  if (!response.ok) {
    throw await toApiError(response);
  }

  return parseJson<T>(response);
}

export async function apiSend<T>(
  method: 'POST' | 'PUT' | 'PATCH',
  path: string,
  body?: unknown,
  signal?: AbortSignal
): Promise<T> {
  const response = await request(path, {
    method,
    signal,
    headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body)
  });
  if (!response.ok) {
    throw await toApiError(response);
  }

  return parseJson<T>(response);
}

export async function apiDelete<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await request(path, { method: 'DELETE', signal });
  if (!response.ok) {
    throw await toApiError(response);
  }

  return parseJson<T>(response);
}

export interface ApiDownload {
  blob: Blob;
  fileName: string;
}

function fileNameFromDisposition(
  header: string | null,
  fallback: string
): string {
  if (header === null) {
    return fallback;
  }

  const star = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(header);
  if (star?.[1]) {
    try {
      return decodeURIComponent(star[1]);
    } catch {
      return star[1];
    }
  }

  const plain = /filename\s*=\s*"?([^";]+)"?/i.exec(header);
  return plain?.[1] ?? fallback;
}

/**
 * Downloads a binary report/export as a Blob. The payload is returned to the
 * caller only; nothing is written to browser storage.
 */
export async function apiDownloadBlob(
  path: string,
  fallbackFileName: string,
  signal?: AbortSignal
): Promise<ApiDownload> {
  const response = await request(path, { method: 'GET', signal });
  if (!response.ok) {
    throw await toApiError(response);
  }

  return {
    blob: await response.blob(),
    fileName: fileNameFromDisposition(
      response.headers.get('content-disposition'),
      fallbackFileName
    )
  };
}

/** Triggers a browser download for a Blob returned by {@link apiDownloadBlob}. */
export function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(url);
}
