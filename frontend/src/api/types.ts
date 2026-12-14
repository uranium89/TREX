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
  targetUrl?: string | null;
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

export const ACTION_CLASSES = [
  'Passive',
  'ActiveRead',
  'ActiveIntrusive',
  'Destructive'
] as const;

export type ActionClass = (typeof ACTION_CLASSES)[number];

export const APPROVAL_MODES = ['AutoAllow', 'RequireApproval', 'Forbid'] as const;

export type ApprovalMode = (typeof APPROVAL_MODES)[number];

export type RoeStatus = 'Draft' | 'Approved' | 'Superseded';

export type ApprovalStatus =
  | 'Pending'
  | 'Approved'
  | 'Denied'
  | 'Consumed'
  | 'Expired';

export interface BudgetSummary {
  maxActions: number;
  maxTokens: number;
  maxDurationSeconds: number;
}

export interface RoeSummary {
  id: string;
  version: number;
  amendsVersion: number | null;
  status: RoeStatus;
  authorizingParty: string;
  validFromUtc: string;
  validUntilUtc: string;
  timeZoneId: string;
  allowRules: string[];
  denyRules: string[];
  permittedActionClasses: ActionClass[];
  rateLimits: RateLimitSummary[];
  createdBy: string;
  approvedBy: string | null;
  approvedAtUtc: string | null;
  createdAtUtc: string;
}

export interface CreateRoeRateLimitRequest {
  name: string;
  maxActions: number;
  windowSeconds: number;
}

export interface CreateRoeRequest {
  authorizingParty: string;
  documentHash: string;
  signatureMetadata: string;
  validFromUtc: string;
  validUntilUtc: string;
  timeZoneId: string;
  allowRules: string[];
  denyRules: string[];
  permittedActionClasses: ActionClass[];
  rateLimits: CreateRoeRateLimitRequest[];
}

export interface ActionPolicySummary {
  version: number;
  updatedBy: string;
  updatedAtUtc: string;
  modes: Record<string, ApprovalMode>;
}

export interface ApprovalSummary {
  id: string;
  engagementId: string;
  actionName: string;
  actionClass: ActionClass;
  targetHost: string;
  targetPort: number;
  requestedBy: string;
  requestReason: string;
  requestedAtUtc: string;
  expiresAtUtc: string;
  status: ApprovalStatus;
  decidedBy: string | null;
  decidedAtUtc: string | null;
  decisionReason: string | null;
}

export interface CreateApprovalRequest {
  actionName: string;
  actionClass: ActionClass;
  targetHost: string;
  targetPort: number;
  reason: string;
  expiresAtUtc: string;
}

export interface AuditEntry {
  sequence: number;
  actorId: string;
  actorCategory: string;
  action: string;
  occurredAtUtc: string;
  correlationId: string;
  outcome: string;
  reason: string | null;
}

export interface ScopeDecision {
  host: string;
  port: number;
  isAllowed: boolean;
  reason: string;
  matchedRule: string | null;
  resolvedAddresses: string[];
  roeReference: string | null;
  evaluatedAtUtc: string;
  expiresAtUtc: string;
}

export interface EngagementDetail {
  id: string;
  name: string;
  state: EngagementState;
  createdAtUtc: string;
  updatedAtUtc: string;
  templateId: string | null;
  templateVersion: number | null;
  approvedRoe: RoeSummary | null;
  actionPolicy: ActionPolicySummary | null;
  budget: BudgetSummary | null;
  stop: StopSummary | null;
  pendingApprovals: ApprovalSummary[];
  targetUrl?: string | null;
}

export interface UpdateEngagementMetadataRequest {
  description: string | null;
  goal: string | null;
  categoryId: string | null;
}

export type WebAssessmentProfile = 'PassiveRecon' | 'StandardWebAssessment';

export interface CreateUrlEngagementRequest {
  targetUrl: string;
  name: string | null;
  authorizingParty: string;
  documentHash: string;
  signatureMetadata: string;
  validFromUtc: string;
  validUntilUtc: string;
  timeZoneId: string;
  profile: WebAssessmentProfile;
  includeSubdomains: boolean;
  categoryId?: string | null;
  templateId?: string | null;
}

