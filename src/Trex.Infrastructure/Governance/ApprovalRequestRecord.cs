using Trex.Domain.Governance;

namespace Trex.Infrastructure.Governance;

/// <summary>EF Core persistence shape for individual action approvals.</summary>
public sealed class ApprovalRequestRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid Id { get; set; }

    public Guid EngagementId { get; set; }

    public string ActionName { get; set; } = string.Empty;

    public ActionClass ActionClass { get; set; }

    public string TargetHost { get; set; } = string.Empty;

    public int TargetPort { get; set; }

    public string RequestedBy { get; set; } = string.Empty;

    public string RequestReason { get; set; } = string.Empty;

    public DateTimeOffset RequestedAtUtc { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public ApprovalStatus Status { get; set; }

    public string? DecidedBy { get; set; }

    public DateTimeOffset? DecidedAtUtc { get; set; }

    public string? DecisionReason { get; set; }

    public DateTimeOffset? ConsumedAtUtc { get; set; }

    public long Revision { get; set; }

    public static ApprovalRequestRecord FromDomain(ApprovalRequest approval) => new()
    {
        TenantId = approval.TenantId,
        Id = approval.Id,
        EngagementId = approval.EngagementId,
        ActionName = approval.ActionName,
        ActionClass = approval.ActionClass,
        TargetHost = approval.TargetHost,
        TargetPort = approval.TargetPort,
        RequestedBy = approval.RequestedBy,
        RequestReason = approval.RequestReason,
        RequestedAtUtc = approval.RequestedAtUtc,
        ExpiresAtUtc = approval.ExpiresAtUtc,
        Status = approval.Status,
        DecidedBy = approval.DecidedBy,
        DecidedAtUtc = approval.DecidedAtUtc,
        DecisionReason = approval.DecisionReason,
        ConsumedAtUtc = approval.ConsumedAtUtc,
        Revision = approval.Revision
    };

    public ApprovalRequest ToDomain() => ApprovalRequest.Rehydrate(
        TenantId,
        Id,
        EngagementId,
        ActionName,
        ActionClass,
        TargetHost,
        TargetPort,
        RequestedBy,
        RequestReason,
        RequestedAtUtc,
        ExpiresAtUtc,
        Status,
        DecidedBy,
        DecidedAtUtc,
        DecisionReason,
        ConsumedAtUtc,
        Revision);
}