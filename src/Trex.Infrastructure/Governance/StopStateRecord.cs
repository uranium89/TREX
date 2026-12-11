using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Infrastructure.Governance;

/// <summary>EF Core persistence shape for global and per-engagement stop state.</summary>
public sealed class StopStateRecord
{
    public string TenantId { get; set; } = string.Empty;

    public StopScope Scope { get; set; }

    public Guid EngagementId { get; set; }

    public bool IsStopped { get; set; }

    public string? Reason { get; set; }

    public string? StoppedBy { get; set; }

    public AuditActorCategory? StoppedByCategory { get; set; }

    public DateTimeOffset? StoppedAtUtc { get; set; }

    public string? ClearedBy { get; set; }

    public DateTimeOffset? ClearedAtUtc { get; set; }

    public long Revision { get; set; }

    public static StopStateRecord FromDomain(StopState state) => new()
    {
        TenantId = state.TenantId,
        Scope = state.Scope,
        EngagementId = state.EngagementId,
        IsStopped = state.IsStopped,
        Reason = state.Reason,
        StoppedBy = state.StoppedBy,
        StoppedByCategory = state.StoppedByCategory,
        StoppedAtUtc = state.StoppedAtUtc,
        ClearedBy = state.ClearedBy,
        ClearedAtUtc = state.ClearedAtUtc,
        Revision = state.Revision
    };

    public StopState ToDomain() => StopState.Rehydrate(
        TenantId,
        Scope,
        EngagementId,
        IsStopped,
        Reason,
        StoppedBy,
        StoppedByCategory,
        StoppedAtUtc,
        ClearedBy,
        ClearedAtUtc,
        Revision);
}