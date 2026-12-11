using Trex.Domain.Audit;

namespace Trex.Domain.Engagements;

/// <summary>In-memory record of one accepted transition, used to write the audit trail.</summary>
public sealed record EngagementTransitionRecord(
    long Version,
    EngagementState From,
    EngagementState To,
    EngagementTransitionKind Kind,
    string ActorId,
    AuditActorCategory ActorCategory,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string? Reason);