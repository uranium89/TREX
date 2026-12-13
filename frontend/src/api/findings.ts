import { apiGet, apiSend } from './client';
import type {
  CreateFindingRequest,
  CreateFindingRetestRequest,
  FindingDetail,
  FindingListItem,
  FindingPage,
  FindingRetestView,
  FindingSearchQuery,
  FindingTransitionView,
  ReviewFindingSeverityRequest,
  VerifyFindingRequest
} from './types';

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

export function getFinding(
  id: string,
  signal?: AbortSignal
): Promise<FindingDetail> {
  return apiGet<FindingDetail>(`/api/governance/findings/${id}`, signal);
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

export function reviewFindingSeverity(
  findingId: string,
  request: ReviewFindingSeverityRequest
): Promise<FindingListItem> {
  return apiSend<FindingListItem>(
    'POST',
    `/api/governance/findings/${findingId}/severity`,
    request
  );
}

export function verifyFinding(
  findingId: string,
  request: VerifyFindingRequest
): Promise<FindingListItem> {
  return apiSend<FindingListItem>(
    'POST',
    `/api/governance/findings/${findingId}/verify`,
    request
  );
}

export function listFindingTransitions(
  findingId: string,
  signal?: AbortSignal
): Promise<FindingTransitionView[]> {
  return apiGet<FindingTransitionView[]>(
    `/api/governance/findings/${findingId}/transitions`,
    signal
  );
}

export function listFindingRetests(
  findingId: string,
  signal?: AbortSignal
): Promise<FindingRetestView[]> {
  return apiGet<FindingRetestView[]>(
    `/api/governance/findings/${findingId}/retests`,
    signal
  );
}

export function createFindingRetest(
  findingId: string,
  request: CreateFindingRetestRequest
): Promise<FindingRetestView> {
  return apiSend<FindingRetestView>(
    'POST',
    `/api/governance/findings/${findingId}/retests`,
    request
  );
}
