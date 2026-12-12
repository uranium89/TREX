using Trex.Application.Chat;

namespace Trex.Application.Chat;

public sealed record ResolvedChatReference(
    ChatReference Reference,
    string? TargetHost);

public interface IChatReferenceResolver
{
    Task<IReadOnlyList<ResolvedChatReference>> ResolveAsync(
        string tenantId,
        Guid? engagementId,
        IReadOnlyList<ChatReference> references,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChatReferenceItem>> SearchAsync(
        string tenantId,
        Guid? engagementId,
        string? query,
        CancellationToken cancellationToken = default);
}