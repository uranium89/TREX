using Trex.Domain.Evidence;
using Trex.Domain.Findings;

namespace Trex.Infrastructure.Findings;

public sealed class FindingRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public FindingStatus Status { get; set; }
    public string CvssV4Vector { get; set; } = string.Empty;
    public decimal CvssScore { get; set; }
    public FindingSeveritySource SeveritySource { get; set; }
    public string? SeverityReviewedBy { get; set; }
    public string? CweId { get; set; }
    public string AffectedHost { get; set; } = string.Empty;
    public int AffectedPort { get; set; }
    public FindingSourceKind SourceKind { get; set; }
    public string SourceReference { get; set; } = string.Empty;
    public string OriginalClaim { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string? VerifiedBy { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public long Revision { get; set; }

    public static FindingRecord FromDomain(Finding finding) => new()
    {
        Id = finding.Id,
        TenantId = finding.TenantId,
        EngagementId = finding.EngagementId,
        Title = finding.Title,
        Summary = finding.Summary,
        Status = finding.Status,
        CvssV4Vector = finding.CvssV4Vector,
        CvssScore = finding.CvssScore,
        SeveritySource = finding.SeveritySource,
        SeverityReviewedBy = finding.SeverityReviewedBy,
        CweId = finding.CweId,
        AffectedHost = finding.AffectedHost,
        AffectedPort = finding.AffectedPort,
        SourceKind = finding.SourceKind,
        SourceReference = finding.SourceReference,
        OriginalClaim = finding.OriginalClaim,
        CreatedBy = finding.CreatedBy,
        CreatedAtUtc = finding.CreatedAtUtc,
        UpdatedAtUtc = finding.UpdatedAtUtc,
        VerifiedBy = finding.VerifiedBy,
        VerifiedAtUtc = finding.VerifiedAtUtc,
        Revision = finding.Revision
    };

    public Finding ToDomain(IReadOnlyList<FindingEvidenceReference> evidence) => Finding.Rehydrate(
        Id,
        TenantId,
        EngagementId,
        Title,
        Summary,
        Status,
        CvssV4Vector,
        CvssScore,
        SeveritySource,
        SeverityReviewedBy,
        CweId,
        AffectedHost,
        AffectedPort,
        SourceKind,
        SourceReference,
        OriginalClaim,
        CreatedBy,
        CreatedAtUtc,
        UpdatedAtUtc,
        VerifiedBy,
        VerifiedAtUtc,
        evidence,
        Revision);
}

public sealed class FindingEvidenceRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid FindingId { get; set; }
    public Guid EvidenceId { get; set; }
    public EvidenceDirection Direction { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string Quote { get; set; } = string.Empty;

    public static FindingEvidenceRecord FromDomain(string tenantId, Guid findingId, FindingEvidenceReference reference) =>
        new()
        {
            TenantId = tenantId,
            FindingId = findingId,
            EvidenceId = reference.EvidenceId,
            Direction = reference.Direction,
            Sha256 = reference.Sha256,
            Quote = reference.Quote
        };

    public FindingEvidenceReference ToDomain() => FindingEvidenceReference.Create(
        EvidenceId, Direction, Sha256, Quote);
}

public sealed class FindingTransitionRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid FindingId { get; set; }
    public FindingTransitionKind Kind { get; set; }
    public FindingStatus FromStatus { get; set; }
    public FindingStatus ToStatus { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string? Reason { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Detail { get; set; }

    public static FindingTransitionRecord FromDomain(FindingTransition transition) => new()
    {
        Id = transition.Id,
        TenantId = transition.TenantId,
        FindingId = transition.FindingId,
        Kind = transition.Kind,
        FromStatus = transition.FromStatus,
        ToStatus = transition.ToStatus,
        ActorId = transition.ActorId,
        OccurredAtUtc = transition.OccurredAtUtc,
        Reason = transition.Reason,
        EvidenceReference = transition.EvidenceReference,
        Detail = transition.Detail
    };

    public FindingTransition ToDomain() => FindingTransition.Rehydrate(
        Id,
        TenantId,
        FindingId,
        Kind,
        FromStatus,
        ToStatus,
        ActorId,
        OccurredAtUtc,
        Reason,
        EvidenceReference,
        Detail);
}
public sealed class FindingRetestRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid FindingId { get; set; }
    public FindingRetestResult Result { get; set; }
    public DateTimeOffset RetestedAtUtc { get; set; }
    public string RoeReference { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public int ToolVersion { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Guid? EvidenceId { get; set; }
    public EvidenceDirection? EvidenceDirection { get; set; }
    public string? EvidenceSha256 { get; set; }
    public string? EvidenceQuote { get; set; }

    public static FindingRetestRecord FromDomain(FindingRetest retest) => new()
    {
        Id = retest.Id,
        TenantId = retest.TenantId,
        FindingId = retest.FindingId,
        Result = retest.Result,
        RetestedAtUtc = retest.RetestedAtUtc,
        RoeReference = retest.RoeReference,
        Method = retest.Method,
        ToolVersion = retest.ToolVersion,
        ActorId = retest.ActorId,
        Notes = retest.Notes,
        EvidenceId = retest.Evidence?.EvidenceId,
        EvidenceDirection = retest.Evidence?.Direction,
        EvidenceSha256 = retest.Evidence?.Sha256,
        EvidenceQuote = retest.Evidence?.Quote
    };

    public FindingRetest ToDomain() => FindingRetest.Rehydrate(
        Id,
        TenantId,
        FindingId,
        Result,
        RetestedAtUtc,
        RoeReference,
        Method,
        ToolVersion,
        ActorId,
        Notes,
        EvidenceId is null
            || EvidenceDirection is null
            || EvidenceSha256 is null
            || EvidenceQuote is null
            ? null
            : FindingEvidenceReference.Create(
                EvidenceId.Value,
                EvidenceDirection.Value,
                EvidenceSha256,
                EvidenceQuote));
}