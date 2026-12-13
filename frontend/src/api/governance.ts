import { apiDelete, apiDownloadBlob, apiGet, apiSend } from './client';
import type { ApiDownload } from './client';
import type {
  ActionPolicySummary,
  ApprovalMode,
  ApprovalSummary,
  CoverageReport,
  CredentialListItem,
  CreateFindingRequest,
  CreateFindingRetestRequest,
  EngagementRetestItem,
  FindingListItem,
  FindingPage,
  FindingSearchQuery,
  GraphView,
  IntentView,
  SessionStreamView,
  StoreCredentialRequest,
  TestAsset,
  TraceDetail,
  TraceSummaryPage,
  ArchiveRestoreResponse,
  AuditEntry,
  BroadcastPage,
  ConcurrencySettings,
  CreateApprovalRequest,
  CreateRoeRequest,
  CreateWorkspaceEngagementRequest,
  DashboardSummary,
  EngagementArchiveSummary,
  EngagementCategory,
  EngagementDetail,
  EngagementListItem,
  EngagementListQuery,
  EngagementWorkspacePage,
  EngagementWorkspaceRow,
  GlobalSearchResponse,
  PendingApprovalCount,
  ReportModel,
  RoeSummary,
  ScopeDecision,
  StopSummary,
  TemplateListItem,
  UpdateEngagementMetadataRequest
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

export function getEngagement(
  id: string,
  signal?: AbortSignal
): Promise<EngagementDetail> {
  return apiGet<EngagementDetail>(`/api/governance/engagements/${id}`, signal);
}

export function updateEngagementMetadata(
  id: string,
  request: UpdateEngagementMetadataRequest
): Promise<EngagementWorkspaceRow> {
  return apiSend<EngagementWorkspaceRow>(
    'PUT',
    `/api/governance/engagements/${id}/metadata`,
    request
  );
}

export function listRoes(
  engagementId: string,
  signal?: AbortSignal
): Promise<RoeSummary[]> {
  return apiGet<RoeSummary[]>(
    `/api/governance/engagements/${engagementId}/roe`,
    signal
  );
}

export function createRoe(
  engagementId: string,
  request: CreateRoeRequest
): Promise<RoeSummary> {
  return apiSend<RoeSummary>(
    'POST',
    `/api/governance/engagements/${engagementId}/roe`,
    request
  );
}

export function approveRoe(
  engagementId: string,
  version: number
): Promise<RoeSummary> {
  return apiSend<RoeSummary>(
    'POST',
    `/api/governance/engagements/${engagementId}/roe/${version}/approve`,
    {}
  );
}

export function getPolicy(
  engagementId: string,
  signal?: AbortSignal
): Promise<ActionPolicySummary | null> {
  return apiGet<ActionPolicySummary | null>(
    `/api/governance/engagements/${engagementId}/policy`,
    signal
  );
}

export function configurePolicy(
  engagementId: string,
  modes: Record<string, ApprovalMode>
): Promise<ActionPolicySummary> {
  return apiSend<ActionPolicySummary>(
    'PUT',
    `/api/governance/engagements/${engagementId}/policy`,
    { modes }
  );
}

export function listApprovals(
  engagementId: string,
  signal?: AbortSignal
): Promise<ApprovalSummary[]> {
  return apiGet<ApprovalSummary[]>(
    `/api/governance/engagements/${engagementId}/approvals`,
    signal
  );
}

export function createApproval(
  engagementId: string,
  request: CreateApprovalRequest
): Promise<ApprovalSummary> {
  return apiSend<ApprovalSummary>(
    'POST',
    `/api/governance/engagements/${engagementId}/approvals`,
    request
  );
}

export function approveApproval(
  approvalId: string,
  reason?: string
): Promise<ApprovalSummary> {
  return apiSend<ApprovalSummary>(
    'POST',
    `/api/governance/approvals/${approvalId}/approve`,
    { reason: reason ?? null }
  );
}

export function denyApproval(
  approvalId: string,
  reason?: string
): Promise<ApprovalSummary> {
  return apiSend<ApprovalSummary>(
    'POST',
    `/api/governance/approvals/${approvalId}/deny`,
    { reason: reason ?? null }
  );
}

export function stopEngagement(
  engagementId: string,
  reason: string
): Promise<StopSummary> {
  return apiSend<StopSummary>(
    'POST',
    `/api/governance/engagements/${engagementId}/stop`,
    { reason }
  );
}

export function clearEngagementStop(
  engagementId: string
): Promise<StopSummary> {
  return apiSend<StopSummary>(
    'POST',
    `/api/governance/engagements/${engagementId}/clear-stop`,
    {}
  );
}

export function listAudit(
  engagementId: string,
  limit = 50,
  signal?: AbortSignal
): Promise<AuditEntry[]> {
  return apiGet<AuditEntry[]>(
    `/api/governance/engagements/${engagementId}/audit?limit=${limit}`,
    signal
  );
}

export function evaluateScope(
  engagementId: string,
  host: string,
  port: number
): Promise<ScopeDecision> {
  return apiSend<ScopeDecision>(
    'POST',
    `/api/governance/engagements/${engagementId}/scope/evaluate`,
    { host, port }
  );
}

export function getBroadcast(
  engagementId: string,
  cursor?: string,
  limit = 100,
  signal?: AbortSignal
): Promise<BroadcastPage> {
  const params = new URLSearchParams({ limit: String(limit) });
  if (cursor) {
    params.set('after', cursor);
  }

  return apiGet<BroadcastPage>(
    `/api/governance/engagements/${engagementId}/broadcast?${params.toString()}`,
    signal
  );
}

export function getReportPreview(
  engagementId: string,
  signal?: AbortSignal
): Promise<ReportModel> {
  return apiGet<ReportModel>(
    `/api/governance/engagements/${engagementId}/reports/preview`,
    signal
  );
}

export function downloadReport(
  engagementId: string,
  format: string
): Promise<ApiDownload> {
  return apiDownloadBlob(
    `/api/governance/engagements/${engagementId}/reports/download?format=${encodeURIComponent(format)}`,
    `trex-report.${format}`
  );
}

export function downloadFindingsExport(
  engagementId: string,
  format: string
): Promise<ApiDownload> {
  return apiDownloadBlob(
    `/api/export/findings/${engagementId}?format=${encodeURIComponent(format)}`,
    `trex-findings.${format}`
  );
}

export function getGraph(
  engagementId: string,
  signal?: AbortSignal
): Promise<GraphView> {
  return apiGet<GraphView>(
    `/api/governance/engagements/${engagementId}/graph`,
    signal
  );
}

export function getCoverage(
  engagementId: string,
  signal?: AbortSignal
): Promise<CoverageReport> {
  return apiGet<CoverageReport>(
    `/api/governance/engagements/${engagementId}/coverage`,
    signal
  );
}

export function listIntents(
  engagementId: string,
  signal?: AbortSignal
): Promise<IntentView[]> {
  return apiGet<IntentView[]>(
    `/api/governance/engagements/${engagementId}/intents`,
    signal
  );
}

export function listTraces(
  engagementId: string,
  limit = 20,
  signal?: AbortSignal
): Promise<TraceSummaryPage> {
  return apiGet<TraceSummaryPage>(
    `/api/governance/engagements/${engagementId}/traces?limit=${limit}`,
    signal
  );
}

export function getTrace(
  engagementId: string,
  traceId: string,
  signal?: AbortSignal
): Promise<TraceDetail> {
  return apiGet<TraceDetail>(
    `/api/governance/engagements/${engagementId}/traces/${traceId}`,
    signal
  );
}

export function getSessions(
  engagementId: string,
  signal?: AbortSignal
): Promise<SessionStreamView> {
  return apiGet<SessionStreamView>(
    `/api/governance/engagements/${engagementId}/sessions`,
    signal
  );
}

export function getTestAssets(
  engagementId: string,
  signal?: AbortSignal
): Promise<TestAsset[]> {
  return apiGet<TestAsset[]>(
    `/api/governance/engagements/${engagementId}/test-assets`,
    signal
  );
}

export function listFindings(
  query: FindingSearchQuery = {},
  signal?: AbortSignal
): Promise<FindingPage> {
  const params = new URLSearchParams({
    page: String(query.page ?? 1),
    pageSize: String(query.pageSize ?? 100)
  });
  if (query.q) {
    params.set('q', query.q);
  }

  if (query.engagementId) {
    params.set('engagementId', query.engagementId);
  }

  if (query.status) {
    params.set('status', query.status);
  }

  if (query.severity) {
    params.set('severity', query.severity);
  }

  return apiGet<FindingPage>(
    `/api/governance/findings?${params.toString()}`,
    signal
  );
}

export function createFinding(
  engagementId: string,
  request: CreateFindingRequest
): Promise<FindingListItem> {
  return apiSend<FindingListItem>(
    'POST',
    `/api/governance/engagements/${engagementId}/findings`,
    request
  );
}

export function getEngagementRetests(
  engagementId: string,
  signal?: AbortSignal
): Promise<EngagementRetestItem[]> {
  return apiGet<EngagementRetestItem[]>(
    `/api/governance/engagements/${engagementId}/retests`,
    signal
  );
}

export function createFindingRetest(
  findingId: string,
  request: CreateFindingRetestRequest
): Promise<unknown> {
  return apiSend<unknown>(
    'POST',
    `/api/governance/findings/${findingId}/retests`,
    request
  );
}

export function listCredentials(
  engagementId: string,
  signal?: AbortSignal
): Promise<CredentialListItem[]> {
  return apiGet<CredentialListItem[]>(
    `/api/governance/engagements/${engagementId}/credentials`,
    signal
  );
}

export function storeCredential(
  engagementId: string,
  request: Omit<StoreCredentialRequest, 'engagementId'>
): Promise<CredentialListItem> {
  return apiSend<CredentialListItem>(
    'POST',
    `/api/governance/engagements/${engagementId}/credentials`,
    { engagementId, ...request }
  );
}

export async function revealCredential(credentialId: string): Promise<string> {
  const response = await apiSend<{ secret: string }>(
    'POST',
    `/api/governance/credentials/${credentialId}/reveal`,
    {}
  );
  return response.secret;
}

export function getApprovalHistory(
  engagementId: string,
  signal?: AbortSignal
): Promise<ApprovalSummary[]> {
  return apiGet<ApprovalSummary[]>(
    `/api/governance/engagements/${engagementId}/approvals/history`,
    signal
  );
}

