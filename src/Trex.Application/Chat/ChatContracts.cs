namespace Trex.Application.Chat;

public enum ChatMessageRole
{
    User,
    Assistant,
    System
}

public sealed record ChatReference(
    string Kind,
    string Id,
    string Label);

public sealed record ChatToolTrace(
    string Tool,
    string Status,
    string Summary);

public sealed record ChatReferenceItem(
    string Kind,
    string Id,
    string Label,
    string? Subtitle);

public sealed record ChatMessageView(
    Guid Id,
    string Role,
    string Content,
    IReadOnlyList<ChatReference> References,
    IReadOnlyList<ChatToolTrace> ToolTraces,
    DateTimeOffset CreatedAtUtc);

public sealed record ChatConversationSummary(
    Guid Id,
    Guid? EngagementId,
    string AgentId,
    string Title,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    int MessageCount);

public sealed record ChatConversationDetail(
    ChatConversationSummary Conversation,
    IReadOnlyList<ChatMessageView> Messages);

public sealed record CreateChatConversationRequest(
    string AgentId,
    Guid? EngagementId = null,
    string? Title = null);

public sealed record SendChatMessageRequest(
    string Content,
    bool InjectAsHint = false,
    IReadOnlyList<ChatReference>? References = null);

public sealed record ChatConversation(
    Guid Id,
    string TenantId,
    Guid? EngagementId,
    string AgentId,
    string Title,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record ChatMessage(
    Guid Id,
    string TenantId,
    Guid ConversationId,
    ChatMessageRole Role,
    string Content,
    string? ReferencesJson,
    string? ToolTracesJson,
    DateTimeOffset CreatedAtUtc);

public interface IChatRepository
{
    Task AddConversationAsync(ChatConversation conversation, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChatConversation>> ListConversationsAsync(
        string tenantId,
        string? agentId,
        CancellationToken cancellationToken = default);

    Task<ChatConversation?> FindConversationAsync(
        string tenantId,
        Guid conversationId,
        CancellationToken cancellationToken = default);

    Task TouchConversationAsync(
        string tenantId,
        Guid conversationId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);

    Task AddMessageAsync(ChatMessage message, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(
        string tenantId,
        Guid conversationId,
        CancellationToken cancellationToken = default);
}

public sealed class ChatHintDeniedException(string message) : Exception(message);