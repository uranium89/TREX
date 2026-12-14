import { apiDelete, apiGet, apiSend } from './client';
import type {
  AccountListItem,
  AgentDefinition,
  ApiKeyCreated,
  ApiKeySummary,
  ApprovalRecordPage,
  AssetInterceptionRule,
  CreateAccountRequest,
  CreateAgentDefinitionRequest,
  CreateAgentKeyRequest,
  CreateAssetInterceptionRuleRequest,
  CreateInterceptionRuleRequest,
  CreateLlmProfileRequest,
  CreateSkillDefinitionRequest,
  CustomTool,
  InterceptionRule,
  InterceptionRuleTestRequest,
  InterceptionRuleTestResult,
  IssuedResetToken,
  LlmProfile,
  LlmRetryPolicy,
  McpServer,
  NotificationChannel,
  NotificationTestResult,
  PiBridgeStatus,
  RegisterCustomToolRequest,
  RegisterMcpServerRequest,
  SkillDefinition,
  SsrfCheckResult,
  SystemLogEntry,
  SystemSettings,
  SystemToolsView
} from './types';

// ---------------------------------------------------------------- accounts

export function listAccounts(signal?: AbortSignal): Promise<AccountListItem[]> {
  return apiGet<AccountListItem[]>('/api/identity/accounts', signal);
}

export function createAccount(
  request: CreateAccountRequest
): Promise<AccountListItem> {
  return apiSend<AccountListItem>('POST', '/api/identity/accounts', request);
}

export function updateAccountRoles(
  id: string,
  roles: string[]
): Promise<AccountListItem> {
  return apiSend<AccountListItem>('PUT', `/api/identity/accounts/${id}/roles`, {
    roles
  });
}

export function setAccountEnabled(
  id: string,
  enabled: boolean
): Promise<AccountListItem> {
  return apiSend<AccountListItem>(
    'POST',
    `/api/identity/accounts/${id}/${enabled ? 'enable' : 'disable'}`,
    {}
  );
}

export function unlockAccount(id: string): Promise<AccountListItem> {
  return apiSend<AccountListItem>(
    'POST',
    `/api/identity/accounts/${id}/unlock`,
    {}
  );
}

export function issueAccountResetToken(
  id: string
): Promise<IssuedResetToken> {
  return apiSend<IssuedResetToken>(
    'POST',
    `/api/identity/accounts/${id}/reset-token`,
    {}
  );
}

export async function revokeAccountSessions(id: string): Promise<number> {
  const response = await apiSend<{ revoked: number }>(
    'POST',
    `/api/identity/accounts/${id}/revoke-sessions`,
    {}
  );
  return response.revoked;
}

// --------------------------------------------------------------- agent keys

export function listAgentKeys(signal?: AbortSignal): Promise<ApiKeySummary[]> {
  return apiGet<ApiKeySummary[]>('/api/identity/agent-keys', signal);
}

export function createAgentKey(
  request: CreateAgentKeyRequest
): Promise<ApiKeyCreated> {
  return apiSend<ApiKeyCreated>(
    'POST',
    '/api/identity/agent-keys',
    request
  );
}

export function rotateAgentKey(id: string): Promise<ApiKeyCreated> {
  return apiSend<ApiKeyCreated>(
    'POST',
    `/api/identity/agent-keys/${id}/rotate`,
    {}
  );
}

export async function revokeAgentKey(id: string): Promise<void> {
  await apiSend<unknown>('POST', `/api/identity/agent-keys/${id}/revoke`, {});
}

// --------------------------------------------------------------------- LLM

export function listLlmProfiles(signal?: AbortSignal): Promise<LlmProfile[]> {
  return apiGet<LlmProfile[]>('/api/system/llm/profiles', signal);
}

export function createLlmProfile(
  request: CreateLlmProfileRequest
): Promise<LlmProfile> {
  return apiSend<LlmProfile>('POST', '/api/system/llm/profiles', request);
}

