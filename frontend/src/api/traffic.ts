import { apiDelete, apiGet, apiSend } from './client';
import type {
  LinkTrafficToFindingRequest,
  TrafficDetailView,
  TrafficFlowPage,
  TrafficFlowQuery,
  TrafficIngestRequest,
  TrafficStatusView
} from './types';

export function listTraffic(
  query: TrafficFlowQuery = {},
  signal?: AbortSignal
): Promise<TrafficFlowPage> {
  const params = new URLSearchParams({
    page: String(query.page ?? 1),
    pageSize: String(query.pageSize ?? 50)
  });
  if (query.engagementId) {
    params.set('engagementId', query.engagementId);
  }

  if (query.host) {
    params.set('host', query.host);
  }

  if (query.method) {
    params.set('method', query.method);
  }

  if (query.path) {
    params.set('path', query.path);
  }

  if (query.bodyKeyword) {
    params.set('bodyKeyword', query.bodyKeyword);
  }

  if (query.statusClass) {
    params.set('statusClass', query.statusClass);
  }

  if (query.minBytes !== undefined) {
    params.set('minBytes', String(query.minBytes));
  }

  if (query.maxBytes !== undefined) {
    params.set('maxBytes', String(query.maxBytes));
  }

  return apiGet<TrafficFlowPage>(
    `/api/traffic?${params.toString()}`,
    signal
  );
}

export function getTrafficStatus(
  signal?: AbortSignal
): Promise<TrafficStatusView> {
  return apiGet<TrafficStatusView>('/api/traffic/status', signal);
}

/** Detail fetch; `raw=false` (redacted) is the default and the safe path. */
export function getTrafficDetail(
  flowId: string,
  raw = false,
  signal?: AbortSignal
): Promise<TrafficDetailView> {
  return apiGet<TrafficDetailView>(
    `/api/traffic/${flowId}?raw=${raw ? 'true' : 'false'}`,
    signal
  );
}

export async function ingestTraffic(
  request: TrafficIngestRequest
): Promise<number> {
  const response = await apiSend<{ accepted: number }>(
    'POST',
    '/api/traffic/ingest',
    request
  );
  return response.accepted;
}

export async function linkTrafficToFinding(
  request: LinkTrafficToFindingRequest
): Promise<void> {
  await apiSend<unknown>('POST', '/api/traffic/link-finding', request);
}

export async function deleteTrafficHost(host: string): Promise<number> {
  const response = await apiDelete<{ deleted: number }>(
    `/api/traffic?host=${encodeURIComponent(host)}`
  );
  return response.deleted;
}

export async function purgeTraffic(): Promise<number> {
  const response = await apiDelete<{ deleted: number }>('/api/traffic/purge');
  return response.deleted;
}