export interface UrlEngagementSetupResponse {
  engagement: EngagementWorkspaceRow;
  draftRoe: RoeSummary;
  actionPolicy: ActionPolicySummary;
  normalizedTargetUrl: string;
  targetHost: string;
  targetPort: number;
  nextRequiredAction: string;
}

export type RunnerCycleStatus = 'Completed' | 'NoWork' | 'Blocked' | 'Failed';

export interface RunnerCycleSummary {
  engagementId: string;
  state: EngagementState;
  status: RunnerCycleStatus;
  reason: string;
  plannedIntents: number;
  executedIntents: number;
  completedIntents: number;
  failedIntents: number;
  capturedFlows: number;
  proposedFindings: number;
  completedAtUtc: string;
}

export interface RunnerStatusView {
  engagementId: string;
  state: EngagementState;
  pendingIntents: number;
  runningIntents: number;
  completedIntents: number;
  failedIntents: number;
  capturedFlowsCount: number;
  proposedFindingsCount: number;
  lastActivityAtUtc: string | null;
}

export interface BroadcastItem {
  id: string;
  kind: string;
  title: string;
  detail: string;
  actor: string | null;
  occurredAtUtc: string;
}

export interface BroadcastPage {
  items: BroadcastItem[];
  nextCursor: string | null;
}

export interface ReportFinding {
  title: string;
  summary: string;
  originalClaim: string;
  status: string;
  cvssScore: number;
  cweId: string | null;
  affectedHost: string;
  affectedPort: number;
  evidenceReferences: string[];
  latestRetest: string | null;
}

export interface ReportModel {
  engagementId: string;
  engagementName: string;
  state: EngagementState;
  createdAtUtc: string;
  generatedAtUtc: string;
  roeReference: string | null;
  roeValidFromUtc: string | null;
  roeValidUntilUtc: string | null;
  scopeRules: string[];
  findings: ReportFinding[];
}

export type ExplorationNodeType = 'Goal' | 'Intent' | 'Fact' | 'Finding';

export type ExplorationCoverage =
  | 'Unexplored'
  | 'InProgress'
  | 'Explored'
  | 'Denied'
  | 'Unknown';

export interface GraphAsset {
  id: string;
  type: string;
  value: string;
  source: string;
  provenance: string | null;
  discoveredAtUtc: string;
}

export interface GraphAssetEdge {
  id: string;
  fromAssetId: string;
  toAssetId: string;
  relationship: string;
  provenance: string | null;
}