export function activateLlmProfile(id: string): Promise<LlmProfile> {
  return apiSend<LlmProfile>(
    'POST',
    `/api/system/llm/profiles/${id}/activate`,
    {}
  );
}

export async function deleteLlmProfile(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/system/llm/profiles/${id}`);
}

export function getLlmRetryPolicy(
  signal?: AbortSignal
): Promise<LlmRetryPolicy> {
  return apiGet<LlmRetryPolicy>('/api/system/llm/retry-policy', signal);
}

export function getPiBridgeStatus(
  signal?: AbortSignal
): Promise<PiBridgeStatus> {
  return apiGet<PiBridgeStatus>('/api/system/llm/pi/status', signal);
}

export function setLlmRetryPolicy(
  policy: LlmRetryPolicy
): Promise<LlmRetryPolicy> {
  return apiSend<LlmRetryPolicy>('PUT', '/api/system/llm/retry-policy', policy);
}

// -------------------------------------------------------------------- logs

export function getSystemLogs(
  options: {
    afterSeq?: number;
    level?: string;
    q?: string;
    limit?: number;
  } = {},
  signal?: AbortSignal
): Promise<SystemLogEntry[]> {
  const params = new URLSearchParams({
    afterSeq: String(options.afterSeq ?? 0),
    limit: String(options.limit ?? 200)
  });
  if (options.level) {
    params.set('level', options.level);
  }

  if (options.q) {
    params.set('q', options.q);
  }

  return apiGet<SystemLogEntry[]>(
    `/api/system/logs?${params.toString()}`,
    signal
  );
}

// ---------------------------------------------------------------- settings

export function getSystemSettings(
  signal?: AbortSignal
): Promise<SystemSettings> {
  return apiGet<SystemSettings>('/api/system/settings', signal);
}

export function setSystemSettings(
  request: SystemSettings
): Promise<SystemSettings> {
  return apiSend<SystemSettings>('PUT', '/api/system/settings', request);
}

export function checkSsrf(url: string): Promise<SsrfCheckResult> {
  return apiSend<SsrfCheckResult>('POST', '/api/system/settings/ssrf-check', {
    url
  });
}

// ------------------------------------------------------------- notifications

export function listNotificationChannels(
  signal?: AbortSignal
): Promise<NotificationChannel[]> {
  return apiGet<NotificationChannel[]>(
    '/api/system/notifications/channels',
    signal
  );
}

export function testNotificationChannel(
  kind: string,
  id: string
): Promise<NotificationTestResult> {
  return apiSend<NotificationTestResult>(
    'POST',
    `/api/system/notifications/${encodeURIComponent(kind)}/${id}/test`,
    {}
  );
}

// ------------------------------------------------------------------ agents

export function listAgents(signal?: AbortSignal): Promise<AgentDefinition[]> {
  return apiGet<AgentDefinition[]>('/api/system/agents', signal);
}

export function createAgent(
  request: CreateAgentDefinitionRequest
): Promise<AgentDefinition> {
  return apiSend<AgentDefinition>('POST', '/api/system/agents', request);
}

export function updateAgent(
  id: string,
  request: CreateAgentDefinitionRequest
): Promise<AgentDefinition> {
  return apiSend<AgentDefinition>('PUT', `/api/system/agents/${id}`, request);
}

export async function deleteAgent(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/system/agents/${id}`);
}

// ------------------------------------------------------------------ skills

export function listSkills(signal?: AbortSignal): Promise<SkillDefinition[]> {
  return apiGet<SkillDefinition[]>('/api/system/skills', signal);
}

export function createSkill(
  request: CreateSkillDefinitionRequest
): Promise<SkillDefinition> {
  return apiSend<SkillDefinition>('POST', '/api/system/skills', request);
}

export function updateSkill(
  id: string,
  request: CreateSkillDefinitionRequest
): Promise<SkillDefinition> {
  return apiSend<SkillDefinition>('PUT', `/api/system/skills/${id}`, request);
}

