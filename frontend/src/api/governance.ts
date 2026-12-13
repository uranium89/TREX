import { apiDelete, apiGet, apiSend } from './client';
import type {
  ArchiveRestoreResponse,
  ConcurrencySettings,
  CreateWorkspaceEngagementRequest,
  DashboardSummary,
  EngagementArchiveSummary,
  EngagementCategory,
  EngagementListItem,
  EngagementListQuery,
  EngagementWorkspacePage,
  EngagementWorkspaceRow,
  GlobalSearchResponse,
  PendingApprovalCount,
  StopSummary,
  TemplateListItem
} from './types';

/** Tenant-scoped quick search (`GET /api/governance/search?q=`). */
export function searchGlobal(
  query: string,
  signal?: AbortSignal
): Promise<GlobalSearchResponse> {
  return apiGet<GlobalSearchResponse>(
    `/api/governance/search?q=${encodeURIComponent(query)}`,
    signal
  );
}

/** Pending approval count for the sidebar badge. */
export function getPendingApprovalCount(
  signal?: AbortSignal
): Promise<PendingApprovalCount> {
  return apiGet<PendingApprovalCount>('/api/governance/approvals/pending-count', signal);
}

export function getDashboard(signal?: AbortSignal): Promise<DashboardSummary> {
  return apiGet<DashboardSummary>('/api/governance/dashboard', signal);
}

export function listEngagementWorkspace(
  query: EngagementListQuery = {},
  signal?: AbortSignal
): Promise<EngagementWorkspacePage> {
  const params = new URLSearchParams({
    archived: String(query.archived ?? false),
    page: String(query.page ?? 1),
    pageSize: String(query.pageSize ?? 20)
  });
  if (query.q) {
    params.set('q', query.q);
  }

  if (query.status) {
    params.set('status', query.status);
  }

  if (query.categoryId) {
    params.set('categoryId', query.categoryId);
  }

  return apiGet<EngagementWorkspacePage>(
    `/api/governance/engagements?${params.toString()}`,
    signal
  );
}

export function createWorkspaceEngagement(
  request: CreateWorkspaceEngagementRequest
): Promise<EngagementWorkspaceRow> {
  return apiSend<EngagementWorkspaceRow>(
    'POST',
    '/api/governance/engagements/workspace',
    request
  );
}

export function toggleStar(id: string): Promise<EngagementWorkspaceRow> {
  return apiSend<EngagementWorkspaceRow>(
    'POST',
    `/api/governance/engagements/${id}/star`,
    {}
  );
}

export function listCategories(
  signal?: AbortSignal
): Promise<EngagementCategory[]> {
  return apiGet<EngagementCategory[]>('/api/governance/categories', signal);
}

export function createCategory(
  name: string,
  colorHex: string
): Promise<EngagementCategory> {
  return apiSend<EngagementCategory>('POST', '/api/governance/categories', {
    name,
    colorHex
  });
}

export function updateCategory(
  id: string,
  name: string,
  colorHex: string
): Promise<EngagementCategory> {
  return apiSend<EngagementCategory>('PUT', `/api/governance/categories/${id}`, {
    name,
    colorHex
  });
}

export function deleteCategory(id: string): Promise<void> {
  return apiDelete<void>(`/api/governance/categories/${id}`);
}

export function getConcurrency(
  signal?: AbortSignal
): Promise<ConcurrencySettings> {
  return apiGet<ConcurrencySettings>('/api/governance/settings/concurrency', signal);
}

export function setConcurrency(
  maxConcurrentWorkers: number
): Promise<ConcurrencySettings> {
  return apiSend<ConcurrencySettings>('PUT', '/api/governance/settings/concurrency', {
    maxConcurrentWorkers
  });
}

export function listArchives(
  signal?: AbortSignal
): Promise<EngagementArchiveSummary[]> {
  return apiGet<EngagementArchiveSummary[]>('/api/governance/archives', signal);
}

export function archiveEngagement(
  id: string
): Promise<EngagementArchiveSummary> {
  return apiSend<EngagementArchiveSummary>(
    'POST',
    `/api/governance/engagements/${id}/archive`,
    {}
  );
}

export function restoreArchive(
  archiveId: string
): Promise<ArchiveRestoreResponse> {
  return apiSend<ArchiveRestoreResponse>(
    'POST',
    `/api/governance/archives/${archiveId}/restore`,
    {}
  );
}

export function listTemplates(
  signal?: AbortSignal
): Promise<TemplateListItem[]> {
  return apiGet<TemplateListItem[]>('/api/governance/templates', signal);
}

export function transitionEngagement(
  id: string,
  action: string,
  reason?: string
): Promise<EngagementListItem> {
  return apiSend<EngagementListItem>(
    'POST',
    `/api/governance/engagements/${id}/${action}`,
    { reason: reason ?? null }
  );
}

export function stopGlobal(reason: string): Promise<StopSummary> {
  return apiSend<StopSummary>('POST', '/api/governance/stop/global', { reason });
}

export function clearGlobalStop(): Promise<StopSummary> {
  return apiSend<StopSummary>('POST', '/api/governance/clear-global-stop', {});
}