export interface GraphNode {
  id: string;
  type: ExplorationNodeType;
  key: string;
  label: string;
  coverage: ExplorationCoverage;
  provenance: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface GraphNodeEdge {
  id: string;
  fromNodeId: string;
  toNodeId: string;
  edgeType: string;
  provenance: string | null;
}

export interface GraphAnchor {
  id: string;
  nodeId: string;
  assetId: string;
  evidenceReference: string | null;
  provenance: string;
}

export interface GraphView {
  assets: GraphAsset[];
  assetEdges: GraphAssetEdge[];
  nodes: GraphNode[];
  nodeEdges: GraphNodeEdge[];
  anchors: GraphAnchor[];
}

export interface CoverageItem {
  id: string;
  label: string;
  status: ExplorationCoverage;
  provenance: string | null;
}

export interface CoverageReport {
  goals: CoverageItem[];
  assets: CoverageItem[];
  isComplete: boolean;
  notes: string;
}

export interface TestAsset {
  id: string;
  label: string;
  assetType: string;
  targetGateStatus: string;
  coverage: string;
  discoveredAtUtc: string;
}

export interface FindingListItem {
  id: string;
  engagementId: string;
  engagementName: string;
  title: string;
  status: string;
  cvssScore: number;
  severity: string;
  cweId: string | null;
  affectedHost: string;
  affectedPort: number;
  updatedAtUtc: string;
  evidenceCount: number;
  retestCount: number;
  latestRetest: string | null;
}

export interface FindingPage {
  items: FindingListItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface FindingSearchQuery {
  q?: string;
  engagementId?: string;
  status?: string;
  severity?: string;
  page?: number;
  pageSize?: number;
}

export type FindingSourceKind = 'AgentProposal' | 'ToolObservation' | 'Human';

export interface CreateFindingRequest {
  title: string;
  summary: string;
  cvssV4Vector: string;
  cvssScore: number;
  cweId: string | null;
  affectedHost: string;
  affectedPort: number;
  sourceKind: FindingSourceKind;
  sourceReference: string;
}

export type FindingRetestResult =
  | 'StillReproducible'
  | 'Fixed'
  | 'CannotConfirm';

export interface CreateFindingRetestRequest {
  result: FindingRetestResult;
  method: string;
  toolVersion: number;
  actionClass: ActionClass;
  evidenceId?: string | null;
  evidenceDirection?: string;
  quote?: string | null;
  notes?: string | null;
  approvalId?: string | null;
}

export interface EngagementRetestItem {
  retestId: string;
  findingId: string;
  findingTitle: string;
  result: string;
  retestedAtUtc: string;
  roeReference: string;
  method: string;
  toolVersion: number;
  actorId: string;
  notes: string | null;
}

export interface CredentialListItem {
  id: string;
  engagementId: string;
  principal: string;
  targetService: string;
  credentialKind: string;
  sourceReference: string;
  maskedPreview: string;
  discoveredAtUtc: string;
}

export interface StoreCredentialRequest {
  engagementId: string;
  principal: string;
  targetService: string;
  credentialKind: string;
  sourceReference: string;
  secret: string;
}

export interface IntentView {
  id: string;
  planId: string;
  kind: string;
  goal: string;
  targetHost: string | null;
  targetPort: number | null;
  actionName: string | null;
  actionClass: ActionClass | null;
  status: string;
  policyOutcome: string;
  attempts: number;
  claimedBy: string | null;
  claimedAtUtc: string | null;
  createdAtUtc: string;
}

export interface TraceItem {
  id: string;
  intentId: string | null;
  workerId: string;
  toolName: string | null;
  source: string;
  outcome: string;
  excerpt: string;
  truncated: boolean;
  provenance: string;
  createdAtUtc: string;
  expiresAtUtc: string;
}

export interface TraceSummaryPage {
  items: TraceItem[];
  hasMore: boolean;
  nextCursor: string | null;
  note: string;
}

export interface TraceDetail {
  id: string;
  intentId: string | null;
  workerId: string;
  toolName: string | null;
  source: string;
  outcome: string;
  content: string;
  truncated: boolean;
  provenance: string;
  createdAtUtc: string;
  expiresAtUtc: string;
}

export interface SessionWorker {
  workerId: string;
  eventCount: number;
  lastSeenUtc: string | null;
}

export interface SessionEvent {
  id: string;
  stream: string;
  kind: string;
  title: string;
  detail: string;
  actor: string | null;
  workerId: string | null;
  occurredAtUtc: string;
}

export interface SessionStreamView {
  engagementId: string;
  workers: SessionWorker[];
  mainAgent: SessionEvent[];
  planner: SessionEvent[];
  systemEvents: SessionEvent[];
  workerEvents: SessionEvent[];
  generatedAtUtc: string;
}

export type EvidenceDirection = 'Request' | 'Response' | 'Artifact';

export interface FindingEvidenceView {
  evidenceId: string;
  direction: string;
  sha256: string;
}

export interface FindingTransitionView {
  id: string;
  kind: string;
  fromStatus: string;
  toStatus: string;
  actorId: string;
  occurredAtUtc: string;
  reason: string | null;
  evidenceReference: string | null;
  detail: string | null;
}

export interface FindingRetestView {
  id: string;
  result: string;
  retestedAtUtc: string;
  roeReference: string;
  method: string;
  toolVersion: number;
  actorId: string;
  notes: string | null;
  evidenceId: string | null;
}

export interface FindingDetail {
  finding: FindingListItem;
  summary: string;
  originalClaim: string;
  cvssV4Vector: string;
  severitySource: string;
  severityReviewedBy: string | null;
  sourceKind: string;
  sourceReference: string;
  createdBy: string;
  createdAtUtc: string;
  evidence: FindingEvidenceView[];
  transitions: FindingTransitionView[];
  retests: FindingRetestView[];
}

export interface ReviewFindingSeverityRequest {
  cvssV4Vector: string;
  cvssScore: number;
}

export interface VerifyFindingRequest {
  evidenceId: string;
  direction: EvidenceDirection;
  quote: string;
}

export interface RecordedHttpFlow {
  id: string;
  tenantId: string;
  engagementId: string;
  source: string;
  timestampUtc: string;
  host: string;
  method: string;
  url: string;
  path: string;
  statusCode: number;
  contentType: string;
  responseSizeBytes: number;
  redactedRequestHeaders: string;
  redactedRequestBodyPreview: string;
  redactedResponseHeaders: string;
  redactedResponseBodyPreview: string;
  evidenceId: string | null;
  sha256Hash: string;
}

export interface TrafficFlowPage {
  items: RecordedHttpFlow[];
  total: number;
  page: number;
  pageSize: number;
}

export interface TrafficFlowQuery {
  engagementId?: string;
  host?: string;
  method?: string;
  path?: string;
  bodyKeyword?: string;
  statusClass?: string;
  minBytes?: number;
  maxBytes?: number;
  page?: number;
  pageSize?: number;
}

export interface TrafficStatusView {
  recording: boolean;
  port: number;
  totalRecords: number;
}

export interface TrafficDetailView {
  flow: RecordedHttpFlow;
  raw: boolean;
  requestHeaders: string;
  requestBody: string;
  responseHeaders: string;
  responseBody: string;
}

export interface TrafficIngestEntry {
  method: string;
  url: string;
  host: string;
  port: number;
  statusCode: number;
  contentType: string;
  responseSizeBytes: number;
  requestHeaders: Record<string, string>;
  requestBody: string | null;
  responseHeaders: Record<string, string>;
  responseBody: string | null;
  source?: string;
  timestampUtc?: string | null;
}

export interface TrafficIngestRequest {
  engagementId: string;
  flows: TrafficIngestEntry[];
}

export interface LinkTrafficToFindingRequest {
  flowIds: string[];
  findingId: string;
  quote?: string | null;
}

export interface ChatReference {
  kind: string;
  id: string;
  label: string;
}

export interface ChatToolTrace {
  tool: string;
  status: string;
  summary: string;
}

export interface ChatMessageView {
  id: string;
  role: string;
  content: string;
  references: ChatReference[];
  toolTraces: ChatToolTrace[];
  createdAtUtc: string;
}

export interface ChatConversationSummary {
  id: string;
  engagementId: string | null;
  agentId: string;
  title: string;
  createdBy: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  messageCount: number;
}

export interface ChatConversationDetail {
  conversation: ChatConversationSummary;
  messages: ChatMessageView[];
}

export interface ChatReferenceItem {
  kind: string;
  id: string;
  label: string;
  subtitle: string | null;
}

export interface CreateChatConversationRequest {
  agentId: string;
  engagementId?: string | null;
  title?: string | null;
}

export interface SendChatMessageRequest {
  content: string;
  injectAsHint?: boolean;
  references?: ChatReference[] | null;
}

export interface ToolExecutionItem {
  id: string;
  engagementId: string;
  engagementName: string;
  intentId: string | null;
  toolName: string;
  status: string;
  target: string;
  exitCode: number | null;
  durationMs: number | null;
  imageDigest: string | null;
  redactedArgs: string;
  redactedOutputExcerpt: string;
  startedAtUtc: string;
}

export interface ToolExecutionPage {
  items: ToolExecutionItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface ToolExecutionQuery {
  engagementId?: string;
  tool?: string;
  status?: string;
  q?: string;
  page?: number;
  pageSize?: number;
}

export interface LlmCallRecordItem {
  id: string;
  engagementId: string;
  engagementName: string;
  workerId: string;
  intentId: string | null;
  outcome: string;
  excerpt: string;
  truncated: boolean;
  provenance: string;
  createdAtUtc: string;
}

export interface LlmRecordingPage {
  items: LlmCallRecordItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface LlmRecordingSummary {
  modelCalls: number;
  failedCalls: number;
  totalTokens: number;
  activeWorkers: number;
  generatedAtUtc: string;
}

export interface LlmRecordingQuery {
  engagementId?: string;
  workerId?: string;
  q?: string;
  page?: number;
  pageSize?: number;
}

export interface GlobalAssetItem {
  id: string;
  engagementId: string;
  engagementName: string;
  type: string;
  value: string;
  source: string;
  provenance: string | null;
  parentAssetId: string | null;
  edgeCount: number;
  discoveredAtUtc: string;
}

export interface AssetSearchPage {
  items: GlobalAssetItem[];
  total: number;
  page: number;
  pageSize: number;
  parsedFilter: string | null;
}

export interface AssetSyncItem {
  kind: string;
  value: string;
  isNew: boolean;
  parentValue: string | null;
}

export interface AssetSyncPreviewRequest {
  payload?: string | null;
  format?: string | null;
  connectorUrl?: string | null;
  engagementId?: string | null;
}

export interface AssetSyncPreviewResult {
  newAssetsCount: number;
  duplicateSkippedCount: number;
  items: AssetSyncItem[];
}

export interface AssetSyncStageRequest {
  engagementId: string;
  items: AssetSyncItem[];
  authorizingParty: string;
}

export interface AssetSyncStageResult {
  engagementId: string;
  roeVersion: number;
  ruleCount: number;
}

export interface AssetSyncHistoryItem {
  sequence: number;
  occurredAtUtc: string;
  actorId: string;
  reason: string | null;
}

export interface WorkspaceEntry {
  name: string;
  relativePath: string;
  isDirectory: boolean;
  sizeBytes: number;
  modifiedAtUtc: string;
}

export interface WorkspacePreview {
  relativePath: string;
  content: string;
  sizeBytes: number;
  truncated: boolean;
  isBinary: boolean;
  redacted: boolean;
}

export interface SharedBrowserStatus {
  enabled: boolean;
}

export interface SharedBrowserSession {
  id: string;
  engagementId: string;
  targetHost: string;
  targetPort: number;
  state: string;
  startedBy: string;
  startedAtUtc: string;
  lockedBy: string | null;
  lockExpiresAtUtc: string | null;
}

export interface SharedBrowserLock {
  sessionId: string;
  actorId: string;
  expiresAtUtc: string;
}

export const TREX_ROLES = [
  'Admin',
  'EngagementLead',
  'Operator',
  'Reviewer',
  'Auditor'
] as const;

export type TrexRole = (typeof TREX_ROLES)[number];

export const CAPABILITIES = [
  'ManageUsers',
  'ManageTenants',
  'ManageEngagements',
  'RunEngagement',
  'ApproveActions',
  'VerifyFindings',
  'ReadEvidence',
  'ReadRawEvidence',
  'ExportEvidence',
  'ViewReports',
  'ViewAudit',
  'ManageIntegrations'
] as const;

export type Capability = (typeof CAPABILITIES)[number];

export interface AccountListItem {
  id: string;
  email: string;
  displayName: string;
  roles: string[];
  status: string;
  failedLoginCount: number;
  lockoutEndUtc: string | null;
  createdAtUtc: string;
}

export interface CreateAccountRequest {
  email: string;
  displayName: string;
  password: string;
  roles: string[];
}

export interface IssuedResetToken {
  accountId: string;
  token: string;
  expiresAtUtc: string;
}

export interface ApiKeySummary {
  id: string;
  name: string;
  capabilities: string[];
  createdAtUtc: string;
  expiresAtUtc: string | null;
  revokedAtUtc: string | null;
  lastUsedAtUtc: string;
}

export interface ApiKeyCreated {
  id: string;
  name: string;
  capabilities: string[];
  createdAtUtc: string;
  expiresAtUtc: string | null;
  plaintextKey: string;
}

export interface CreateAgentKeyRequest {
  name: string;
  capabilities: string[];
  expiresAtUtc?: string | null;
}

export interface LlmProfile {
  id: string;
  name: string;
  providerKind: string;
  modelId: string;
  baseUrl: string | null;
  keySuffix: string;
  requestsPerMinute: number;
  requestsPerSecond: number;
  priority: number;
  thinkingMode: string;
  isActiveDefault: boolean;
  circuitOpen: boolean;
  circuitTrippedUntilUtc: string | null;
  failureCount: number;
}

export interface CreateLlmProfileRequest {
  name: string;
  providerKind: string;
  modelId: string;
  baseUrl: string | null;
  apiKey: string | null;
  requestsPerMinute: number;
  requestsPerSecond: number;
  priority: number;
  thinkingMode: string;
}

export interface LlmRetryPolicy {
  maxRetries: number;
  baseDelayMs: number;
  maxDelayMs: number;
  circuitBreakSeconds: number;
  poolFailoverEnabled: boolean;
}

export interface PiBridgeModelItem {
  provider: string;
  modelId: string;
  displayName: string;
  authenticated: boolean;
}

export interface PiBridgeStatus {
  configured: boolean;
  reachable: boolean;
  piVersion: string | null;
  authenticatedProviders: string[];
  availableModels: PiBridgeModelItem[];
  diagnostic: string | null;
}

export interface SystemLogEntry {
  sequence: number;
  timestampUtc: string;
  level: string;
  category: string;
  message: string;
}

export interface SystemSettings {
  defaultMaxConcurrentWorkers: number;
  noiseProfile: string;
  defaultTaskTokenBudget: number;
  defaultTaskTurnBudget: number;
  defaultIntentTokenBudget: number;
  defaultIntentTurnBudget: number;
  defaultRetentionDays: number;
}

export interface SsrfCheckResult {
  allowed: boolean;
  detail: string;
}

export interface NotificationChannel {
  kind: string;
  id: string;
  name: string;
  target: string;
  enabled: boolean;
  secretReference: string | null;
}

export interface NotificationTestResult {
  status: string;
  detail: string;
}

export interface AgentDefinition {
  id: string;
  key: string;
  displayName: string;
  description: string;
  isBuiltIn: boolean;
  systemPrompt: string;
  modelProfileId: string | null;
  boundMcpIds: string[];
  boundSkillIds: string[];
  boundToolIds: string[];
  updatedAtUtc: string;
}

export interface CreateAgentDefinitionRequest {
  key: string;
  displayName: string;
  description: string;
  systemPrompt: string;
  modelProfileId?: string | null;
  boundMcpIds?: string[] | null;
  boundSkillIds?: string[] | null;
  boundToolIds?: string[] | null;
}

export interface SkillDefinition {
  id: string;
  name: string;
  description: string;
  contentMarkdown: string;
  enabled: boolean;
  updatedAtUtc: string;
}

export interface CreateSkillDefinitionRequest {
  name: string;
  description: string;
  contentMarkdown: string;
  enabled: boolean;
}

export interface McpServer {
  id: string;
  name: string;
  endpoint: string;
  version: number;
  isEnabled: boolean;
  approvedBy: string;
  approvedAtUtc: string;
}

export interface RegisterMcpServerRequest {
  name: string;
  endpoint: string;
  version: number;
  enabled?: boolean;
}

export interface CustomTool {
  id: string;
  name: string;
  version: number;
  description: string;
  actionClass: string;
  mcpServerId: string;
  remoteName: string;
  isEnabled: boolean;
  approvedBy: string;
  createdAtUtc: string;
}

export interface RegisterCustomToolRequest {
  name: string;
  version: number;
  description: string;
  actionClass: ActionClass;
  mcpServerId: string;
  remoteName: string;
  targetHostArgument: string;
  targetPortArgument: string;
  parametersSchemaJson: string;
  enabled?: boolean;
}

export interface BuiltInTool {
  name: string;
  reference: string;
  purpose: string;
}

export interface SystemToolsView {
  builtIn: BuiltInTool[];
  custom: CustomTool[];
}

export interface InterceptionRule {
  id: string;
  engagementId: string | null;
  name: string;
  matcherKind: string;
  pattern: string;
  action: string;
  reason: string;
  priority: number;
  enabled: boolean;
}

export interface CreateInterceptionRuleRequest {
  engagementId: string | null;
  name: string;
  matcherKind: string;
  pattern: string;
  action: string;
  reason: string;
  priority: number;
  enabled?: boolean;
}

export interface InterceptionRuleTestRequest {
  matcherKind: string;
  pattern: string;
  command: string;
}

export interface InterceptionRuleTestResult {
  matched: boolean;
  reason: string;
  autoAllowDenied: boolean;
}

export interface AssetInterceptionRule {
  id: string;
  pattern: string;
  patternKind: string;
  gateMode: string;
  notes: string;
}

export interface CreateAssetInterceptionRuleRequest {
  pattern: string;
  patternKind: string;
  gateMode: string;
  notes: string;
}

export interface ApprovalRecordPage {
  items: ApprovalSummary[];
  total: number;
  page: number;
  pageSize: number;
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
