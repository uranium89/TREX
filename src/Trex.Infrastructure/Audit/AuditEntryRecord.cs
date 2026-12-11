using Trex.Domain.Audit;

namespace Trex.Infrastructure.Audit;

/// <summary>EF Core persistence shape for an append-only audit entry.</summary>
public sealed class AuditEntryRecord
{
    public string TenantId { get; set; } = string.Empty;

    public long Sequence { get; set; }

    public string? EngagementId { get; set; }

    public string ActorId { get; set; } = string.Empty;

    public AuditActorCategory ActorCategory { get; set; }

    public string Action { get; set; } = string.Empty;

    public DateTimeOffset OccurredAtUtc { get; set; }

    public string CorrelationId { get; set; } = string.Empty;

    public AuditOutcome Outcome { get; set; }

    public string? Reason { get; set; }

    public string PreviousHash { get; set; } = string.Empty;

    public string EntryHash { get; set; } = string.Empty;

    public static AuditEntryRecord FromDomain(AuditEntry entry) => new()
    {
        TenantId = entry.TenantId,
        Sequence = entry.Sequence,
        EngagementId = entry.EngagementId,
        ActorId = entry.ActorId,
        ActorCategory = entry.ActorCategory,
        Action = entry.Action,
        OccurredAtUtc = entry.OccurredAtUtc,
        CorrelationId = entry.CorrelationId,
        Outcome = entry.Outcome,
        Reason = entry.Reason,
        PreviousHash = entry.PreviousHash,
        EntryHash = entry.EntryHash
    };

    public AuditEntry ToDomain() => AuditEntry.Rehydrate(
        TenantId,
        Sequence,
        EngagementId,
        ActorId,
        ActorCategory,
        Action,
        OccurredAtUtc,
        CorrelationId,
        Outcome,
        Reason,
        PreviousHash,
        EntryHash);
}