import { apiGet, apiSend } from './client';
import type {
  AssetSearchPage,
  AssetSyncHistoryItem,
  AssetSyncItem,
  AssetSyncPreviewRequest,
  AssetSyncPreviewResult,
  AssetSyncStageRequest,
  AssetSyncStageResult,
  LlmRecordingPage,
  LlmRecordingQuery,
  LlmRecordingSummary,
  SharedBrowserLock,
  SharedBrowserSession,
  SharedBrowserStatus,
  ToolExecutionPage,
  ToolExecutionQuery,
  WorkspaceEntry,
  WorkspacePreview
} from './types';

export function listToolExecutions(
  query: ToolExecutionQuery = {},
  signal?: AbortSignal
): Promise<ToolExecutionPage> {
  const params = new URLSearchParams({
    page: String(query.page ?? 1),
    pageSize: String(query.pageSize ?? 25)
  });
  if (query.engagementId) {
    params.set('engagementId', query.engagementId);
  }

  if (query.tool) {
    params.set('tool', query.tool);
  }

  if (query.status) {
    params.set('status', query.status);
  }

  if (query.q) {
    params.set('q', query.q);
  }

  return apiGet<ToolExecutionPage>(
    `/api/tools/executions?${params.toString()}`,
    signal
  );
}

export function listLlmCalls(
  query: LlmRecordingQuery = {},
  signal?: AbortSignal
): Promise<LlmRecordingPage> {
  const params = new URLSearchParams({
    page: String(query.page ?? 1),
    pageSize: String(query.pageSize ?? 20)
  });
  if (query.engagementId) {
    params.set('engagementId', query.engagementId);
  }

  if (query.workerId) {
    params.set('workerId', query.workerId);
  }

  if (query.q) {
    params.set('q', query.q);
  }

  return apiGet<LlmRecordingPage>(
    `/api/governance/llm/recording?${params.toString()}`,
    signal
  );
}

export function getLlmRecordingSummary(
  signal?: AbortSignal
): Promise<LlmRecordingSummary> {
  return apiGet<LlmRecordingSummary>(
    '/api/governance/llm/recording/summary',
    signal
  );
}

export function searchAssets(
  dsl?: string,
  page = 1,
  pageSize = 50,
  signal?: AbortSignal
): Promise<AssetSearchPage> {
  const params = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize)
  });
  if (dsl) {
    params.set('q', dsl);
  }

  return apiGet<AssetSearchPage>(
    `/api/governance/assets?${params.toString()}`,
    signal
  );
}

export function previewAssetSync(
  request: AssetSyncPreviewRequest
): Promise<AssetSyncPreviewResult> {
  return apiSend<AssetSyncPreviewResult>(
    'POST',
    '/api/assets/sync/preview',
    request
  );
}

export function importAssetSync(
  items: AssetSyncItem[]
): Promise<AssetSyncPreviewResult> {
  return apiSend<AssetSyncPreviewResult>('POST', '/api/assets/sync/import', {
    items
  });
}

export function stageAssetSync(
  request: AssetSyncStageRequest
): Promise<AssetSyncStageResult> {
  return apiSend<AssetSyncStageResult>(
    'POST',
    '/api/assets/sync/stage-roe',
    request
  );
}

export function getAssetSyncHistory(
  signal?: AbortSignal
): Promise<AssetSyncHistoryItem[]> {
  return apiGet<AssetSyncHistoryItem[]>('/api/assets/sync/history', signal);
}

export function listWorkspaceFiles(
  engagementId: string,
  path?: string,
  signal?: AbortSignal
): Promise<WorkspaceEntry[]> {
  const suffix = path ? `?path=${encodeURIComponent(path)}` : '';
  return apiGet<WorkspaceEntry[]>(
    `/api/engagements/${engagementId}/workspace/files${suffix}`,
    signal
  );
}

export function previewWorkspaceFile(
  engagementId: string,
  path: string,
  signal?: AbortSignal
): Promise<WorkspacePreview> {
  return apiGet<WorkspacePreview>(
    `/api/engagements/${engagementId}/workspace/preview?path=${encodeURIComponent(path)}`,
    signal
  );
}

export function getSharedBrowserStatus(
  signal?: AbortSignal
): Promise<SharedBrowserStatus> {
  return apiGet<SharedBrowserStatus>('/api/browser/status', signal);
}

export function listSharedBrowserSessions(
  signal?: AbortSignal
): Promise<SharedBrowserSession[]> {
  return apiGet<SharedBrowserSession[]>('/api/browser/sessions', signal);
}

export function takeoverSharedBrowser(
  sessionId: string
): Promise<SharedBrowserLock> {
  return apiSend<SharedBrowserLock>(
    'POST',
    `/api/browser/sessions/${sessionId}/takeover`,
    {}
  );
}

export async function handbackSharedBrowser(sessionId: string): Promise<void> {
  await apiSend<unknown>(
    'POST',
    `/api/browser/sessions/${sessionId}/handback`,
    {}
  );
}
