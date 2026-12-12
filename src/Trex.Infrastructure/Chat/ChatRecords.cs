using Trex.Application.Chat;

namespace Trex.Infrastructure.Chat;

public sealed class ChatConversationRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid? EngagementId { get; set; }
    public string AgentId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public static ChatConversationRecord FromDomain(ChatConversation conversation) => new()
    {
        Id = conversation.Id,
        TenantId = conversation.TenantId,
        EngagementId = conversation.EngagementId,
        AgentId = conversation.AgentId,
        Title = conversation.Title,
        CreatedBy = conversation.CreatedBy,
        CreatedAtUtc = conversation.CreatedAtUtc,
        UpdatedAtUtc = conversation.UpdatedAtUtc
    };

    public ChatConversation ToDomain() => new(
        Id, TenantId, EngagementId, AgentId, Title, CreatedBy, CreatedAtUtc, UpdatedAtUtc);
}

public sealed class ChatMessageRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid ConversationId { get; set; }
    public ChatMessageRole Role { get; set; }
    public string Content { get; set; } = string.Empty;
    public string? ReferencesJson { get; set; }
    public string? ToolTracesJson { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public static ChatMessageRecord FromDomain(ChatMessage message) => new()
    {
        Id = message.Id,
        TenantId = message.TenantId,
        ConversationId = message.ConversationId,
        Role = message.Role,
        Content = message.Content,
        ReferencesJson = message.ReferencesJson,
        ToolTracesJson = message.ToolTracesJson,
        CreatedAtUtc = message.CreatedAtUtc
    };

    public ChatMessage ToDomain() => new(
        Id,
        TenantId,
        ConversationId,
        Role,
        Content,
        ReferencesJson,
        ToolTracesJson,
        CreatedAtUtc);
}