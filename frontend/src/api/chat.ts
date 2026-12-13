import { apiGet, apiSend } from './client';
import type {
  ChatConversationDetail,
  ChatConversationSummary,
  ChatReferenceItem,
  CreateChatConversationRequest,
  SendChatMessageRequest
} from './types';

function conversationsPath(agentId?: string): string {
  return agentId
    ? `/api/chat/conversations?agentId=${encodeURIComponent(agentId)}`
    : '/api/chat/conversations';
}

export function listChatConversations(
  agentId?: string,
  signal?: AbortSignal
): Promise<ChatConversationSummary[]> {
  return apiGet<ChatConversationSummary[]>(conversationsPath(agentId), signal);
}

export function createChatConversation(
  request: CreateChatConversationRequest
): Promise<ChatConversationSummary> {
  return apiSend<ChatConversationSummary>(
    'POST',
    '/api/chat/conversations',
    request
  );
}

export function getChatConversation(
  id: string,
  signal?: AbortSignal
): Promise<ChatConversationDetail> {
  return apiGet<ChatConversationDetail>(`/api/chat/conversations/${id}`, signal);
}

export function sendChatMessage(
  conversationId: string,
  request: SendChatMessageRequest
): Promise<ChatConversationDetail> {
  return apiSend<ChatConversationDetail>(
    'POST',
    `/api/chat/conversations/${conversationId}/messages`,
    request
  );
}

export function searchChatReferences(
  engagementId: string | null | undefined,
  query: string,
  signal?: AbortSignal
): Promise<ChatReferenceItem[]> {
  const params = new URLSearchParams();
  if (engagementId) {
    params.set('engagementId', engagementId);
  }

  if (query.length > 0) {
    params.set('q', query);
  }

  const suffix = params.toString().length > 0 ? `?${params.toString()}` : '';
  return apiGet<ChatReferenceItem[]>(`/api/chat/references${suffix}`, signal);
}
