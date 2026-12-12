using Trex.Domain.Engagements;

namespace Trex.Application.Governance.Contracts;

public sealed record EngagementCountsByState(
    int Draft,
    int PendingApproval,
    int Approved,
    int Running,
    int Paused,
    int Completed,
    int Aborted)
{
    public int Total => Draft + PendingApproval + Approved + Running + Paused + Completed + Aborted;
}

public sealed record FindingSeveritySummary(
    int Critical,
    int High,
    int Medium,
    int Low,
    int Info,
    int VerifiedCount,
    int PendingCount)
{
    public int Total => Critical + High + Medium + Low + Info;
}

public sealed record ActiveEngagementCard(
    Guid Id,
    string Name,
    EngagementState State,
    DateTimeOffset UpdatedAtUtc);

public sealed record DashboardAuditRecord(
    DateTimeOffset OccurredAtUtc,
    string ActorId,
    string Action,
    string? EngagementId,
    string Outcome);

/// <summary>Tenant-scoped operator dashboard aggregate. No evidence or secret content.</summary>
public sealed record DashboardSummaryView(
    EngagementCountsByState EngagementsByState,
    int PendingApprovalsCount,
    FindingSeveritySummary FindingsBySeverity,
    long TotalTokensUsed,
    int TotalActiveWorkers,
    bool GlobalStopActive,
    string? GlobalStopReason,
    IReadOnlyList<ActiveEngagementCard> ActiveEngagements,
    IReadOnlyList<DashboardAuditRecord> RecentAudit);

public interface IDashboardQueryService
{
    Task<DashboardSummaryView> GetAsync(
        string tenantId,
        CancellationToken cancellationToken = default);
}