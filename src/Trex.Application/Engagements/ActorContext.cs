using Trex.Domain.Audit;

namespace Trex.Application.Engagements;

/// <summary>
/// Trusted identity of the caller performing a governance action. The API binds this from
/// server-side authentication state, never from a model or request body.
/// </summary>
public sealed record ActorContext
{
    public ActorContext(string id, AuditActorCategory category)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id, nameof(id));
        Id = id.Trim();
        Category = category;
    }

    public string Id { get; }

    public AuditActorCategory Category { get; }
}