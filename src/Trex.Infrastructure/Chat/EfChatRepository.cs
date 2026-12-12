using Microsoft.EntityFrameworkCore;

using Trex.Application.Chat;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Chat;

public sealed class EfChatRepository(TrexDbContext dbContext) : IChatRepository
{
    public async Task AddConversationAsync(
        ChatConversation conversation,
        CancellationToken cancellationToken = default)
    {
        dbContext.ChatConversations.Add(ChatConversationRecord.FromDomain(conversation));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ChatConversation>> ListConversationsAsync(
        string tenantId,
        string? agentId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.ChatConversations
            .AsNoTracking()
            .Where(conversation => conversation.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(agentId))
        {
            var agent = agentId.Trim();
            query = query.Where(conversation => conversation.AgentId == agent);
        }

        var records = await query
            .OrderByDescending(conversation => conversation.UpdatedAtUtc)
            .Take(200)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<ChatConversation?> FindConversationAsync(
        string tenantId,
        Guid conversationId,
        CancellationToken cancellationToken = default) =>
        (await dbContext.ChatConversations
            .AsNoTracking()
            .FirstOrDefaultAsync(
                conversation => conversation.TenantId == tenantId
                    && conversation.Id == conversationId,
                cancellationToken)
            .ConfigureAwait(false))?.ToDomain();

    public async Task TouchConversationAsync(
        string tenantId,
        Guid conversationId,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ChatConversations
            .FirstOrDefaultAsync(
                conversation => conversation.TenantId == tenantId
                    && conversation.Id == conversationId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return;
        }

        record.UpdatedAtUtc = updatedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddMessageAsync(
        ChatMessage message,
        CancellationToken cancellationToken = default)
    {
        dbContext.ChatMessages.Add(ChatMessageRecord.FromDomain(message));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(
        string tenantId,
        Guid conversationId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.ChatMessages
            .AsNoTracking()
            .Where(message => message.TenantId == tenantId
                && message.ConversationId == conversationId)
            .OrderBy(message => message.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }
}