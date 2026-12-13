import { apiGet } from './client';
import type { GlobalSearchResponse, PendingApprovalCount } from './types';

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
