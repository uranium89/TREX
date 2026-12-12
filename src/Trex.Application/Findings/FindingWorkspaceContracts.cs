using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Domain.Governance;

namespace Trex.Application.Findings;

public static class FindingSeverity
{
    public static string Bucket(decimal cvssScore) => cvssScore switch
    {
        >= 9.0m => "Critical",
        >= 7.0m => "High",
        >= 4.0m => "Medium",
        > 0m => "Low",
        _ => "Info"
    };
}

public sealed record FindingListItem(
    Guid Id,
    Guid EngagementId,
    string EngagementName,
    string Title,
    FindingStatus Status,
    decimal CvssScore,
    string Severity,
    string? CweId,
    string AffectedHost,
    int AffectedPort,
    DateTimeOffset UpdatedAtUtc,
    int EvidenceCount,
    int RetestCount,
    string? LatestRetest);

public sealed record FindingSearchQuery(
    string? Q = null,
    Guid? EngagementId = null,
    FindingStatus? Status = null,
    string? Severity = null,
    int Page = 1,
    int PageSize = 20);

public sealed record FindingPage(
    IReadOnlyList<FindingListItem> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record FindingEvidenceView(
    Guid EvidenceId,
    string Direction,
    string Sha256);

public sealed record FindingTransitionView(
    Guid Id,
    string Kind,
    string FromStatus,
    string ToStatus,
    string ActorId,
    DateTimeOffset OccurredAtUtc,
    string? Reason,
    string? EvidenceReference,
    string? Detail);

public sealed record FindingRetestView(
    Guid Id,
    string Result,
    DateTimeOffset RetestedAtUtc,
    string RoeReference,
    string Method,
    int ToolVersion,
    string ActorId,
    string? Notes,
    Guid? EvidenceId);

public sealed record FindingDetailView(
    FindingListItem Finding,
    string Summary,
    string OriginalClaim,
    string CvssV4Vector,
    string SeveritySource,
    string? SeverityReviewedBy,
    string SourceKind,
    string SourceReference,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<FindingEvidenceView> Evidence,
    IReadOnlyList<FindingTransitionView> Transitions,
    IReadOnlyList<FindingRetestView> Retests);

public sealed record CreateFindingRequest(
    string Title,
    string Summary,
    string CvssV4Vector,
    decimal CvssScore,
    string? CweId,
    string AffectedHost,
    int AffectedPort,
    FindingSourceKind SourceKind,
    string SourceReference);

public sealed record ReviewFindingSeverityRequest(
    string CvssV4Vector,
    decimal CvssScore);

public sealed record VerifyFindingRequest(
    Guid EvidenceId,
    EvidenceDirection Direction,
    string Quote);

public sealed record CreateFindingRetestRequest(
    FindingRetestResult Result,
    string Method,
    int ToolVersion,
    ActionClass ActionClass,
    Guid? EvidenceId = null,
    EvidenceDirection EvidenceDirection = EvidenceDirection.Response,
    string? Quote = null,
    string? Notes = null,
    Guid? ApprovalId = null);

public sealed record EngagementRetestItem(
    Guid RetestId,
    Guid FindingId,
    string FindingTitle,
    string Result,
    DateTimeOffset RetestedAtUtc,
    string RoeReference,
    string Method,
    int ToolVersion,
    string ActorId,
    string? Notes);

public interface IFindingCatalog
{
    Task<FindingPage> SearchAsync(
        string tenantId,
        FindingSearchQuery query,
        CancellationToken cancellationToken = default);

    Task<FindingListItem?> FindListItemAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EngagementRetestItem>> ListRetestsForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);
}