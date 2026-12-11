using Trex.Domain.Audit;

namespace Trex.Application.Audit;

/// <summary>Caller-supplied audit content before redaction and hash chaining.</summary>
public sealed record AuditEntryDraft
{
    public required string TenantId { get; init; }

    public string? EngagementId { get; init; }

    public required string ActorId { get; init; }

    public required AuditActorCategory ActorCategory { get; init; }

    public required string Action { get; init; }

    public required DateTimeOffset OccurredAtUtc { get; init; }

    public required string CorrelationId { get; init; }

    public required AuditOutcome Outcome { get; init; }

    public string? Reason { get; init; }
}