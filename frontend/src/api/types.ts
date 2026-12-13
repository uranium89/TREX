/** RFC 7807 ProblemDetails returned by Trex.Api for non-success responses. */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  errors?: Record<string, string[]>;
}

/** Public, non-secret sign-in discovery payload from `GET /auth/config` (ADR 0046). */
export interface AuthConfig {
  localAccountsEnabled: boolean;
  oidcEnabled: boolean;
  headerFallbackEnabled: boolean;
}

/** Authenticated session summary from `GET /auth/me` and login responses. */
export interface SessionUser {
  subject: string;
  tenantId: string;
  roles: string[];
  capabilities: string[];
}

export interface LoginResponse extends SessionUser {
  expiresAtUtc?: string;
}

/** One tenant-scoped quick-search hit from `GET /api/governance/search`. */
export interface GlobalSearchResultItem {
  kind: string;
  id: string;
  title: string;
  subtitle: string;
  route: string;
}

export interface GlobalSearchResponse {
  items: GlobalSearchResultItem[];
}

/** Payload of `GET /api/governance/approvals/pending-count`. */
export interface PendingApprovalCount {
  pendingCount: number;
}

export const ENGAGEMENT_STATES = [
  'Draft',
  'PendingApproval',
  'Approved',
  'Running',
  'Paused',
  'Completed',
  'Aborted'
] as const;

export type EngagementState = (typeof ENGAGEMENT_STATES)[number];

export interface EngagementCountsByState {
  draft: number;
  pendingApproval: number;
  approved: number;
  running: number;
  paused: number;
  completed: number;
  aborted: number;
  total?: number;
}

export interface FindingSeveritySummary {
  critical: number;
  high: number;
  medium: number;
  low: number;
  info: number;
  verifiedCount: number;
  pendingCount: number;
  total?: number;
}

export interface ActiveEngagementCard {
  id: string;
  name: string;
  state: EngagementState;
  updatedAtUtc: string;
}

export interface DashboardAuditRecord {
  occurredAtUtc: string;
  actorId: string;
  action: string;
  engagementId: string | null;
  outcome: string;
}

export interface DashboardSummary {
  engagementsByState: EngagementCountsByState;
  pendingApprovalsCount: number;
  findingsBySeverity: FindingSeveritySummary;
  totalTokensUsed: number;
  totalActiveWorkers: number;
  globalStopActive: boolean;
  globalStopReason: string | null;
  activeEngagements: ActiveEngagementCard[];
  recentAudit: DashboardAuditRecord[];
}

export interface EngagementListItem {
  id: string;
  name: string;
  state: EngagementState;
  createdAtUtc: string;
  updatedAtUtc: string;
  templateId: string | null;
  templateVersion: number | null;
}

export interface StopSummary {
  scope: string;
  isStopped: boolean;
  reason: string | null;
  stoppedBy: string | null;
  stoppedAtUtc: string | null;
  clearedBy: string | null;
  clearedAtUtc: string | null;
}

export interface EngagementCategory {
  id: string;
  name: string;
  colorHex: string;
}

export interface EngagementWorkspaceRow {
  id: string;
  name: string;
  state: EngagementState;
  createdAtUtc: string;
  updatedAtUtc: string;
  description: string | null;
  goal: string | null;
  categoryId: string | null;
  categoryName: string | null;
  categoryColorHex: string | null;
  isStarred: boolean;
  completedGoals: number;
  totalGoals: number;
  criticalCount: number;
  highCount: number;
  mediumCount: number;
  lowCount: number;
  isArchived: boolean;
}

export interface EngagementWorkspacePage {
  items: EngagementWorkspaceRow[];
  page: number;
  pageSize: number;
  total: number;
}

export interface EngagementListQuery {
  archived?: boolean;
  q?: string;
  status?: EngagementState;
  categoryId?: string;
  page?: number;
  pageSize?: number;
}

export interface CreateWorkspaceEngagementRequest {
  name: string;
  description?: string | null;
  goal?: string | null;
  categoryId?: string | null;
  templateId?: string | null;
}

export interface ConcurrencySettings {
  maxConcurrentWorkers: number;
}

export interface EngagementArchiveSummary {
  id: string;
  engagementId: string;
  status: string;
  createdAtUtc: string;
  restoredAtUtc: string | null;
  restoredEngagementId: string | null;
  failureReason: string | null;
}

export interface ArchiveRestoreResponse {
  archiveId: string;
  engagementId: string;
  alreadyRestored: boolean;
}

export interface RateLimitSummary {
  name: string;
  maxActions: number;
  window: string;
}

export interface TemplateListItem {
  id: string;
  name: string;
  version: number;
  revision: number;
  actionPolicyDefaults: Record<string, string>;
  budgetMaxActions: number | null;
  budgetMaxTokens: number | null;
  budgetMaxDurationSeconds: number | null;
  rateLimits: RateLimitSummary[];
  toolProfiles: string[];
}