export async function deleteSkill(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/system/skills/${id}`);
}

// --------------------------------------------------------------------- MCP

export function listMcpServers(signal?: AbortSignal): Promise<McpServer[]> {
  return apiGet<McpServer[]>('/api/system/mcp', signal);
}

export function registerMcpServer(
  request: RegisterMcpServerRequest
): Promise<McpServer> {
  return apiSend<McpServer>('POST', '/api/system/mcp', request);
}

export function setMcpEnabled(
  id: string,
  enabled: boolean
): Promise<McpServer> {
  return apiSend<McpServer>(
    'PUT',
    `/api/system/mcp/${id}?enabled=${enabled ? 'true' : 'false'}`,
    {}
  );
}

export async function deleteMcpServer(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/system/mcp/${id}`);
}

export async function probeMcpServer(
  id: string,
  signal?: AbortSignal
): Promise<string[]> {
  const result = await apiGet<{ name: string }[]>(
    `/api/system/mcp/${id}/probe`,
    signal
  );
  return result.map((tool) => tool.name);
}

// -------------------------------------------------------------------- tools

export function getSystemTools(
  signal?: AbortSignal
): Promise<SystemToolsView> {
  return apiGet<SystemToolsView>('/api/system/tools', signal);
}

export function registerCustomTool(
  request: RegisterCustomToolRequest
): Promise<CustomTool> {
  return apiSend<CustomTool>('POST', '/api/system/tools/custom', request);
}

export function setCustomToolEnabled(
  id: string,
  enabled: boolean
): Promise<CustomTool> {
  return apiSend<CustomTool>(
    'PUT',
    `/api/system/tools/custom/${id}?enabled=${enabled ? 'true' : 'false'}`,
    {}
  );
}

export async function deleteCustomTool(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/system/tools/custom/${id}`);
}

// ------------------------------------------------------- approvals (global)

export function listApprovalRecords(
  query: { status?: string; decidedBy?: string; page?: number; pageSize?: number } = {},
  signal?: AbortSignal
): Promise<ApprovalRecordPage> {
  const params = new URLSearchParams({
    page: String(query.page ?? 1),
    pageSize: String(query.pageSize ?? 20)
  });
  if (query.status) {
    params.set('status', query.status);
  }

  if (query.decidedBy) {
    params.set('decidedBy', query.decidedBy);
  }

  return apiGet<ApprovalRecordPage>(
    `/api/governance/approvals?${params.toString()}`,
    signal
  );
}

// -------------------------------------------------------------- interception

export function listInterceptionRules(
  signal?: AbortSignal
): Promise<InterceptionRule[]> {
  return apiGet<InterceptionRule[]>(
    '/api/governance/interception-rules',
    signal
  );
}

export function createInterceptionRule(
  request: CreateInterceptionRuleRequest
): Promise<InterceptionRule> {
  return apiSend<InterceptionRule>(
    'POST',
    '/api/governance/interception-rules',
    request
  );
}

export function updateInterceptionRule(
  id: string,
  request: CreateInterceptionRuleRequest
): Promise<InterceptionRule> {
  return apiSend<InterceptionRule>(
    'PUT',
    `/api/governance/interception-rules/${id}`,
    request
  );
}

export async function deleteInterceptionRule(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/governance/interception-rules/${id}`);
}

export function testInterceptionRule(
  request: InterceptionRuleTestRequest
): Promise<InterceptionRuleTestResult> {
  return apiSend<InterceptionRuleTestResult>(
    'POST',
    '/api/governance/interception-rules/test',
    request
  );
}

export function listAssetInterception(
  signal?: AbortSignal
): Promise<AssetInterceptionRule[]> {
  return apiGet<AssetInterceptionRule[]>(
    '/api/governance/asset-interception',
    signal
  );
}

export function createAssetInterception(
  request: CreateAssetInterceptionRuleRequest
): Promise<AssetInterceptionRule> {
  return apiSend<AssetInterceptionRule>(
    'POST',
    '/api/governance/asset-interception',
    request
  );
}

export async function deleteAssetInterception(id: string): Promise<void> {
  await apiDelete<unknown>(`/api/governance/asset-interception/${id}`);
}
