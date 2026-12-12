using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;

namespace Trex.Application.Chat;

/// <summary>
/// Human-in-the-loop advisory chat. Responses are deterministic and explicitly advisory:
/// they cannot authorize scope changes, approvals, or tool registration.
/// </summary>
public sealed class ChatService(
    IChatRepository repository,
    IChatReferenceResolver references,
    EngagementService engagements,
    ScopeEvaluator scope,
    AuditService audit,
    IClock clock)
{
    private const int MaxContentLength = 8000;

    public async Task<ChatConversationSummary> CreateAsync(
        string tenantId,
        string actorId,
        CreateChatConversationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AgentId);

        if (request.EngagementId is { } engagementId)
        {
            var engagement = await engagements.FindAsync(tenantId, engagementId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new EngagementNotFoundException(tenantId, engagementId);
        }

        var now = clock.UtcNow;
        var conversation = new ChatConversation(
            Guid.NewGuid(),
            tenantId,
            request.EngagementId,
            request.AgentId.Trim(),
            string.IsNullOrWhiteSpace(request.Title)
                ? "New advisory conversation"
                : request.Title.Trim(),
            actorId,
            now,
            now);
        await repository.AddConversationAsync(conversation, cancellationToken).ConfigureAwait(false);
        return ToSummary(conversation, 0);
    }

    public async Task<IReadOnlyList<ChatConversationSummary>> ListAsync(
        string tenantId,
        string? agentId,
        CancellationToken cancellationToken = default)
    {
        var conversations = await repository
            .ListConversationsAsync(tenantId, agentId, cancellationToken)
            .ConfigureAwait(false);
        var summaries = new List<ChatConversationSummary>();
        foreach (var conversation in conversations)
        {
            var messages = await repository
                .ListMessagesAsync(tenantId, conversation.Id, cancellationToken)
                .ConfigureAwait(false);
            summaries.Add(ToSummary(conversation, messages.Count));
        }

        return summaries;
    }

    public async Task<ChatConversationDetail?> GetAsync(
        string tenantId,
        Guid conversationId,
        CancellationToken cancellationToken = default)
    {
        var conversation = await repository
            .FindConversationAsync(tenantId, conversationId, cancellationToken)
            .ConfigureAwait(false);
        if (conversation is null)
        {
            return null;
        }

        var messages = await repository
            .ListMessagesAsync(tenantId, conversationId, cancellationToken)
            .ConfigureAwait(false);
        return new ChatConversationDetail(
            ToSummary(conversation, messages.Count),
            messages.Select(ToView).ToArray());
    }

    public async Task<ChatConversationDetail> SendAsync(
        string tenantId,
        string actorId,
        Guid conversationId,
        SendChatMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Content);
        var content = request.Content.Trim();
        if (content.Length > MaxContentLength)
        {
            throw new ArgumentException(
                $"Chat messages cannot exceed {MaxContentLength} characters.", nameof(request));
        }

        var conversation = await repository
            .FindConversationAsync(tenantId, conversationId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Conversation does not exist.");

        var requested = request.References ?? [];
        var resolved = await references
            .ResolveAsync(tenantId, conversation.EngagementId, requested, cancellationToken)
            .ConfigureAwait(false);
        if (resolved.Count != requested.Count)
        {
            throw new ArgumentException("One or more referenced records were not found.", nameof(request));
        }

        if (request.InjectAsHint)
        {
            await AuthorizeHintAsync(tenantId, actorId, conversation, resolved, cancellationToken)
                .ConfigureAwait(false);
        }

        var now = clock.UtcNow;
        var userMessage = new ChatMessage(
            Guid.NewGuid(),
            tenantId,
            conversationId,
            ChatMessageRole.User,
            content,
            JsonSerializer.Serialize(resolved.Select(item => item.Reference)),
            null,
            now);
        await repository.AddMessageAsync(userMessage, cancellationToken).ConfigureAwait(false);

        var response = BuildAdvisoryResponse(content, conversation, resolved, request.InjectAsHint);
        var assistantMessage = new ChatMessage(
            Guid.NewGuid(),
            tenantId,
            conversationId,
            ChatMessageRole.Assistant,
            response,
            JsonSerializer.Serialize(resolved.Select(item => item.Reference)),
            JsonSerializer.Serialize(resolved.Select(item => new ChatToolTrace(
                "reference.lookup",
                "Allowed",
                $"{item.Reference.Kind}: {item.Reference.Label}"))),
            clock.UtcNow);
        await repository.AddMessageAsync(assistantMessage, cancellationToken).ConfigureAwait(false);
        await repository.TouchConversationAsync(
            tenantId, conversationId, clock.UtcNow, cancellationToken).ConfigureAwait(false);

        return (await GetAsync(tenantId, conversationId, cancellationToken).ConfigureAwait(false))!;
    }

    public Task<IReadOnlyList<ChatReferenceItem>> SearchReferencesAsync(
        string tenantId,
        Guid? engagementId,
        string? query,
        CancellationToken cancellationToken = default) =>
        references.SearchAsync(tenantId, engagementId, query, cancellationToken);

    private async Task AuthorizeHintAsync(
        string tenantId,
        string actorId,
        ChatConversation conversation,
        IReadOnlyList<ResolvedChatReference> resolved,
        CancellationToken cancellationToken)
    {
        if (conversation.EngagementId is not { } engagementId)
        {
            throw new ChatHintDeniedException(
                "A hint requires a conversation linked to an engagement.");
        }

        var engagement = await engagements.FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);
        if (engagement?.State != EngagementState.Running)
        {
            throw new ChatHintDeniedException("Hints require a running engagement.");
        }

        foreach (var item in resolved.Where(item => item.TargetHost is not null))
        {
            var decision = await scope.EvaluateAsync(
                tenantId,
                engagementId,
                item.TargetHost!,
                443,
                new ActorContext(actorId, AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"),
                cancellationToken).ConfigureAwait(false);
            if (!decision.IsAllowed)
            {
                throw new ChatHintDeniedException(
                    $"Hint reference '{item.Reference.Label}' is outside approved scope: "
                    + decision.Reason);
            }
        }

        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actorId,
                ActorCategory = AuditActorCategory.Human,
                Action = "chat.hint.injected",
                OccurredAtUtc = clock.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Outcome = AuditOutcome.Allowed,
                Reason = $"Advisory hint accepted for engagement {engagementId:D}; "
                    + $"references={resolved.Count}."
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static string BuildAdvisoryResponse(
        string content,
        ChatConversation conversation,
        IReadOnlyList<ResolvedChatReference> resolved,
        bool injectAsHint)
    {
        var referenceSummary = resolved.Count == 0
            ? "No records were referenced."
            : "Referenced records: " + string.Join(
                "; ",
                resolved.Select(item => $"{item.Reference.Kind} '{item.Reference.Label}'"));
        var hint = injectAsHint
            ? "The hint was accepted only as advisory context; it cannot bypass scope, policy, or approval gates."
            : "This conversation does not submit work; use the engagement controls to start or approve actions.";
        return $"""
            Advisory response from the {conversation.AgentId} console.

            I reviewed the request: "{Truncate(content, 400)}"
            {referenceSummary}

            {hint}
            No target was contacted and no Rules of Engagement, scope, or approval state changed.
            """;
    }

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "…";

    private static ChatConversationSummary ToSummary(ChatConversation conversation, int count) =>
        new(
            conversation.Id,
            conversation.EngagementId,
            conversation.AgentId,
            conversation.Title,
            conversation.CreatedBy,
            conversation.CreatedAtUtc,
            conversation.UpdatedAtUtc,
            count);

    private static ChatMessageView ToView(ChatMessage message)
    {
        var refs = string.IsNullOrWhiteSpace(message.ReferencesJson)
            ? []
            : JsonSerializer.Deserialize<List<ChatReference>>(message.ReferencesJson) ?? [];
        var traces = string.IsNullOrWhiteSpace(message.ToolTracesJson)
            ? []
            : JsonSerializer.Deserialize<List<ChatToolTrace>>(message.ToolTracesJson) ?? [];
        return new ChatMessageView(
            message.Id,
            message.Role.ToString(),
            message.Content,
            refs,
            traces,
            message.CreatedAtUtc);
    }
}